using System.Net.Sockets;
using Renci.SshNet.Common;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

/// <summary>
/// An independent SSH connection for SFTP browsing. Operations are serialized per instance;
/// closing one instance does not affect terminal sessions or other file browsers.
/// </summary>
public sealed class SftpSession : IAsyncDisposable
{
    private readonly ISessionCredentialProvider _credentialProvider;
    private readonly IKnownHostStore _knownHosts;
    private readonly ISftpTransportFactory _transportFactory;
    private readonly SessionStateMachine _state;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _hostKeySync = new();
    private readonly object _disposeSync = new();
    private readonly object _transferSync = new();

    private ConnectionAttempt? _attempt;
    private ISftpTransport? _transport;
    private SshHostKey? _pendingHostKey;
    private KnownHostKey? _pendingTrustedHostKey;
    private CancellationTokenSource? _activeTransfer;
    private Task? _disposeTask;
    private volatile bool _disposeRequested;
    private int _transferRunning;

    public SftpSession(
        ServerProfile profile,
        ISessionCredentialProvider credentialProvider,
        IKnownHostStore knownHosts)
        : this(profile, credentialProvider, knownHosts, new SshNetSftpTransportFactory())
    {
    }

    internal SftpSession(
        ServerProfile profile,
        ISessionCredentialProvider credentialProvider,
        IKnownHostStore knownHosts,
        ISftpTransportFactory transportFactory)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(credentialProvider);
        ArgumentNullException.ThrowIfNull(knownHosts);
        ArgumentNullException.ThrowIfNull(transportFactory);
        if (profile.Protocol != ConnectionProtocol.Ssh)
        {
            throw new ArgumentException("The profile must use SSH.", nameof(profile));
        }

