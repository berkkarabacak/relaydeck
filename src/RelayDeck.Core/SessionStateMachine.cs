namespace RelayDeck.Core;

public sealed class SessionStateMachine
{
    private readonly object _sync = new();
    private ConnectionAttempt? _attempt;
    private SessionDescriptor _snapshot;
    private DateTimeOffset? _changedAt;

    public SessionStateMachine(Guid sessionId, Guid profileId, ConnectionProtocol protocol)
    {
        if (sessionId == Guid.Empty || profileId == Guid.Empty)
        {
            throw new ArgumentException("Session and profile IDs must be non-empty.");
        }

        if (!Enum.IsDefined(protocol))
        {
            throw new ArgumentOutOfRangeException(nameof(protocol));
        }

        _snapshot = new SessionDescriptor(sessionId, profileId, protocol, SessionState.Disconnected, null, 0);
    }

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;

    public SessionDescriptor Snapshot
    {
        get
        {
            lock (_sync)
            {
                return _snapshot;
            }
        }
    }

    public ConnectionAttempt BeginConnect()
    {
        SessionStateChangedEventArgs? changed;
        ConnectionAttempt attempt;

        lock (_sync)
        {
            if (_snapshot.State is SessionState.Connecting or SessionState.Connected or SessionState.Disconnecting)
            {
                throw new InvalidOperationException($"Cannot connect while the session is {_snapshot.State}.");
            }

            attempt = new ConnectionAttempt(_snapshot.SessionId, Guid.NewGuid(), _snapshot.Revision + 1);
            _attempt = attempt;
            changed = TransitionLocked(SessionState.Connecting, null, attempt.Revision);
        }

        Publish(changed);
        return attempt;
    }

    public bool TryMarkConnected(ConnectionAttempt attempt) =>
        TryTransition(attempt, SessionState.Connecting, SessionState.Connected, null);

    public bool TryMarkFaulted(ConnectionAttempt attempt, string diagnostic)
    {
        if (string.IsNullOrWhiteSpace(diagnostic))
        {
            throw new ArgumentException("A non-secret diagnostic is required.", nameof(diagnostic));
        }

        return TryTransition(
            attempt,
            null,
            SessionState.Faulted,
            diagnostic,
            SessionState.Connecting,
            SessionState.Connected,
            SessionState.Disconnecting);
    }

    public ConnectionAttempt BeginDisconnect()
    {
        SessionStateChangedEventArgs? changed;
        ConnectionAttempt attempt;

        lock (_sync)
        {
            if (_snapshot.State != SessionState.Connected || _attempt is null)
            {
                throw new InvalidOperationException("Only a connected session can begin disconnecting.");
            }

            attempt = _attempt;
            changed = TransitionLocked(SessionState.Disconnecting, null, _snapshot.Revision + 1);
        }

        Publish(changed);
        return attempt;
    }

    public bool TryMarkDisconnected(ConnectionAttempt attempt) => TryTransition(
        attempt,
        null,
        SessionState.Disconnected,
        null,
        SessionState.Connecting,
        SessionState.Disconnecting,
        SessionState.Faulted);

    private bool TryTransition(
        ConnectionAttempt attempt,
        SessionState? requiredState,
        SessionState targetState,
        string? diagnostic,
        params SessionState[]? additionalStates)
    {
        SessionStateChangedEventArgs? changed;
        var accepted = false;

        lock (_sync)
        {
            if (_attempt != attempt)
            {
                return false;
            }

            var stateAllowed = requiredState is null
                ? additionalStates?.Contains(_snapshot.State) == true
                : _snapshot.State == requiredState;

            if (!stateAllowed)
            {
                return false;
            }

            accepted = true;
            changed = TransitionLocked(targetState, diagnostic, _snapshot.Revision + 1);
        }

        if (accepted)
        {
            Publish(changed);
        }

        return accepted;
    }

    private SessionStateChangedEventArgs TransitionLocked(SessionState state, string? diagnostic, long revision)
    {
        _snapshot = new SessionDescriptor(
            _snapshot.SessionId,
            _snapshot.ProfileId,
            _snapshot.Protocol,
            state,
            diagnostic,
            revision);

        _changedAt = DateTimeOffset.UtcNow;
        return new SessionStateChangedEventArgs(_snapshot, _changedAt.Value);
    }

    private void Publish(SessionStateChangedEventArgs? changed)
    {
        if (changed is not null)
        {
            StateChanged?.Invoke(this, changed);
        }
    }
}
