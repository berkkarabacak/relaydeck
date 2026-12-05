using RelayDeck.Core;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.App;

/// <summary>App-layer composition of one SSH transport and its persistent terminal renderer.</summary>
public sealed class SshTerminalSession : IRemoteSession
{
    private readonly object _disposeSync = new();
    private Task? _disposeTask;

    public SshTerminalSession(SshSession session, TerminalView view)
    {
        Ssh = session ?? throw new ArgumentNullException(nameof(session));
        View = view ?? throw new ArgumentNullException(nameof(view));
        Ssh.StateChanged += (_, args) => StateChanged?.Invoke(this, args);
    }

    public SshSession Ssh { get; }
    public TerminalView View { get; }
    public ServerProfile Profile => Ssh.Profile;
    public SessionDescriptor Descriptor => Ssh.Descriptor;
    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;

    public Task ConnectAsync(CancellationToken cancellationToken = default) => Ssh.ConnectAsync(cancellationToken);
    public Task DisconnectAsync(CancellationToken cancellationToken = default) => Ssh.DisconnectAsync(cancellationToken);
    public Task ReconnectAsync(CancellationToken cancellationToken = default) => Ssh.ReconnectAsync(cancellationToken);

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
        await View.DisposeAsync().ConfigureAwait(false);
        await Ssh.DisposeAsync().ConfigureAwait(false);
    }
}
