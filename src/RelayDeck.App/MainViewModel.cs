using System.Collections.ObjectModel;
using System.IO;
using RelayDeck.Core;

namespace RelayDeck.App;

public sealed class MainViewModel : ObservableObject
{
    private readonly IServerProfileStore _profileStore;
    private readonly ICredentialStore _credentialStore;
    private readonly ISettingsStore? _settingsStore;
    private readonly Action<AppTheme>? _applyTheme;
    private AppSettings _settings = AppSettings.Default;
    private AppTheme _currentTheme = AppSettings.Default.Theme;
    private string _searchText = string.Empty;
    private ServerProfileItemViewModel? _selectedServer;
    private string _statusMessage = "Add a server to begin.";
    private bool _storageHealthy = true;
    private bool _settingsHealthy = true;
    private bool _themeChangeInProgress;
    private bool _initialized;
    private bool _shutdown;

    public MainViewModel(
        IServerProfileStore profileStore,
        IWorkspaceStore workspaceStore,
        ICredentialStore credentialStore,
        ISessionFactory sessionFactory,
        ISettingsStore? settingsStore = null,
        Action<AppTheme>? applyTheme = null)
    {
        _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        _settingsStore = settingsStore;
        _applyTheme = applyTheme;
        Sessions = new SessionCoordinator(sessionFactory, workspaceStore);
        Sessions.SessionStateChanged += (_, _) => RefreshSessionStates();
    }

    public ObservableCollection<ServerProfileItemViewModel> Servers { get; } = [];
    public ObservableCollection<ServerProfileItemViewModel> VisibleServers { get; } = [];
    public SessionCoordinator Sessions { get; }
    public bool HasServers => Servers.Count > 0;
    public bool HasNoVisibleServers => VisibleServers.Count == 0;
    public bool HasSessions => Sessions.Tabs.Count > 0;
    public AppTheme CurrentTheme => _currentTheme;
    public bool IsDarkTheme => CurrentTheme == AppTheme.Dark;
    public string ThemeToggleText => IsDarkTheme ? "Light theme" : "Dark theme";
    public string ThemeToggleToolTip => IsDarkTheme ? "Switch to the light theme" : "Switch to the dark theme";
    public string EmptyStateTitle => HasServers && !string.IsNullOrWhiteSpace(SearchText)
        ? "No matching servers"
        : "No saved servers";
    public string EmptyStateDescription => HasServers && !string.IsNullOrWhiteSpace(SearchText)
        ? "Try another name, hostname, username, or group, or clear the search."
        : "Add a server to begin.";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value ?? string.Empty))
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
        var settingsUnavailable = false;
        if (_settingsStore is not null)
        {
            try
            {
                _settings = await _settingsStore.LoadAsync(cancellationToken);
                ApplyTheme(_settings.Theme);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
            {
                _settingsHealthy = false;
                settingsUnavailable = true;
            }
        }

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
            StatusMessage = settingsUnavailable
                ? "The saved theme could not be read. It was left unchanged; repair or move the settings file before changing the theme."
                : profiles.Count == 0
                    ? "Add a server to begin."
                    : "Ready. Double-click an RDP or SSH server to connect.";
            OnPropertyChanged(nameof(HasSessions));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _storageHealthy = false;
            StatusMessage = "RelayDeck could not read its saved configuration. The files were left unchanged. Review the configuration folder before saving new changes.";
        }
    }

    public ServerEditorViewModel CreateEditor(ServerProfile? profile = null) => new(profile);

    public Task<bool> ToggleThemeAsync(CancellationToken cancellationToken = default) =>
        SetThemeAsync(IsDarkTheme ? AppTheme.Light : AppTheme.Dark, cancellationToken);

    public async Task<bool> SetThemeAsync(AppTheme theme, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(theme))
        {
            StatusMessage = "Choose a supported application theme.";
            return false;
        }

        if (theme == CurrentTheme)
        {
            return true;
        }

        if (_themeChangeInProgress)
        {
            return false;
        }

        if (_settingsStore is not null && !_settingsHealthy)
        {
            StatusMessage = "The theme cannot be changed until the unreadable settings file is repaired or moved aside.";
            return false;
        }

        var previousTheme = CurrentTheme;
        var updatedSettings = _settings with { Theme = theme };
        _themeChangeInProgress = true;
        try
        {
            ApplyTheme(theme);
            if (_settingsStore is not null)
            {
                await _settingsStore.SaveAsync(updatedSettings, cancellationToken);
                _settings = updatedSettings;
            }

            StatusMessage = _settingsStore is null
                ? $"{theme} theme applied for this session."
                : $"{theme} theme saved.";
            return true;
        }
        catch (OperationCanceledException)
        {
            ApplyTheme(previousTheme);
            throw;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            ApplyTheme(previousTheme);
            StatusMessage = "The theme preference could not be saved. The previous theme was restored; check the application-data folder and retry.";
            return false;
        }
        finally
        {
            _themeChangeInProgress = false;
        }
    }

    public async Task<bool> SaveServerAsync(
        ServerEditorViewModel editor,
        string credential,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(credential);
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

            var reference = CredentialReference.ForProfile(profile.Id);
            var canDeleteOriginal = editor.HasStoredCredential
                && !snapshot.Any(other => other.Id != profile.Id && other.Credential == reference);
            if (canDeleteOriginal && (profile.Credential is null || editor.CredentialPurposeChanged))
            {
                _credentialStore.Delete(reference);
            }

            if (profile.Credential is not null && credential.Length > 0)
            {
                _credentialStore.Save(profile.Credential, credential);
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
            StatusMessage = $"{profile.DisplayName} was saved. Credentials are never written to server configuration files.";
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
            StatusMessage = "Server duplicated. Its saved credential was not copied; enter one when you connect or edit the profile.";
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

    private void ApplyTheme(AppTheme theme)
    {
        _applyTheme?.Invoke(theme);
        _currentTheme = theme;
        OnPropertyChanged(nameof(CurrentTheme));
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(ThemeToggleText));
        OnPropertyChanged(nameof(ThemeToggleToolTip));
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        var matches = Servers
            .Where(server => query.Length == 0
                || server.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || server.Profile.HostName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || server.Profile.Username.Contains(query, StringComparison.OrdinalIgnoreCase)
                || server.GroupText.Contains(query, StringComparison.OrdinalIgnoreCase))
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
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateDescription));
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
