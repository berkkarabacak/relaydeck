using System.Collections.ObjectModel;
using System.IO;
using RelayDeck.Core;

namespace RelayDeck.App;

public sealed class MainViewModel : ObservableObject
{
    private readonly IServerProfileStore _profileStore;
    private readonly ICredentialStore _credentialStore;
    private string _searchText = string.Empty;
    private ServerProfileItemViewModel? _selectedServer;
    private string _statusMessage = "Add a server to begin.";
    private bool _storageHealthy = true;
    private bool _initialized;
    private bool _shutdown;

    public MainViewModel(
        IServerProfileStore profileStore,
        IWorkspaceStore workspaceStore,
        ICredentialStore credentialStore,
        ISessionFactory sessionFactory)
    {
        _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        Sessions = new SessionCoordinator(sessionFactory, workspaceStore);
        Sessions.SessionStateChanged += (_, _) => RefreshSessionStates();
    }

    public ObservableCollection<ServerProfileItemViewModel> Servers { get; } = [];
    public ObservableCollection<ServerProfileItemViewModel> VisibleServers { get; } = [];
    public SessionCoordinator Sessions { get; }
    public bool HasServers => Servers.Count > 0;
    public bool HasNoVisibleServers => VisibleServers.Count == 0;
    public bool HasSessions => Sessions.Tabs.Count > 0;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public ServerProfileItemViewModel? SelectedServer
    {
        get => _selectedServer;
        set => Set(ref _selectedServer, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => Set(ref _statusMessage, value);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        try
        {
            var profiles = await _profileStore.LoadAsync(cancellationToken);
            foreach (var profile in profiles.OrderBy(profile => profile.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            {
                Servers.Add(new ServerProfileItemViewModel(profile));
            }

            ApplyFilter();
            SelectedServer = VisibleServers.FirstOrDefault();
            await Sessions.RestoreAsync(profiles, cancellationToken);
            RefreshSessionStates();
            StatusMessage = profiles.Count == 0
                ? "Add a server to begin."
                : "Ready. Double-click an RDP server to connect.";
            OnPropertyChanged(nameof(HasSessions));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _storageHealthy = false;
            StatusMessage = "RelayDeck could not read its saved configuration. The files were left unchanged. Review the configuration folder before saving new changes.";
        }
    }

    public ServerEditorViewModel CreateEditor(ServerProfile? profile = null) => new(profile);

    public async Task<bool> SaveServerAsync(
        ServerEditorViewModel editor,
        string password,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(password);
        if (!_storageHealthy)
        {
            StatusMessage = "Saving is disabled until the unreadable configuration is repaired or moved aside.";
            return false;
        }

        ServerProfile profile;
        try
        {
            profile = editor.BuildProfile();
        }
        catch (InvalidDataException exception)
        {
            StatusMessage = exception.Message;
            return false;
        }

        var existingIndex = Servers
            .Select((server, index) => (server, index))
            .FirstOrDefault(item => item.server.Id == profile.Id).index;
        var isExisting = Servers.Any(server => server.Id == profile.Id);

        try
        {
            var snapshot = Servers.Select(server => server.Profile)
                .Where(server => server.Id != profile.Id)
                .Append(profile)
                .ToArray();
            await _profileStore.SaveAsync(snapshot, cancellationToken);

            if (profile.Credential is not null && password.Length > 0)
            {
                _credentialStore.Save(profile.Credential, password);
            }
            else if (profile.Credential is null && editor.HasStoredCredential
                && !snapshot.Any(other => other.Id != profile.Id && other.Credential == CredentialReference.ForProfile(profile.Id)))
            {
                _credentialStore.Delete(CredentialReference.ForProfile(profile.Id));
            }

            if (isExisting)
            {
                Servers[existingIndex] = new ServerProfileItemViewModel(profile);
            }
            else
            {
                Servers.Add(new ServerProfileItemViewModel(profile));
            }

            ApplyFilter();
            SelectedServer = VisibleServers.FirstOrDefault(server => server.Id == profile.Id);
            OnPropertyChanged(nameof(HasServers));
            StatusMessage = $"{profile.DisplayName} was saved. Passwords are never written to server configuration files.";
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusMessage = "The server or credential could not be saved. Review the configuration and Windows Credential Manager, then retry.";
            return false;
        }
    }

    public async Task DeleteServerAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var server = Servers.FirstOrDefault(item => item.Id == profileId);
        if (server is null)
        {
            return;
        }

        var tab = Sessions.Tabs.FirstOrDefault(item => item.ProfileId == profileId);
        if (tab is not null)
        {
            await Sessions.CloseAsync(tab.Id, cancellationToken);
        }

        var remaining = Servers.Where(item => item.Id != profileId).Select(item => item.Profile).ToArray();
        try
        {
            await _profileStore.SaveAsync(remaining, cancellationToken);
            if (server.Profile.Credential is not null
                && !remaining.Any(profile => profile.Credential == server.Profile.Credential))
            {
                _credentialStore.Delete(server.Profile.Credential);
            }

            Servers.Remove(server);
            ApplyFilter();
            SelectedServer = VisibleServers.FirstOrDefault();
            OnPropertyChanged(nameof(HasServers));
            StatusMessage = "The saved server and its unused credential reference were removed.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusMessage = "The server could not be fully removed. Check the configuration and Windows Credential Manager, then retry.";
        }
    }

    public async Task DuplicateServerAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var source = Servers.FirstOrDefault(item => item.Id == profileId)?.Profile;
        if (source is null)
        {
            return;
        }

        var duplicate = source.Duplicate();
        try
        {
            await _profileStore.SaveAsync(Servers.Select(item => item.Profile).Append(duplicate).ToArray(), cancellationToken);
            var item = new ServerProfileItemViewModel(duplicate);
            Servers.Add(item);
            ApplyFilter();
            SelectedServer = VisibleServers.FirstOrDefault(server => server.Id == duplicate.Id);
            StatusMessage = "Server duplicated. Its password was not copied; enter it when you connect or edit the profile.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            StatusMessage = "The server could not be duplicated. Your saved servers were not changed.";
        }
    }

    public async Task ConnectSelectedAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedServer is null)
        {
            StatusMessage = "Select a saved server first.";
            return;
        }

