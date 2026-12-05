using System.Collections.ObjectModel;
using System.IO;
using RelayDeck.Core;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.App;

public sealed class SftpBrowserViewModel : ObservableObject, IAsyncDisposable
{
    private readonly SftpSession _session;
    private readonly ILocalDiagnostics? _diagnostics;
    private string _remotePath = "/";
    private string _statusMessage = "Connect to browse remote files.";
    private SftpEntryViewModel? _selectedEntry;
    private bool _isBusy;
    private bool _transferInProgress;
    private long _transferredBytes;
    private long? _totalBytes;
    private bool _disposed;

    public SftpBrowserViewModel(SftpSession session, ILocalDiagnostics? diagnostics = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _diagnostics = diagnostics;
    }

    public string Title => $"Files — {_session.Profile.DisplayName}";
    internal SftpSession Session => _session;
    public ObservableCollection<SftpEntryViewModel> Entries { get; } = [];
    public bool IsConnected => _session.Descriptor.State == SessionState.Connected;
    public bool CanConnect => !_isBusy;
    public bool CanNavigate => IsConnected && !_isBusy;
    public bool CanDownload => CanNavigate && SelectedEntry is { IsDirectory: false };
    public bool HasNoEntries => CanNavigate && Entries.Count == 0;
    public bool IsTransferInProgress => _transferInProgress;
    public bool IsProgressVisible => _transferInProgress || _transferredBytes > 0;
    public bool IsProgressIndeterminate => _transferInProgress && _totalBytes is null or 0;
    public double ProgressPercent => _totalBytes is > 0
        ? Math.Min(100d, _transferredBytes * 100d / _totalBytes.Value)
        : 0;
    public string ProgressText => _totalBytes is { } total
        ? $"{FormatBytes(_transferredBytes)} of {FormatBytes(total)}"
        : $"{FormatBytes(_transferredBytes)} transferred";

    public string RemotePath
    {
        get => _remotePath;
        set => Set(ref _remotePath, value ?? "/");
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => Set(ref _statusMessage, value);
    }

