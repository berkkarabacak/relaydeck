namespace RelayDeck.Core.Tests;

public sealed class SessionStateMachineTests
{
    [Fact]
    public void ConnectionLifecycle_PublishesOrderedSnapshots()
    {
        var machine = CreateMachine();
        var snapshots = new List<SessionDescriptor>();
        machine.StateChanged += (_, args) => snapshots.Add(args.Snapshot);

        var attempt = machine.BeginConnect();
        Assert.True(machine.TryMarkConnected(attempt));
        var disconnect = machine.BeginDisconnect();
        Assert.Equal(attempt.Id, disconnect.Id);
        Assert.True(machine.TryMarkDisconnected(disconnect));

        Assert.Equal(
            [SessionState.Connecting, SessionState.Connected, SessionState.Disconnecting, SessionState.Disconnected],
            snapshots.Select(snapshot => snapshot.State).ToArray());
        Assert.Equal([1L, 2L, 3L, 4L], snapshots.Select(snapshot => snapshot.Revision).ToArray());
        Assert.Equal(SessionState.Disconnected, machine.Snapshot.State);
    }

    [Fact]
    public void BeginConnect_RejectsBusySession()
    {
        var machine = CreateMachine();
        machine.BeginConnect();

        Assert.Throws<InvalidOperationException>(() => machine.BeginConnect());
    }

    [Fact]
    public void LateEvents_FromPreviousAttempt_CannotChangeState()
    {
        var machine = CreateMachine();
        var oldAttempt = machine.BeginConnect();
        Assert.True(machine.TryMarkFaulted(oldAttempt, "Connection failed"));
        var newAttempt = machine.BeginConnect();

        Assert.False(machine.TryMarkConnected(oldAttempt));
        Assert.False(machine.TryMarkDisconnected(oldAttempt));
        Assert.Equal(SessionState.Connecting, machine.Snapshot.State);
        Assert.Equal(newAttempt.Revision, machine.Snapshot.Revision);

        Assert.True(machine.TryMarkConnected(newAttempt));
        Assert.False(machine.TryMarkFaulted(oldAttempt, "Late failure"));
        Assert.Equal(SessionState.Connected, machine.Snapshot.State);
    }

    [Fact]
    public void TryMarkFaulted_RequiresDiagnostic()
    {
        var machine = CreateMachine();
        var attempt = machine.BeginConnect();

        Assert.Throws<ArgumentException>(() => machine.TryMarkFaulted(attempt, ""));
        Assert.Equal(SessionState.Connecting, machine.Snapshot.State);
    }

    [Fact]
    public void FaultedSession_CanCompleteDisconnectCleanup()
    {
        var machine = CreateMachine();
        var attempt = machine.BeginConnect();
        Assert.True(machine.TryMarkFaulted(attempt, "Connection failed"));

        Assert.True(machine.TryMarkDisconnected(attempt));
        Assert.Equal(SessionState.Disconnected, machine.Snapshot.State);
    }

    [Fact]
    public async Task ConcurrentConnectedEvents_AreAppliedOnce()
    {
        var machine = CreateMachine();
        var attempt = machine.BeginConnect();

        var results = await Task.WhenAll(
            Enumerable.Range(0, 32).Select(_ => Task.Run(() => machine.TryMarkConnected(attempt))));

        Assert.Equal(1, results.Count(result => result));
        Assert.Equal(SessionState.Connected, machine.Snapshot.State);
        Assert.Equal(2, machine.Snapshot.Revision);
    }

    private static SessionStateMachine CreateMachine() =>
        new(Guid.NewGuid(), Guid.NewGuid(), ConnectionProtocol.Rdp);
}
