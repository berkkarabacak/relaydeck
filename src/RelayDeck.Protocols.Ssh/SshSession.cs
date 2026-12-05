using System.Net.Sockets;
using Renci.SshNet.Common;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

/// <summary>An asynchronously connected SSH shell with explicit, persistent host-key trust decisions.</summary>
public sealed class SshSession : IRemoteSession
{
    private readonly ISessionCredentialProvider _credentialProvider;
    private readonly IKnownHostStore _knownHosts;
    private readonly ISshTransportFactory _transportFactory;
    private readonly SessionStateMachine _state;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _hostKeySync = new();
    private readonly object _disposeSync = new();

    private ConnectionAttempt? _attempt;
    private ISshTransport? _transport;
    private SshHostKey? _pendingHostKey;
    private KnownHostKey? _pendingTrustedHostKey;
    private Task? _disposeTask;
    private volatile bool _disposeRequested;

    public SshSession(
        ServerProfile profile,
        ISessionCredentialProvider credentialProvider,
        IKnownHostStore knownHosts,
        Guid? sessionId = null)
        : this(profile, credentialProvider, knownHosts, new SshNetTransportFactory(), sessionId)
    {
    }

    internal SshSession(
        ServerProfile profile,
        ISessionCredentialProvider credentialProvider,
        IKnownHostStore knownHosts,
        ISshTransportFactory transportFactory,
        Guid? sessionId = null)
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
        _state = new SessionStateMachine(sessionId ?? Guid.NewGuid(), profile.Id, profile.Protocol);
        _state.StateChanged += (_, args) => StateChanged?.Invoke(this, args);
    }

    public ServerProfile Profile { get; }
    public SessionDescriptor Descriptor => _state.Snapshot;
    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;
    public event EventHandler<SshOutputEventArgs>? OutputReceived;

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
        await _lifecycleGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            await DisconnectUnderLockAsync(linked.Token).ConfigureAwait(false);
            await ConnectUnderLockAsync(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task TrustUnknownHostKeyAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposeRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _lifecycleGate.WaitAsync(linked.Token).ConfigureAwait(false);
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
            _lifecycleGate.Release();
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
        await _lifecycleGate.WaitAsync(linked.Token).ConfigureAwait(false);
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
            _lifecycleGate.Release();
        }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        await RunSerializedAsync(async token =>
        {
            if (Descriptor.State != SessionState.Connected || _transport is null)
            {
                throw new InvalidOperationException("The SSH shell is not connected.");
            }

            try
            {
                await _transport.WriteAsync(data, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (IsTransportException(exception))
            {
                _state.TryMarkFaulted(_attempt!, "The SSH shell could not send input. Reconnect before typing again.");
                throw new InvalidOperationException("The SSH shell could not send input. Reconnect before typing again.");
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public Task ResizeAsync(
        uint columns,
        uint rows,
        uint width = 0,
        uint height = 0,
        CancellationToken cancellationToken = default)
    {
        if (columns == 0 || rows == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(columns), "Terminal rows and columns must be positive.");
        }

        return RunSerializedAsync(async token =>
        {
            if (Descriptor.State != SessionState.Connected || _transport is null)
            {
                return;
            }

            try
            {
                await _transport.ResizeAsync(columns, rows, width, height, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception) when (IsTransportException(exception))
            {
                _state.TryMarkFaulted(_attempt!, "The SSH terminal size could not be updated. Reconnect and retry.");
                throw new InvalidOperationException("The SSH terminal size could not be updated. Reconnect and retry.");
            }
        }, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
        {
            if (_disposeTask is null)
            {
                _disposeRequested = true;
                _lifetime.Cancel();
                _disposeTask = DisposeCoreAsync();
            }

            return new ValueTask(_disposeTask);
        }
    }

    private async Task RunSerializedAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        ThrowIfDisposeRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _lifecycleGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            await operation(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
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
        ISshTransport? transport = null;
        try
        {
            var trusted = await _knownHosts.GetAsync(Profile.HostName, Profile.Port, cancellationToken)
                .ConfigureAwait(false);
            var credential = Profile.SshAuthentication == SshAuthenticationKind.PrivateKey
                ? await _credentialProvider.GetPrivateKeyPassphraseAsync(Profile, cancellationToken).ConfigureAwait(false)
                : await _credentialProvider.GetPasswordAsync(Profile, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (credential is null)
            {
                throw new OperationCanceledException("The credential prompt was cancelled.", cancellationToken);
            }

            transport = _transportFactory.Create();
            transport.OutputReceived += (_, data) => OnOutput(attempt, data);
            transport.Disconnected += (_, _) => OnRemoteDisconnect(attempt);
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
                throw new InvalidOperationException("The SSH connection attempt is no longer current.");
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
            throw new InvalidOperationException("The SSH connection did not disconnect cleanly; its local resources were released.");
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

    private void OnOutput(ConnectionAttempt attempt, byte[] data)
    {
        if (_attempt != attempt || _disposeRequested)
        {
            return;
        }

        OutputReceived?.Invoke(this, new SshOutputEventArgs(Descriptor.SessionId, data));
    }

    private void OnRemoteDisconnect(ConnectionAttempt attempt)
    {
        if (_attempt == attempt && !_disposeRequested && Descriptor.State == SessionState.Connected)
        {
            _state.TryMarkFaulted(attempt, "The remote SSH host closed the shell. Reconnect when ready; use tmux remotely for persistent shells.");
        }
    }

    private void OnTransportError(ConnectionAttempt attempt)
    {
        if (_attempt == attempt && !_disposeRequested && Descriptor.State == SessionState.Connected)
        {
            _state.TryMarkFaulted(attempt, "The SSH transport reported an error. Reconnect or review the endpoint and network.");
        }
    }

    private string DescribeConnectionFailure(Exception exception)
    {
        switch (PendingHostKeyDecision)
        {
            case SshHostKeyTrustDecision.Unknown:
                return "This SSH host is not trusted yet. Review its SHA-256 fingerprint and explicitly trust it before retrying.";
            case SshHostKeyTrustDecision.Changed:
                return "The SSH host key has changed. The connection is blocked until the old and new fingerprints are explicitly reviewed.";
        }

        return exception switch
        {
            SshPrivateKeyException => exception.Message,
            SshAuthenticationException when Profile.SshAuthentication == SshAuthenticationKind.PrivateKey =>
                "SSH key authentication failed. Check the username, private key, and passphrase, then retry.",
            SshAuthenticationException => "SSH authentication failed. Check the username and password, then retry.",
            SshOperationTimeoutException => "The SSH connection timed out. Check the endpoint and network, then retry.",
            SocketException or IOException => "The SSH endpoint could not be reached. Check the hostname, port, and network.",
            UnauthorizedAccessException => "SSH credentials or local host-key data could not be accessed. Review permissions and retry.",
            SshConnectionException => "The SSH connection could not be established. Review host verification and server configuration.",
            SshException => "The SSH shell could not be started. Review the server configuration and retry.",
            _ => "The SSH session could not be started. Review the profile and local SSH components, then retry.",
        };
    }

    private async Task DisposeCoreAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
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
            _lifecycleGate.Release();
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

    private static async Task DisposeTransportSafelyAsync(ISshTransport transport)
    {
        try
        {
            await transport.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Preserve the primary connection/disconnection result; no exception details are logged.
        }
    }

    private static bool IsTransportException(Exception exception) =>
        exception is SshPrivateKeyException or SshException or SocketException or IOException or InvalidOperationException;

    private void ThrowIfDisposeRequested() => ObjectDisposedException.ThrowIf(_disposeRequested, this);
}