    public SftpEntryViewModel? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (Set(ref _selectedEntry, value))
            {
                OnPropertyChanged(nameof(CanDownload));
            }
        }
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default) => RunOperationAsync(
        "The SFTP connection attempt was cancelled.",
        async token =>
        {
            await _session.ConnectAsync(token);
            if (IsConnected)
            {
                await RefreshEntriesAsync(token);
            }
            else
            {
                Entries.Clear();
                SelectedEntry = null;
                StatusMessage = _session.Descriptor.Diagnostic
                    ?? "The SFTP connection could not be established. Review the profile and retry.";
                OnPropertyChanged(nameof(HasNoEntries));
            }
        },
        cancellationToken);

    public Task RefreshAsync(CancellationToken cancellationToken = default) => RunOperationAsync(
        "Directory refresh was cancelled.",
        RefreshEntriesAsync,
        cancellationToken);

    public Task GoAsync(CancellationToken cancellationToken = default) => RunOperationAsync(
        "Directory navigation was cancelled.",
        async token =>
        {
            RemotePath = SftpRemotePath.Normalize(RemotePath);
            await RefreshEntriesAsync(token);
        },
        cancellationToken);

    public Task UpAsync(CancellationToken cancellationToken = default) => RunOperationAsync(
        "Directory navigation was cancelled.",
        async token =>
        {
            RemotePath = SftpRemotePath.GetParent(RemotePath);
            await RefreshEntriesAsync(token);
        },
        cancellationToken);

    public Task OpenSelectedAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedEntry is not { IsDirectory: true } directory)
        {
            StatusMessage = "Select a directory to open, or download the selected file.";
            return Task.CompletedTask;
        }

        return RunOperationAsync(
            "Directory navigation was cancelled.",
            async token =>
            {
                RemotePath = SftpRemotePath.Normalize(directory.FullName);
                await RefreshEntriesAsync(token);
            },
            cancellationToken);
    }

    public Task UploadAsync(
        string localFilePath,
        Func<bool>? confirmOverwrite = null,
        CancellationToken cancellationToken = default) => RunOperationAsync(
        "Upload cancelled. A partial remote file may remain; review it before retrying.",
        async token =>
        {
            var remotePath = SftpRemotePath.Combine(RemotePath, Path.GetFileName(localFilePath));
            var overwrite = await _session.ExistsAsync(remotePath, token);
            if (overwrite && confirmOverwrite?.Invoke() != true)
            {
                StatusMessage = "Upload cancelled. The existing remote file was not changed.";
                return;
            }

            SetTransferInProgress(true);
            var progress = new UiProgress<SftpTransferProgress>(ApplyProgress);
            await _session.UploadAsync(localFilePath, remotePath, overwrite, progress, token);
            await RefreshEntriesAsync(token);
            StatusMessage = "Upload completed. Refresh if another user changes the directory.";
        },
        cancellationToken,
        transfer: true);

    public Task DownloadAsync(
        string localFilePath,
        Func<bool>? confirmOverwrite = null,
        CancellationToken cancellationToken = default) => RunOperationAsync(
        "Download cancelled. Incomplete data was not moved to the selected destination.",
        async token =>
        {
            if (SelectedEntry is not { IsDirectory: false } entry)
            {
                StatusMessage = "Select a remote file to download.";
                return;
            }

            var overwrite = File.Exists(localFilePath);
            if (overwrite && confirmOverwrite?.Invoke() != true)
            {
                StatusMessage = "Download cancelled. The existing local file was not changed.";
                return;
            }

            SetTransferInProgress(true);
            var progress = new UiProgress<SftpTransferProgress>(ApplyProgress);
            await _session.DownloadAsync(entry.FullName, localFilePath, overwrite, progress, token);
            StatusMessage = "Download completed after the temporary file was fully received.";
        },
        cancellationToken,
        transfer: true);

    public void CancelActiveTransfer()
    {
        if (!_transferInProgress)
        {
            return;
        }

        _session.CancelActiveTransfer();
        StatusMessage = "Cancelling the active transfer…";
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _session.CancelActiveTransfer();
        await _session.DisposeAsync();
    }

    private async Task RefreshEntriesAsync(CancellationToken cancellationToken)
    {
        var entries = await _session.ListDirectoryAsync(RemotePath, cancellationToken);
        RemotePath = SftpRemotePath.Normalize(RemotePath);
        var sorted = entries
            .OrderByDescending(entry => entry.IsDirectory)
            .ThenBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(entry => new SftpEntryViewModel(entry))
            .ToArray();
        Entries.Clear();
        foreach (var entry in sorted)
        {
            Entries.Add(entry);
        }

        SelectedEntry = null;
        StatusMessage = entries.Count == 0
            ? "This remote directory is empty."
            : $"Loaded {entries.Count} remote items.";
        OnPropertyChanged(nameof(HasNoEntries));
    }

    private async Task RunOperationAsync(
        string cancellationMessage,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken,
        bool transfer = false)
    {
        if (_disposed)
        {
            return;
        }

        if (_isBusy)
        {
            StatusMessage = "Another SFTP action is still running in this window.";
            return;
        }

        _isBusy = true;
        if (transfer)
        {
            _transferredBytes = 0;
            _totalBytes = null;
            NotifyProgressChanged();
        }

        NotifyStateChanged();
        try
        {
            await operation(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = cancellationMessage;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            StatusMessage = exception.Message;
            await LogFailureAsync(exception);
        }
        catch (Exception exception)
        {
            StatusMessage = "The SFTP action failed safely. Reconnect and retry; no credential or path details were retained.";
            await LogFailureAsync(exception);
        }
        finally
        {
            if (transfer)
            {
                SetTransferInProgress(false);
            }

            _isBusy = false;
            NotifyStateChanged();
        }
    }

    private void SetTransferInProgress(bool value)
    {
        _transferInProgress = value;
        OnPropertyChanged(nameof(IsTransferInProgress));
        NotifyProgressChanged();
        NotifyStateChanged();
    }

    private void ApplyProgress(SftpTransferProgress progress)
    {
        _transferredBytes = progress.TransferredBytes;
        _totalBytes = progress.TotalBytes;
        NotifyProgressChanged();
    }

    private void NotifyProgressChanged()
    {
        OnPropertyChanged(nameof(IsProgressVisible));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(ProgressText));
    }

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanNavigate));
        OnPropertyChanged(nameof(CanDownload));
        OnPropertyChanged(nameof(HasNoEntries));
    }

    private async Task LogFailureAsync(Exception exception)
    {
        if (_diagnostics is null)
        {
            return;
        }

        try
        {
            await _diagnostics.WriteAsync(
                "sftp.operation.failed",
                $"Error type: {exception.GetType().FullName}. No path, host, username, credential, or exception message was recorded.");
        }
        catch (Exception)
        {
            // Diagnostics are best-effort and never interrupt a file operation.
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : $"{value:0.0} {units[unit]}";
    }
}

public sealed class SftpEntryViewModel(SftpEntry entry)
{
    public string Name => Entry.Name;
    public string FullName => Entry.FullName;
    public bool IsDirectory => Entry.IsDirectory;
    public string TypeText => IsDirectory ? "Directory" : "File";
    public string SizeText => IsDirectory ? "—" : FormatSize(Entry.Length);
    private SftpEntry Entry { get; } = entry;

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024d:0.0} KiB";
        }

        if (bytes < 1024 * 1024 * 1024)
        {
            return $"{bytes / (1024d * 1024d):0.0} MiB";
        }

        return $"{bytes / (1024d * 1024d * 1024d):0.0} GiB";
    }
}

internal sealed class UiProgress<T> : IProgress<T>
{
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly Action<T> _report;

    internal UiProgress(Action<T> report) => _report = report;

    public void Report(T value)
    {
        if (_context is null || ReferenceEquals(SynchronizationContext.Current, _context))
        {
            _report(value);
        }
        else
        {
            _context.Post(state => _report((T)state!), value);
        }
    }
}
