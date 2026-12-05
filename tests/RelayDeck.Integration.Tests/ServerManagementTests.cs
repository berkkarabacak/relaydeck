using System.Text.Json;
using RelayDeck.App;
using RelayDeck.Core;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class ServerManagementTests
{
    [Fact]
    public void Editor_UsesProtocolDefaultsAndContainsNoPasswordProperty()
    {
        var editor = new ServerEditorViewModel();
        Assert.Equal("3389", editor.Port);
        editor.Protocol = ConnectionProtocol.Ssh;
        Assert.Equal("22", editor.Port);
        editor.Port = "2222";
        editor.Protocol = ConnectionProtocol.Rdp;
        Assert.Equal("2222", editor.Port);
        Assert.DoesNotContain(typeof(ServerEditorViewModel).GetProperties(), property =>
            property.PropertyType == typeof(string)
            && (property.Name.Contains("password", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("passphrase", StringComparison.OrdinalIgnoreCase)
                || property.Name.Contains("secret", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task SavedProfile_RoundTripsWithoutPasswordAndRestoresDisconnectedWorkspace()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var credentials = new MemoryCredentialStore();
        var factory = new FakeSessionFactory();
        var viewModel = new MainViewModel(
            new ServerProfileStore(paths),
            new WorkspaceStore(paths),
            credentials,
            factory);
        await viewModel.InitializeAsync();
        var editor = viewModel.CreateEditor();
        editor.DisplayName = "Local test";
        editor.HostName = "server.test";
        editor.Username = "tester";
        editor.Group = "Lab";
        editor.RememberCredential = true;

        Assert.True(await viewModel.SaveServerAsync(editor, "dummy-credential-value"));
        Assert.NotNull(credentials.LastSaved);
        Assert.DoesNotContain("dummy-credential-value", await File.ReadAllTextAsync(paths.ServersFile));
        Assert.Single(viewModel.Servers);
        await viewModel.ConnectSelectedAsync();
        var tabId = viewModel.Sessions.Tabs.Single().Id;
        await viewModel.ShutdownAsync();

        var restoredFactory = new FakeSessionFactory();
        var restored = new MainViewModel(
            new ServerProfileStore(paths),
            new WorkspaceStore(paths),
            credentials,
            restoredFactory);
        await restored.InitializeAsync();

        Assert.Single(restored.Servers);
        Assert.Single(restored.Sessions.Tabs);
        Assert.Equal(tabId, restored.Sessions.Tabs.Single().Id);
        Assert.Equal(SessionState.Disconnected, restored.Sessions.Tabs.Single().State);
        Assert.Empty(restoredFactory.Sessions.Single().States);
        Assert.DoesNotContain("dummy-credential-value", await File.ReadAllTextAsync(paths.WorkspaceFile));
        await restored.ShutdownAsync();
    }

    [Fact]
    public async Task Duplicate_HasDistinctIdAndNoCopiedCredential()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var viewModel = new MainViewModel(
            new ServerProfileStore(paths),
            new WorkspaceStore(paths),
            new MemoryCredentialStore(),
            new FakeSessionFactory());
        await viewModel.InitializeAsync();
        var editor = viewModel.CreateEditor();
        editor.DisplayName = new string('A', 100);
        editor.HostName = "server.test";
        editor.Username = "tester";
        editor.RememberCredential = true;
        Assert.True(await viewModel.SaveServerAsync(editor, string.Empty));

        await viewModel.DuplicateServerAsync(editor.BuildProfile().Id);

        Assert.Equal(2, viewModel.Servers.Count);
        var duplicate = viewModel.Servers.Select(server => server.Profile).Single(profile => profile.DisplayName.EndsWith(" (Copy)"));
        Assert.True(duplicate.Validate().Count == 0);
        Assert.Null(duplicate.Credential);
        Assert.NotEqual(editor.BuildProfile().Id, duplicate.Id);
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public void Search_SelectsTheVisibleServerForManagementActions()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var viewModel = new MainViewModel(
            new ServerProfileStore(paths),
            new WorkspaceStore(paths),
            new MemoryCredentialStore(),
            new FakeSessionFactory());
        var first = new ServerProfileItemViewModel(ServerProfile.Create(ConnectionProtocol.Rdp) with
        {
            DisplayName = "First", HostName = "first.test", Username = "tester",
        });
        var second = new ServerProfileItemViewModel(ServerProfile.Create(ConnectionProtocol.Rdp) with
        {
            DisplayName = "Second", HostName = "second.test", Username = "tester",
        });
        viewModel.Servers.Add(first);
        viewModel.Servers.Add(second);

        viewModel.SearchText = "second";

        Assert.Same(second, Assert.Single(viewModel.VisibleServers));
        Assert.Same(second, viewModel.SelectedServer);
    }

    private sealed class MemoryCredentialStore : ICredentialStore
    {
        public string? LastSaved { get; private set; }
        public string? Read(CredentialReference reference) => LastSaved;
        public void Save(CredentialReference reference, string secret) => LastSaved = secret;
        public void Delete(CredentialReference reference) => LastSaved = null;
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
        private readonly SessionStateMachine _state;
        private ConnectionAttempt? _attempt;
        public FakeSession(ServerProfile profile, Guid id)
        {
            Profile = profile;
            _state = new SessionStateMachine(id, profile.Id, profile.Protocol);
            _state.StateChanged += (_, args) => StateChanged?.Invoke(this, args);
        }
        public ServerProfile Profile { get; }
        public SessionDescriptor Descriptor => _state.Snapshot;
        public List<SessionState> States { get; } = [];
        public event EventHandler<SessionStateChangedEventArgs>? StateChanged;
        public Task ConnectAsync(CancellationToken cancellationToken = default)
        {
            _attempt = _state.BeginConnect();
            States.Add(_state.Snapshot.State);
            _state.TryMarkConnected(_attempt);
            States.Add(_state.Snapshot.State);
            return Task.CompletedTask;
        }
        public Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            if (_attempt is null || Descriptor.State == SessionState.Disconnected)
            {
                return Task.CompletedTask;
            }
            if (Descriptor.State == SessionState.Connected)
            {
                _state.BeginDisconnect();
            }
            _state.TryMarkDisconnected(_attempt);
            return Task.CompletedTask;
        }
        public async Task ReconnectAsync(CancellationToken cancellationToken = default)
        {
            await DisconnectAsync(cancellationToken);
            await ConnectAsync(cancellationToken);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