        var errors = profile.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(profile));
        }

        Profile = profile;
        _credentialProvider = credentialProvider;
        _knownHosts = knownHosts;
        _transportFactory = transportFactory;
        _state = new SessionStateMachine(Guid.NewGuid(), profile.Id, profile.Protocol);
    }

    public ServerProfile Profile { get; }
    public SessionDescriptor Descriptor => _state.Snapshot;

    public SshHostKey? PendingHostKey
    {
        get
        {
            lock (_hostKeySync)
            {
                return _pendingHostKey;
            }
        }
    }

    public KnownHostKey? PendingTrustedHostKey
    {
        get
        {
            lock (_hostKeySync)
            {
                return _pendingTrustedHostKey;
            }
        }
    }

    public SshHostKeyTrustDecision? PendingHostKeyDecision
    {
        get
        {
            lock (_hostKeySync)
            {
                return _pendingHostKey is null
                    ? null
                    : SshHostKeyPolicy.Evaluate(_pendingHostKey, _pendingTrustedHostKey);
            }
        }
    }

    public Task ConnectAsync(CancellationToken cancellationToken = default) =>
        RunSerializedAsync(ConnectUnderLockAsync, cancellationToken);

    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        RunSerializedAsync(DisconnectUnderLockAsync, cancellationToken);

    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposeRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _operationGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            await DisconnectUnderLockAsync(linked.Token).ConfigureAwait(false);
            await ConnectUnderLockAsync(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task TrustUnknownHostKeyAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposeRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _operationGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var (presented, trusted) = PendingKeyPair();
            if (presented is null || SshHostKeyPolicy.Evaluate(presented, trusted) != SshHostKeyTrustDecision.Unknown)
            {
                throw new InvalidOperationException("There is no unknown SSH host key awaiting a trust decision.");
            }

            await _knownHosts.SetAsync(
                new KnownHostKey { HostKey = presented, TrustedAtUtc = DateTimeOffset.UtcNow },
                expectedCurrentFingerprint: null,
                linked.Token).ConfigureAwait(false);
            ClearPendingKey(presented);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task TrustChangedHostKeyAsync(
        string expectedCurrentFingerprint,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposeRequested();
        if (string.IsNullOrWhiteSpace(expectedCurrentFingerprint))
        {
            throw new ArgumentException("The previously trusted fingerprint is required.", nameof(expectedCurrentFingerprint));
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _operationGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var (presented, trusted) = PendingKeyPair();
            if (presented is null
                || trusted is null
                || !trusted.HostKey.HasFingerprint(expectedCurrentFingerprint)
                || SshHostKeyPolicy.Evaluate(presented, trusted) != SshHostKeyTrustDecision.Changed)
            {
                throw new InvalidOperationException("The changed SSH host key and previously trusted fingerprint must be reviewed again.");
            }

            await _knownHosts.SetAsync(
                new KnownHostKey { HostKey = presented, TrustedAtUtc = DateTimeOffset.UtcNow },
                expectedCurrentFingerprint,
                linked.Token).ConfigureAwait(false);
            ClearPendingKey(presented);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public Task<IReadOnlyList<SftpEntry>> ListDirectoryAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        var normalized = SftpRemotePath.Normalize(path);
        return RunSerializedAsync(async token =>
        {
            var transport = ConnectedTransport();
            try
            {
                return await transport.ListDirectoryAsync(normalized, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (IsFileOperationException(exception))
            {
                throw TranslateFileFailure(exception, "list the remote directory");
            }
        }, cancellationToken);
    }

    public Task<bool> ExistsAsync(string remotePath, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeFilePath(remotePath);
        return RunSerializedAsync(async token =>
        {
            var transport = ConnectedTransport();
            try
            {
                return await transport.ExistsAsync(normalized, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (IsFileOperationException(exception))
            {
                throw TranslateFileFailure(exception, "check the remote destination");
            }
        }, cancellationToken);
    }

    public Task UploadAsync(
        string localFilePath,
        string remoteFilePath,
        bool overwrite = false,
        IProgress<SftpTransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var localPath = NormalizeLocalFilePath(localFilePath);
        var remotePath = NormalizeFilePath(remoteFilePath);
        return RunTransferAsync(async token =>
        {
            var transport = ConnectedTransport();
            try
            {
                if (!overwrite && await transport.ExistsAsync(remotePath, token).ConfigureAwait(false))
                {
                    throw new SftpUserException("The remote destination already exists. Confirm overwrite before replacing it.");
                }

                var length = new FileInfo(localPath).Length;
                progress?.Report(new SftpTransferProgress(0, length));
                var numericProgress = progress is null
                    ? null
                    : new InlineProgress<long>(value => progress.Report(new SftpTransferProgress(value, length)));
                await using (var input = new FileStream(
                    localPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    128 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await transport.UploadAsync(input, remotePath, overwrite, numericProgress, token).ConfigureAwait(false);
                    await input.FlushAsync(token).ConfigureAwait(false);
                }

                progress?.Report(new SftpTransferProgress(length, length));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SftpUserException)
            {
                throw;
            }
            catch (Exception exception) when (IsFileOperationException(exception))
            {
                throw TranslateFileFailure(exception, "upload the file");
            }
        }, cancellationToken);
    }

    public Task DownloadAsync(
        string remoteFilePath,
        string localFilePath,
        bool overwrite = false,
        IProgress<SftpTransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var remotePath = NormalizeFilePath(remoteFilePath);
        var localPath = NormalizeLocalFilePath(localFilePath);
        return RunTransferAsync(async token =>
        {
            var transport = ConnectedTransport();
            string? temporaryPath = null;
            try
            {
                if (!overwrite && File.Exists(localPath))
                {
                    throw new SftpUserException("The local destination already exists. Confirm overwrite before replacing it.");
                }

                var length = await transport.GetFileSizeAsync(remotePath, token).ConfigureAwait(false);
                progress?.Report(new SftpTransferProgress(0, length));
                var directory = Path.GetDirectoryName(localPath)
                    ?? throw new SftpUserException("Choose a local file inside an existing folder.");
                var temporaryName = $".{Path.GetFileName(localPath)}.{Guid.NewGuid():N}.relaydeck-download";
                temporaryPath = Path.Combine(directory, temporaryName);
                var numericProgress = progress is null
                    ? null
                    : new InlineProgress<long>(value => progress.Report(new SftpTransferProgress(value, length)));
                await using (var output = new FileStream(
                    temporaryPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    128 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await transport.DownloadAsync(remotePath, output, numericProgress, token).ConfigureAwait(false);
                    await output.FlushAsync(token).ConfigureAwait(false);
                }

                File.Move(temporaryPath, localPath, overwrite);
                temporaryPath = null;
                progress?.Report(new SftpTransferProgress(length, length));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (SftpUserException)
            {
                throw;
            }
            catch (Exception exception) when (IsFileOperationException(exception))
            {
                throw TranslateFileFailure(exception, "download the file");
            }
            finally
            {
                if (temporaryPath is not null)
                {
                    TryDeleteTemporaryFile(temporaryPath);
                }
            }
        }, cancellationToken);
    }

    public void CancelActiveTransfer()
    {
        lock (_transferSync)
        {
            _activeTransfer?.Cancel();
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
        {
            if (_disposeTask is null)
            {
                _disposeRequested = true;
                _lifetime.Cancel();
                CancelActiveTransfer();
                _disposeTask = DisposeCoreAsync();
            }

            return new ValueTask(_disposeTask);
        }
    }

    private async Task RunTransferAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        ThrowIfDisposeRequested();
        if (Interlocked.CompareExchange(ref _transferRunning, 1, 0) != 0)
        {
            throw new SftpUserException("Another file transfer is still running. Cancel or wait for it before starting another.");
        }

        using var active = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        lock (_transferSync)
        {
            _activeTransfer = active;
        }

        try
        {
            await RunSerializedAsync(operation, active.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_transferSync)
            {
                if (ReferenceEquals(_activeTransfer, active))
                {
                    _activeTransfer = null;
                }
            }

            Interlocked.Exchange(ref _transferRunning, 0);
        }
    }

    private async Task RunSerializedAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        ThrowIfDisposeRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _operationGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            await operation(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task<T> RunSerializedAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        ThrowIfDisposeRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _operationGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            return await operation(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    private async Task ConnectUnderLockAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposeRequested();
        if (Descriptor.State is SessionState.Connected or SessionState.Connecting)
        {
            return;
        }

        if (Descriptor.State != SessionState.Disconnected)
        {
            await DisconnectUnderLockAsync(cancellationToken).ConfigureAwait(false);
        }

        var attempt = _state.BeginConnect();
        _attempt = attempt;
        ClearPendingKey();
        ISftpTransport? transport = null;
        try
        {
            var trusted = await _knownHosts.GetAsync(Profile.HostName, Profile.Port, cancellationToken).ConfigureAwait(false);
            var credential = Profile.SshAuthentication == SshAuthenticationKind.PrivateKey
                ? await _credentialProvider.GetPrivateKeyPassphraseAsync(Profile, cancellationToken).ConfigureAwait(false)
                : await _credentialProvider.GetPasswordAsync(Profile, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (credential is null)
            {
                throw new OperationCanceledException("The credential prompt was cancelled.", cancellationToken);
            }

            transport = _transportFactory.Create();
            transport.TransportError += (_, _) => OnTransportError(attempt);
            await transport.ConnectAsync(
                Profile,
                credential,
                presented => AuthorizeHostKey(attempt, trusted, presented),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfDisposeRequested();

            _transport = transport;
            if (!_state.TryMarkConnected(attempt))
            {
                throw new InvalidOperationException("The SFTP connection attempt is no longer current.");
            }
        }
        catch (OperationCanceledException)
        {
            if (transport is not null)
            {
                await DisposeTransportSafelyAsync(transport).ConfigureAwait(false);
            }

            _state.TryMarkDisconnected(attempt);
            throw;
        }
        catch (Exception exception) when (IsTransportException(exception) || exception is UnauthorizedAccessException)
        {
            if (transport is not null)
            {
                await DisposeTransportSafelyAsync(transport).ConfigureAwait(false);
            }

            _state.TryMarkFaulted(attempt, DescribeConnectionFailure(exception));
        }
    }

    private async Task DisconnectUnderLockAsync(CancellationToken cancellationToken)
    {
        if (Descriptor.State == SessionState.Disconnected)
        {
            return;
        }

        var attempt = _attempt;
        if (Descriptor.State == SessionState.Connected)
        {
            _state.BeginDisconnect();
        }

        var transport = _transport;
        _transport = null;
        try
        {
            if (transport is not null)
            {
                await transport.DisconnectAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (IsTransportException(exception))
        {
            throw new InvalidOperationException("The SFTP connection did not disconnect cleanly; its local resources were released.");
        }
        finally
        {
            if (transport is not null)
            {
                await DisposeTransportSafelyAsync(transport).ConfigureAwait(false);
            }

            if (attempt is not null)
            {
                _state.TryMarkDisconnected(attempt);
            }
        }
    }

    private bool AuthorizeHostKey(ConnectionAttempt attempt, KnownHostKey? trusted, SshHostKey presented)
    {
        var decision = SshHostKeyPolicy.Evaluate(presented, trusted);
        if (decision == SshHostKeyTrustDecision.Trusted)
        {
            return true;
        }

        lock (_hostKeySync)
        {
            if (_attempt == attempt && !_disposeRequested)
            {
                _pendingHostKey = presented;
                _pendingTrustedHostKey = trusted;
            }
        }

        return false;
    }

    private void OnTransportError(ConnectionAttempt attempt)
    {
        if (_attempt == attempt && !_disposeRequested && Descriptor.State == SessionState.Connected)
        {
            _state.TryMarkFaulted(attempt, "The SFTP transport reported an error. Reconnect or review the endpoint and network.");
        }
    }

    private string DescribeConnectionFailure(Exception exception)
    {
        switch (PendingHostKeyDecision)
        {
            case SshHostKeyTrustDecision.Unknown:
                return "This SSH host is not trusted yet. Review its SHA-256 fingerprint and explicitly trust it before using SFTP.";
            case SshHostKeyTrustDecision.Changed:
                return "The SSH host key has changed. SFTP is blocked until the old and new fingerprints are explicitly reviewed.";
        }

        return exception switch
        {
            SshPrivateKeyException => exception.Message,
            SshAuthenticationException when Profile.SshAuthentication == SshAuthenticationKind.PrivateKey =>
                "SSH key authentication failed. Check the username, private key, and passphrase, then retry.",
            SshAuthenticationException => "SSH authentication failed. Check the username and password, then retry.",
            SshOperationTimeoutException => "The SFTP connection timed out. Check the endpoint and network, then retry.",
            SocketException or IOException => "The SFTP endpoint could not be reached. Check the hostname, port, and network.",
            UnauthorizedAccessException => "SSH credentials or local host-key data could not be accessed. Review permissions and retry.",
            SshConnectionException => "The SFTP connection could not be established. Review host verification and server configuration.",
            SshException => "The SFTP subsystem could not be started. Review the server configuration and retry.",
            _ => "The SFTP session could not be started. Review the profile and local SSH components, then retry.",
        };
    }

    private Exception TranslateFileFailure(Exception exception, string operation)
    {
        if (exception is SshConnectionException or SocketException)
        {
            if (_attempt is not null && Descriptor.State == SessionState.Connected)
            {
                _state.TryMarkFaulted(_attempt, "The SFTP connection was lost. Reconnect before retrying the file operation.");
            }

            return new InvalidOperationException("The SFTP connection was lost. Reconnect before retrying the file operation.");
        }

        return exception switch
        {
            SftpPermissionDeniedException => new InvalidOperationException(
                $"Could not {operation}: the remote host denied permission. Review remote permissions or choose another location."),
            SftpPathNotFoundException => new InvalidOperationException(
                $"Could not {operation}: the remote file or directory was not found. Refresh and retry."),
            SshOperationTimeoutException => new InvalidOperationException(
                $"Could not {operation} before the operation timed out. Check the connection and retry."),
            FileNotFoundException or DirectoryNotFoundException => new InvalidOperationException(
                $"Could not {operation}: the local file or folder was not found. Choose an existing location and retry."),
            UnauthorizedAccessException => new InvalidOperationException(
                $"Could not {operation}: access was denied. Review local file and remote permissions."),
            SshException => new InvalidOperationException(
                $"Could not {operation}. Review the remote path, available access, and SFTP connection, then retry."),
            IOException => new InvalidOperationException(
                $"Could not {operation}. Check local file access, available disk space, and whether the destination already exists."),
            _ => new InvalidOperationException(
                $"Could not {operation}. No credentials or path details were retained. Reconnect and retry."),
        };
    }

    private ISftpTransport ConnectedTransport() =>
        Descriptor.State == SessionState.Connected && _transport is not null
            ? _transport
            : throw new SftpUserException("The SFTP browser is not connected. Connect or reconnect before continuing.");

    private async Task DisposeCoreAsync()
    {
        await _operationGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await DisconnectUnderLockAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Disposal still releases local resources after a disconnect failure.
        }
        finally
        {
            _lifetime.Dispose();
            _operationGate.Release();
        }
    }

    private (SshHostKey? Presented, KnownHostKey? Trusted) PendingKeyPair()
    {
        lock (_hostKeySync)
        {
            return (_pendingHostKey, _pendingTrustedHostKey);
        }
    }

    private void ClearPendingKey(SshHostKey? expected = null)
    {
        lock (_hostKeySync)
        {
            if (expected is null || ReferenceEquals(expected, _pendingHostKey))
            {
                _pendingHostKey = null;
                _pendingTrustedHostKey = null;
            }
        }
    }

    private static string NormalizeFilePath(string path)
    {
        var normalized = SftpRemotePath.Normalize(path);
        if (normalized == "/")
        {
            throw new ArgumentException("Choose a remote file path, not the root directory.", nameof(path));
        }

        return normalized;
    }

    private static string NormalizeLocalFilePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Choose a local file path.", nameof(path));
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArgumentException("Choose a valid local file path.", nameof(path));
        }
    }

    private static async Task DisposeTransportSafelyAsync(ISftpTransport transport)
    {
        try
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Preserve the primary result; no exception details or paths are logged.
        }
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The selected destination was never replaced. A temporary file may require manual cleanup.
        }
    }

    private static bool IsTransportException(Exception exception) =>
        exception is SshPrivateKeyException or SshException or SocketException or IOException or InvalidOperationException;

    private static bool IsFileOperationException(Exception exception) => exception
        is SshException or SocketException or IOException or UnauthorizedAccessException or InvalidOperationException;

    private void ThrowIfDisposeRequested() => ObjectDisposedException.ThrowIf(_disposeRequested, this);

    private sealed class SftpUserException(string message) : InvalidOperationException(message);
}
