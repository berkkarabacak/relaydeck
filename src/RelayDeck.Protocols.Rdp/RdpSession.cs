using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Rdp;

/// <summary>
/// Owns one RDP ActiveX instance. Construct, connect, disconnect, and dispose on the owning WPF STA thread.
/// </summary>
public sealed class RdpSession : IRemoteSession
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan InitialDisconnectGrace = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(60);

    private readonly Dispatcher _dispatcher;
    private readonly ISessionCredentialProvider _credentialProvider;
    private readonly SessionStateMachine _state;
    private readonly RdpClientHost _host;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _disposeSync = new();

    private CancellationTokenSource? _monitorCancellation;
    private Task? _monitorTask;
    private Task? _disposeTask;
    private ConnectionAttempt? _attempt;
    private bool _disposeRequested;

    public RdpSession(
        ServerProfile profile,
        ISessionCredentialProvider credentialProvider,
        Guid? sessionId = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(credentialProvider);
        if (profile.Protocol != ConnectionProtocol.Rdp)
        {
            throw new ArgumentException("The profile must use RDP.", nameof(profile));
        }

        var errors = profile.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(Environment.NewLine, errors), nameof(profile));
        }

        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
        {
            throw new InvalidOperationException("RDP sessions must be created on an STA thread.");
        }

        Profile = profile;
        _credentialProvider = credentialProvider;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _state = new SessionStateMachine(sessionId ?? Guid.NewGuid(), profile.Id, profile.Protocol);
        _state.StateChanged += (_, args) => OnStateChanged(args);
        _host = new RdpClientHost { Dock = System.Windows.Forms.DockStyle.Fill };
        View = new WindowsFormsHost { Child = _host };
    }

    public ServerProfile Profile { get; }
    public WindowsFormsHost View { get; }
    public SessionDescriptor Descriptor => _state.Snapshot;

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;

    public Task ConnectAsync(CancellationToken cancellationToken = default) =>
        RunSerializedAsync(ConnectUnderLockAsync, cancellationToken);

    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        RunSerializedAsync(DisconnectUnderLockAsync, cancellationToken);

    public async Task ReconnectAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposeRequested();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        await _lifecycleGate.WaitAsync(linked.Token).ConfigureAwait(true);
        try
        {
            await DisconnectUnderLockAsync(linked.Token).ConfigureAwait(true);
            await ConnectUnderLockAsync(linked.Token).ConfigureAwait(true);
        }
        finally
        {
            _lifecycleGate.Release();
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
                _disposeTask = _dispatcher.CheckAccess()
                    ? DisposeOnOwnerThreadAsync()
                    : _dispatcher.InvokeAsync(DisposeOnOwnerThreadAsync).Task.Unwrap();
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
        await _lifecycleGate.WaitAsync(linked.Token).ConfigureAwait(true);
        try
        {
            await operation(linked.Token).ConfigureAwait(true);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task ConnectUnderLockAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposeRequested();
        _dispatcher.VerifyAccess();
        if (Descriptor.State is SessionState.Connected or SessionState.Connecting)
        {
            return;
        }

        if (Descriptor.State != SessionState.Disconnected)
        {
            await DisconnectUnderLockAsync(cancellationToken).ConfigureAwait(true);
        }

        var attempt = _state.BeginConnect();
        _attempt = attempt;
        try
        {
            var password = await _credentialProvider.GetPasswordAsync(Profile, cancellationToken).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (password is null)
            {
                throw new OperationCanceledException("The credential prompt was cancelled.", cancellationToken);
            }

            _dispatcher.VerifyAccess();
            _host.Configure(Profile, password);
            _host.Connect();

            _monitorCancellation?.Dispose();
            _monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetime.Token,
                cancellationToken);
            _monitorTask = MonitorAsync(attempt, _monitorCancellation.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || Descriptor.State == SessionState.Connecting)
        {
            _state.TryMarkDisconnected(attempt);
            throw;
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException or ArgumentException)
        {
            _state.TryMarkFaulted(
                attempt,
                "The remote desktop connection could not be started. Check the server, credentials, and Microsoft RDP components, then retry.");
        }
    }

    private async Task DisconnectUnderLockAsync(CancellationToken cancellationToken)
    {
        _dispatcher.VerifyAccess();
        if (Descriptor.State == SessionState.Disconnected)
        {
            return;
        }

        var attempt = _attempt;
        if (Descriptor.State == SessionState.Connected)
        {
            attempt = _state.BeginDisconnect();
        }

        _monitorCancellation?.Cancel();
        try
        {
            _host.Disconnect();
            if (attempt is not null)
            {
                _state.TryMarkDisconnected(attempt);
            }

            if (_monitorTask is not null)
            {
                await _monitorTask.ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        {
            if (attempt is not null)
            {
                _state.TryMarkFaulted(attempt, "The RDP client did not disconnect cleanly. Closing the tab will release its local resources.");
            }

            throw new InvalidOperationException("The RDP client did not disconnect cleanly. You can close this tab to release its resources.", exception);
        }
        finally
        {
            _monitorCancellation?.Dispose();
            _monitorCancellation = null;
            _monitorTask = null;
        }
    }

    private async Task MonitorAsync(ConnectionAttempt attempt, CancellationToken cancellationToken)
    {
        var elapsed = Stopwatch.StartNew();
        var wasConnected = false;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(true);
                var keepMonitoring = await _dispatcher.InvokeAsync(() =>
                {
                    if (cancellationToken.IsCancellationRequested || _disposeRequested)
                    {
                        return false;
                    }

                    var snapshot = _host.GetConnectionSnapshot();
                    if (snapshot.IsConnected)
                    {
                        wasConnected = true;
                        _state.TryMarkConnected(attempt);
                        return true;
                    }

                    if (wasConnected || Descriptor.State == SessionState.Connected)
                    {
                        _state.TryMarkFaulted(attempt, RdpDisconnectReason.Describe(snapshot.ExtendedDisconnectReason));
                        return false;
                    }

                    if (elapsed.Elapsed >= InitialDisconnectGrace && snapshot.ExtendedDisconnectReason != 0)
                    {
                        _state.TryMarkFaulted(attempt, RdpDisconnectReason.Describe(snapshot.ExtendedDisconnectReason));
                        return false;
                    }

                    if (elapsed.Elapsed >= ConnectionTimeout)
                    {
                        _state.TryMarkFaulted(attempt, "The remote desktop connection timed out. Check the endpoint and network, then retry.");
                        return false;
                    }

                    return Descriptor.State == SessionState.Connecting;
                }, DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(true);

                if (!keepMonitoring)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (!_disposeRequested && Descriptor.State == SessionState.Connecting)
            {
                await _dispatcher.InvokeAsync(() => _state.TryMarkDisconnected(attempt)).Task.ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        {
            if (!_disposeRequested)
            {
                await _dispatcher.InvokeAsync(() => _state.TryMarkFaulted(
                    attempt,
                    "The remote desktop status could not be read. Reconnect or close this tab.")).Task.ConfigureAwait(true);
            }
        }
    }

    private async Task DisposeOnOwnerThreadAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(true);
        try
        {
            await DisconnectUnderLockAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (InvalidOperationException)
        {
            // Continue releasing local resources; no remote-machine action is attempted.
        }
        finally
        {
            View.Child = null;
            _host.Dispose();
            View.Dispose();
            _lifetime.Dispose();
            _lifecycleGate.Release();
        }
    }

    private void OnStateChanged(SessionStateChangedEventArgs args) => StateChanged?.Invoke(this, args);

    private void ThrowIfDisposeRequested() => ObjectDisposedException.ThrowIf(_disposeRequested, this);
}
