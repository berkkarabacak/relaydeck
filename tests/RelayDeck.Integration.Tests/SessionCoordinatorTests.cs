using RelayDeck.App;
using RelayDeck.Core;

namespace RelayDeck.Integration.Tests;

public sealed class SessionCoordinatorTests
{
    [Fact]
    public async Task ConnectTwice_ReusesProfileTabAndDoesNotDisconnect()
    {
        var factory = new FakeSessionFactory();
        var store = new MemoryWorkspaceStore();
        await using var coordinator = new SessionCoordinator(factory, store);
        var profile = ValidProfile();

        await coordinator.ConnectAsync(profile);
        var tab = coordinator.Tabs.Single();
        await coordinator.ConnectAsync(profile);

        Assert.Single(coordinator.Tabs);
        Assert.Same(tab, coordinator.ActiveTab);
        Assert.Equal(1, factory.Sessions.Single().ConnectCount);
        Assert.Equal(0, factory.Sessions.Single().DisconnectCount);
        Assert.Equal(profile.Id, store.LastSaved.SessionProfiles[tab.Id]);
    }

    [Fact]
    public async Task ClosingOneTab_DisposesOnlyThatSession()
    {
        var factory = new FakeSessionFactory();
        await using var coordinator = new SessionCoordinator(factory, new MemoryWorkspaceStore());
        var first = ValidProfile("First");
        var second = ValidProfile("Second");
        await coordinator.ConnectAsync(first);
        await coordinator.ConnectAsync(second);
        var closed = coordinator.Tabs.First();
        var retained = coordinator.Tabs.Last();

        await coordinator.CloseAsync(closed.Id);

        Assert.True(((FakeSession)closed.Session).Disposed);
        Assert.Equal(1, ((FakeSession)closed.Session).DisconnectCount);
        Assert.False(((FakeSession)retained.Session).Disposed);
        Assert.Equal(SessionState.Connected, retained.State);
        Assert.Same(retained, coordinator.ActiveTab);
        Assert.DoesNotContain(coordinator.Snapshot.SessionOrder, id => id == closed.Id);
    }

    [Fact]
    public async Task ClosingWithWorkspaceSaveFailure_ReleasesOnlyTargetAndReportsError()
    {
        var factory = new FakeSessionFactory();
        var store = new MemoryWorkspaceStore();
        await using var coordinator = new SessionCoordinator(factory, store);
        await coordinator.ConnectAsync(ValidProfile("First"));
        await coordinator.ConnectAsync(ValidProfile("Second"));
        var closed = coordinator.Tabs.First();
        var retained = coordinator.Tabs.Last();
        store.SaveException = new IOException("simulated workspace write failure");

        await coordinator.CloseAsync(closed.Id);

        Assert.True(((FakeSession)closed.Session).Disposed);
        Assert.Equal(1, ((FakeSession)closed.Session).DisconnectCount);
        Assert.False(((FakeSession)retained.Session).Disposed);
        Assert.Equal(SessionState.Connected, retained.State);
        Assert.Same(retained, coordinator.ActiveTab);
        Assert.DoesNotContain(coordinator.Tabs, tab => tab.Id == closed.Id);
        Assert.DoesNotContain(coordinator.Snapshot.SessionOrder, id => id == closed.Id);
        Assert.Equal("The workspace could not be saved. Your other sessions remain open.", coordinator.LastError);
    }

    [Fact]
    public async Task DisposeWithWorkspaceSaveFailure_ReleasesEverySession()
    {
        var factory = new FakeSessionFactory();
        var store = new MemoryWorkspaceStore();
        var coordinator = new SessionCoordinator(factory, store);
        await coordinator.ConnectAsync(ValidProfile("First"));
        await coordinator.ConnectAsync(ValidProfile("Second"));
        store.SaveException = new IOException("simulated workspace write failure");

        await coordinator.DisposeAsync();
        await coordinator.DisposeAsync();

        Assert.All(factory.Sessions, session =>
        {
            Assert.True(session.Disposed);
            Assert.Equal(1, session.DisconnectCount);
            Assert.Equal(SessionState.Disconnected, session.Descriptor.State);
        });
        Assert.Empty(coordinator.Tabs);
        Assert.Null(coordinator.ActiveTab);
        Assert.Empty(coordinator.Snapshot.SessionOrder);
        Assert.Equal("The workspace could not be saved. Your other sessions remain open.", coordinator.LastError);
    }

