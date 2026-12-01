namespace RelayDeck.Core;

public enum SessionState
{
    Disconnected = 0,
    Connecting = 1,
    Connected = 2,
    Disconnecting = 3,
    Faulted = 4,
}

public sealed record ConnectionAttempt(Guid SessionId, Guid Id, long Revision);

public sealed record SessionDescriptor(
    Guid SessionId,
    Guid ProfileId,
    ConnectionProtocol Protocol,
    SessionState State,
    string? Diagnostic,
    long Revision);

public sealed class SessionStateChangedEventArgs(SessionDescriptor snapshot, DateTimeOffset timestamp) : EventArgs
{
    public SessionDescriptor Snapshot { get; } = snapshot;
    public DateTimeOffset Timestamp { get; } = timestamp;
}
