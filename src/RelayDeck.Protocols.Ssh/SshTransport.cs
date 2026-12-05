using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

internal interface ISshTransportFactory
{
    ISshTransport Create();
}

internal interface ISshTransport : IAsyncDisposable
{
    event EventHandler<byte[]>? OutputReceived;
    event EventHandler? Disconnected;
    event EventHandler? TransportError;

    Task ConnectAsync(
        ServerProfile profile,
        string credential,
        Func<SshHostKey, bool> authorizeHostKey,
        CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);
    Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);
    Task ResizeAsync(uint columns, uint rows, uint width, uint height, CancellationToken cancellationToken);
}

internal sealed class SshNetTransportFactory : ISshTransportFactory
{
    public ISshTransport Create() => new SshNetTransport();
}

public sealed class SshOutputEventArgs : EventArgs
{
    public SshOutputEventArgs(Guid sessionId, ReadOnlySpan<byte> data)
    {
        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException("A non-empty session ID is required.", nameof(sessionId));
        }

        SessionId = sessionId;
        Data = data.ToArray();
    }

    public Guid SessionId { get; }
    public ReadOnlyMemory<byte> Data { get; }
}