    [Fact]
    public async Task ConcurrentDispose_AwaitsTheSameSessionCleanup()
    {
        var factory = new FakeSessionFactory();
        var coordinator = new SessionCoordinator(factory, new MemoryWorkspaceStore());
        await coordinator.ConnectAsync(ValidProfile());
        var session = factory.Sessions.Single();
        session.UseDisposeGate = true;

        var firstDispose = coordinator.DisposeAsync().AsTask();
        var secondDispose = coordinator.DisposeAsync().AsTask();
        try
        {
            await session.DisposeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Same(firstDispose, secondDispose);
            Assert.False(firstDispose.IsCompleted);
            Assert.False(session.Disposed);

            session.DisposeGate.TrySetResult();
            await Task.WhenAll(firstDispose, secondDispose).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(session.Disposed);
            Assert.Empty(coordinator.Tabs);
            Assert.Empty(coordinator.Snapshot.SessionOrder);
        }
        finally
        {
            session.DisposeGate.TrySetResult();
            await firstDispose.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Restore_ReusesSessionIdsAndNeverAutoConnects()
    {
        var first = ValidProfile("First");
        var second = ValidProfile("Second");
        var factory = new FakeSessionFactory();
        var store = new MemoryWorkspaceStore();
        await using (var coordinator = new SessionCoordinator(factory, store))
        {
            await coordinator.ConnectAsync(first);
            await coordinator.ConnectAsync(second);
            coordinator.ActiveTab = coordinator.Tabs.First();
            await store.SaveAsync(coordinator.Snapshot);
        }

        var restoredFactory = new FakeSessionFactory();
        await using var restored = new SessionCoordinator(restoredFactory, store);
        await restored.RestoreAsync([first, second]);

        Assert.Equal(2, restored.Tabs.Count);
        Assert.All(restoredFactory.Sessions, session => Assert.Equal(0, session.ConnectCount));
        Assert.All(restored.Tabs, tab => Assert.Equal(SessionState.Disconnected, tab.State));
        Assert.Equal(first.Id, restored.ActiveTab?.ProfileId);
        Assert.Equal(store.LastSaved.SessionOrder, restored.Snapshot.SessionOrder);
    }

    [Fact]
    public async Task LateStaleEvents_DoNotChangeCurrentTabState()
    {
        var factory = new FakeSessionFactory();
        await using var coordinator = new SessionCoordinator(factory, new MemoryWorkspaceStore());
        var profile = ValidProfile();
        await coordinator.ConnectAsync(profile);
        var session = factory.Sessions.Single();
        var stale = new ConnectionAttempt(session.Descriptor.SessionId, Guid.NewGuid(), 0);

        Assert.False(session.StateMachine.TryMarkFaulted(stale, "stale event"));
        Assert.Equal(SessionState.Connected, coordinator.Tabs.Single().State);

        session.RemoteFault(7);
        Assert.Equal(SessionState.Faulted, coordinator.Tabs.Single().State);
        await coordinator.ReconnectAsync(coordinator.Tabs.Single().Id);
        Assert.Equal(SessionState.Connected, coordinator.Tabs.Single().State);
        Assert.Equal(2, session.ConnectCount);
    }

    private static ServerProfile ValidProfile(string name = "Test server") => ServerProfile.Create(ConnectionProtocol.Rdp) with
    {
        DisplayName = name,
        HostName = "server.test",
        Username = "tester",
    };

    private sealed class MemoryWorkspaceStore : IWorkspaceStore
    {
        public WorkspaceState LastSaved { get; private set; } = WorkspaceState.Empty;
        public Exception? SaveException { get; set; }
        public Task<WorkspaceState> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(LastSaved);
        public Task SaveAsync(WorkspaceState workspace, CancellationToken cancellationToken = default)
        {
            if (SaveException is not null)
            {
                throw SaveException;
            }

            LastSaved = workspace;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSessionFactory : ISessionFactory
    {
        public List<FakeSession> Sessions { get; } = [];
        public IRemoteSession Create(ServerProfile profile, Guid sessionId)
        {
            var session = new FakeSession(profile, sessionId);
            Sessions.Add(session);
            return session;
        }
    }

    private sealed class FakeSession : IRemoteSession
    {
        private ConnectionAttempt? _attempt;
        public FakeSession(ServerProfile profile, Guid id)
        {
            Profile = profile;
            StateMachine = new SessionStateMachine(id, profile.Id, profile.Protocol);
            StateMachine.StateChanged += (_, args) => StateChanged?.Invoke(this, args);
        }

        public ServerProfile Profile { get; }
        public SessionStateMachine StateMachine { get; }
        public SessionDescriptor Descriptor => StateMachine.Snapshot;
        public int ConnectCount { get; private set; }
        public int DisconnectCount { get; private set; }
        public bool Disposed { get; private set; }
        public bool UseDisposeGate { get; set; }
        public TaskCompletionSource DisposeStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DisposeGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public event EventHandler<SessionStateChangedEventArgs>? StateChanged;

        public Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            if (Descriptor.State is SessionState.Connecting or SessionState.Connected)
            {
                return Task.CompletedTask;
            }

            ConnectCount++;
            _attempt = StateMachine.BeginConnect();
            StateMachine.TryMarkConnected(_attempt);
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            if (Descriptor.State == SessionState.Disconnected || _attempt is null)
            {
                return Task.CompletedTask;
            }

            DisconnectCount++;
            if (Descriptor.State == SessionState.Connected)
            {
                StateMachine.BeginDisconnect();
            }

            StateMachine.TryMarkDisconnected(_attempt);
            return Task.CompletedTask;
        }

        public async Task ReconnectAsync(CancellationToken cancellationToken = default)
        {
            await DisconnectAsync(cancellationToken);
            await ConnectAsync(cancellationToken);
        }

        public void RemoteFault(int code) => StateMachine.TryMarkFaulted(_attempt!, $"test fault {code}");

        public async ValueTask DisposeAsync()
        {
            DisposeStarted.TrySetResult();
            if (UseDisposeGate)
            {
                await DisposeGate.Task;
            }

            Disposed = true;
        }
    }
}