        if (!SelectedServer.CanConnect)
        {
            StatusMessage = "SSH profiles can be saved, but terminal connections are not available in this RDP preview.";
            return;
        }

        await Sessions.ConnectAsync(SelectedServer.Profile, cancellationToken);
        OnPropertyChanged(nameof(HasSessions));
        if (Sessions.LastError is not null)
        {
            StatusMessage = Sessions.LastError;
        }
    }

    public async Task ShutdownAsync()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        if (_initialized)
        {
            await Sessions.DisposeAsync();
        }
    }

    private void ApplyFilter()
    {
        var matches = Servers
            .Where(server => string.IsNullOrWhiteSpace(SearchText)
                || server.DisplayName.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase)
                || server.Profile.HostName.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase)
                || server.GroupText.Contains(SearchText.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(server => server.GroupText, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(server => server.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
        VisibleServers.Clear();
        foreach (var server in matches)
        {
            VisibleServers.Add(server);
        }

        if (SelectedServer is null || !matches.Contains(SelectedServer))
        {
            SelectedServer = matches.FirstOrDefault();
        }

        OnPropertyChanged(nameof(HasNoVisibleServers));
    }

    private void RefreshSessionStates()
    {
        foreach (var server in Servers)
        {
            var tab = Sessions.Tabs.FirstOrDefault(item => item.ProfileId == server.Id);
            server.SetState(tab?.State ?? SessionState.Disconnected);
        }

        OnPropertyChanged(nameof(HasSessions));
    }
}
