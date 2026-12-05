using Renci.SshNet;
using Renci.SshNet.Common;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

internal sealed class SshNetSftpTransport : ISftpTransport
{
    private readonly object _disposeSync = new();
    private SftpClient? _client;
    private AuthenticationMethod[]? _authenticationMethods;
    private Task? _disposeTask;

    public event EventHandler? TransportError;

    public async Task ConnectAsync(
        ServerProfile profile,
        string credential,
        Func<SshHostKey, bool> authorizeHostKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(authorizeHostKey);
        ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
        if (_client is not null)
        {
            throw new InvalidOperationException("This SFTP transport has already been used for a connection attempt.");
        }

        _authenticationMethods = SshNetAuthentication.Create(profile, credential);
        var connection = new ConnectionInfo(profile.HostName, profile.Port, profile.Username, _authenticationMethods);
        SshNetSecurity.ApplySecureDefaults(connection);
        var client = new SftpClient(connection)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15),
        };
        client.HostKeyReceived += (_, args) =>
        {
            args.CanTrust = false;
            var presented = SshHostKey.Create(
                profile.HostName,
                profile.Port,
                args.HostKeyName,
                args.HostKey,
                args.KeyLength);
            args.CanTrust = authorizeHostKey(presented);
        };
        client.ErrorOccurred += OnClientError;
        _client = client;

        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        var client = _client;
        if (client is not null && client.IsConnected)
        {
            await Task.Run(client.Disconnect, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<SftpEntry>> ListDirectoryAsync(
        string path,
        CancellationToken cancellationToken)
    {
        var client = ConnectedClient();
        var entries = new List<SftpEntry>();
        await foreach (var file in client.ListDirectoryAsync(path, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.Name is "." or "..")
            {
                continue;
            }

            entries.Add(new SftpEntry(
                file.Name,
                file.FullName,
                file.IsDirectory,
                file.IsRegularFile ? file.Length : 0));
        }

        return entries;
    }

    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
        ConnectedClient().ExistsAsync(path, cancellationToken);

    public async Task<long> GetFileSizeAsync(string path, CancellationToken cancellationToken)
    {
        var file = await ConnectedClient().GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (!file.IsRegularFile)
        {
            throw new SftpPathNotFoundException("The selected remote item is not a regular file.");
        }

        return file.Length;
    }

    public Task UploadAsync(
        Stream input,
        string remotePath,
        bool overwrite,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var reporter = progress is null
            ? null
            : new InlineProgress<UploadFileProgressReport>(value => progress.Report(checked((long)value.TotalBytesUploaded)));
        return ConnectedClient().UploadFileAsync(input, remotePath, overwrite, reporter, cancellationToken);
    }

    public Task DownloadAsync(
        string remotePath,
        Stream output,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        var reporter = progress is null
            ? null
            : new InlineProgress<DownloadFileProgressReport>(value => progress.Report(checked((long)value.TotalBytesDownloaded)));
        return ConnectedClient().DownloadFileAsync(remotePath, output, reporter, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
        {
            _disposeTask ??= DisposeCoreAsync();
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Local resources are still released after an unclean remote disconnect.
        }
        finally
        {
            try
            {
                if (_client is not null)
                {
                    _client.ErrorOccurred -= OnClientError;
                    _client.Dispose();
                }
            }
            finally
            {
                _client = null;
                SshNetAuthentication.Dispose(_authenticationMethods);
                _authenticationMethods = null;
            }
        }
    }

    private SftpClient ConnectedClient() =>
        _client is { IsConnected: true } client
            ? client
            : throw new SshConnectionException("The SFTP client is not connected.");

    private void OnClientError(object? sender, ExceptionEventArgs args) => TransportError?.Invoke(this, EventArgs.Empty);
}
