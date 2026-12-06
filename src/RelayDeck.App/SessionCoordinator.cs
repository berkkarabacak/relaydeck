using System.Collections.ObjectModel;
using RelayDeck.Core;

namespace RelayDeck.App;

/// <summary>UI-thread coordinator for independent protocol sessions and secret-free workspace persistence.</summary>
public sealed class SessionCoordinator : ObservableObject, IAsyncDisposable
{
    private readonly ISessionFactory _sessionFactory;
    private readonly IWorkspaceStore _workspaceStore;
    private readonly object _disposeSync = new();
    private WorkspaceState _workspace = WorkspaceState.Empty;
    private Task? _disposeTask;
    private SessionTabViewModel? _activeTab;
    private string? _lastError;
    private bool _disposed;

    public SessionCoordinator(ISessionFactory sessionFactory, IWorkspaceStore workspaceStore)
    {
        _sessionFactory = sessionFactory ?? throw new ArgumentNullException(nameof(sessionFactory));
        _workspaceStore = workspaceStore ?? throw new ArgumentNullException(nameof(workspaceStore));
    }

    public ObservableCollection<SessionTabViewModel> Tabs { get; } = [];
    public WorkspaceState Snapshot => _workspace;
    public event EventHandler<Guid>? SessionStateChanged;

    public SessionTabViewModel? ActiveTab
    {
        get => _activeTab;
        set
        {
            if (value is not null && !Tabs.Contains(value))
            {
                return;
            }

            if (Set(ref _activeTab, value) && value is not null)
            {
                _workspace = _workspace.Activate(value.Id);
                _ = SaveWorkspaceSafelyAsync();
            }
        }
    }

    public string? LastError
    {
        get => _lastError;
        private set => Set(ref _lastError, value);
    }

    public async Task RestoreAsync(IReadOnlyList<ServerProfile> profiles, CancellationToken cancellationToken = default)
    {
        var saved = await _workspaceStore.LoadAsync(cancellationToken);
        var byId = profiles.ToDictionary(profile => profile.Id);
        var restored = WorkspaceState.Empty;
        var restoredProfiles = new HashSet<Guid>();

        foreach (var sessionId in saved.SessionOrder)
        {
            if (!saved.SessionProfiles.TryGetValue(sessionId, out var profileId)
                || !byId.TryGetValue(profileId, out var profile)
                || !restoredProfiles.Add(profileId))
            {
                continue;
            }

            var session = _sessionFactory.Create(profile, sessionId);
            var tab = AddTab(session);
            restored = restored.AddSession(sessionId, profileId);
            if (saved.ActiveSessionId == sessionId)
            {
                _activeTab = tab;
            }
        }

        _workspace = _activeTab is null ? restored : restored.Activate(_activeTab.Id);
        if (_activeTab is null)
        {
            _activeTab = Tabs.FirstOrDefault();
        }

        OnPropertyChanged(nameof(ActiveTab));
        await SaveWorkspaceSafelyAsync(cancellationToken);
    }

    public async Task ConnectAsync(ServerProfile profile, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(profile);
        LastError = null;
        var tab = Tabs.FirstOrDefault(item => item.ProfileId == profile.Id);

        try
        {
            if (tab is null)
            {
                var session = _sessionFactory.Create(profile, Guid.NewGuid());
                tab = AddTab(session);
                _workspace = _workspace.AddSession(session.Descriptor.SessionId, profile.Id);
                ActiveTab = tab;
                await _workspaceStore.SaveAsync(_workspace, cancellationToken);
            }
            else
            {
                ActiveTab = tab;
            }

            if (tab.State == SessionState.Faulted)
            {
                await tab.Session.ReconnectAsync(cancellationToken);
            }
            else if (tab.State == SessionState.Disconnected)
            {
                await tab.Session.ConnectAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // A cancelled credential prompt leaves a disconnected tab available for retry.
        }
        catch (Exception)
        {
            LastError = "The connection action could not be completed. Review the session status and retry.";
        }
    }

    public async Task DisconnectAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var tab = FindTab(sessionId);
        if (tab is null || tab.State == SessionState.Disconnected)
        {
            return;
        }

        try
        {
            await tab.Session.DisconnectAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            LastError = "The session did not disconnect cleanly. Close the tab to release its local resources.";
        }
    }

    public async Task ReconnectAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var tab = FindTab(sessionId);
        if (tab is null)
        {
            return;
        }

        ActiveTab = tab;
        LastError = null;
        try
        {
            await tab.Session.ReconnectAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            LastError = "The session could not reconnect. Check the endpoint and your credentials, then retry.";
        }
    }

    public async Task CloseAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        var tab = FindTab(sessionId);
        if (tab is null)
        {
            return;
        }

        LastError = null;
        try
        {
            await tab.Session.DisconnectAsync(cancellationToken);
        }
        catch (Exception)
        {
            LastError = "The client was closed after a disconnect error. Other sessions were not affected.";
        }
        finally
        {
            tab.Session.StateChanged -= OnSessionStateChanged;
            _workspace = _workspace.RemoveSession(sessionId);
            Tabs.Remove(tab);
            if (ReferenceEquals(ActiveTab, tab))
            {
                _activeTab = null;
                ActiveTab = Tabs.FirstOrDefault();
            }

            await tab.Session.DisposeAsync();
            await SaveWorkspaceSafelyAsync(cancellationToken);
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
        {
            if (_disposeTask is null)
            {
                _disposed = true;
                _disposeTask = DisposeCoreAsync();
            }

            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        await SaveWorkspaceSafelyAsync();
        foreach (var tab in Tabs.ToArray())
        {
            tab.Session.StateChanged -= OnSessionStateChanged;
            try
            {
                await tab.Session.DisconnectAsync();
            }
            catch (Exception)
            {
                // Disposal below still releases this session's local resources.
            }

            await tab.Session.DisposeAsync();
        }

        Tabs.Clear();
        _activeTab = null;
        _workspace = WorkspaceState.Empty;
    }

    private SessionTabViewModel AddTab(IRemoteSession session)
    {
        var tab = new SessionTabViewModel(session);
        session.StateChanged += OnSessionStateChanged;
        Tabs.Add(tab);
        return tab;
    }

    private void OnSessionStateChanged(object? sender, SessionStateChangedEventArgs args)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher?.CheckAccess() == false)
        {
            _ = dispatcher.BeginInvoke(new Action(() => OnSessionStateChanged(sender, args)));
            return;
        }

        var tab = FindTab(args.Snapshot.SessionId);
        if (tab is null || !ReferenceEquals(tab.Session, sender))
        {
            return;
        }

        tab.Update(args.Snapshot);
        SessionStateChanged?.Invoke(this, tab.ProfileId);
    }

    private SessionTabViewModel? FindTab(Guid sessionId) => Tabs.FirstOrDefault(tab => tab.Id == sessionId);

    private async Task SaveWorkspaceSafelyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _workspaceStore.SaveAsync(_workspace, cancellationToken);
        }
        catch (Exception)
        {
            LastError = "The workspace could not be saved. Your other sessions remain open.";
        }
    }

    public async Task MoveAsync(Guid sessionId, int newIndex)
    {
        var tab = FindTab(sessionId);
        if (tab is null || newIndex < 0 || newIndex >= Tabs.Count)
        {
            return;
        }

        var oldIndex = Tabs.IndexOf(tab);
        Tabs.Move(oldIndex, newIndex);
        _workspace = _workspace.MoveSession(sessionId, newIndex);
        await _workspaceStore.SaveAsync(_workspace);
    }
}
