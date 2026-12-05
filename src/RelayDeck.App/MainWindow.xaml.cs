using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using RelayDeck.Core;
using RelayDeck.Protocols.Rdp;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly string? _diagnosticsDirectory;
    private readonly Func<ServerProfile, SftpSession>? _createSftpSession;
    private readonly ILocalDiagnostics? _diagnostics;
    private readonly Dictionary<Guid, SftpBrowserWindow> _sftpBrowsers = [];
    private bool _closeComplete;

    public MainWindow(
        MainViewModel viewModel,
        string? diagnosticsDirectory = null,
        Func<ServerProfile, SftpSession>? createSftpSession = null,
        ILocalDiagnostics? diagnostics = null)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _diagnosticsDirectory = diagnosticsDirectory;
        _createSftpSession = createSftpSession;
        _diagnostics = diagnostics;
        InitializeComponent();
        DataContext = viewModel;
        ConfigureServerGrouping(viewModel.VisibleServers);
        _viewModel.Sessions.PropertyChanged += Sessions_PropertyChanged;
        _viewModel.Sessions.Tabs.CollectionChanged += Tabs_CollectionChanged;
        Loaded += MainWindow_Loaded;
    }

    internal static ICollectionView ConfigureServerGrouping(IEnumerable<ServerProfileItemViewModel> servers)
    {
        var view = CollectionViewSource.GetDefaultView(servers);
        view.GroupDescriptions.Clear();
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ServerProfileItemViewModel.GroupText)));
        view.Refresh();
        return view;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        await _viewModel.InitializeAsync();
        RefreshSessionContent();
    });

    private async void ToggleTheme_Click(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(() => _viewModel.ToggleThemeAsync());

    private void AddServer_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

    private void EditServer_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedServer is null)
        {
            return;
        }

        OpenEditor(_viewModel.SelectedServer.Profile);
    }

    private async void DuplicateServer_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedServer is not null)
        {
            await RunUiActionAsync(() => _viewModel.DuplicateServerAsync(_viewModel.SelectedServer.Id));
        }
    }

    private async void DeleteServer_Click(object sender, RoutedEventArgs e)
    {
        var selected = _viewModel.SelectedServer;
        if (selected is null)
        {
            return;
        }

        var result = MessageBox.Show(
            this,
            $"Remove {selected.DisplayName} from RelayDeck? Its open session will be disconnected and its unused saved credential will be deleted. The remote machine is not changed.",
            "Remove server",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning);
        if (result == MessageBoxResult.OK)
        {
            await RunUiActionAsync(async () =>
            {
                await CloseSftpBrowserAsync(selected.Id);
                await _viewModel.DeleteServerAsync(selected.Id);
            });
        }
    }

    private async void ConnectSelected_Click(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(ConnectAndReviewAsync);

    private async void OpenFiles_Click(object sender, RoutedEventArgs e)
    {
        var selected = _viewModel.SelectedServer;
        if (selected is null || selected.Profile.Protocol != ConnectionProtocol.Ssh || _createSftpSession is null)
        {
            return;
        }

        if (_sftpBrowsers.TryGetValue(selected.Id, out var existing))
        {
            existing.Activate();
            return;
        }

        SftpBrowserWindow? browser = null;
        var stage = "session creation";
        try
        {
            var session = _createSftpSession(selected.Profile);
            stage = "window construction";
            browser = new SftpBrowserWindow(new SftpBrowserViewModel(session, _diagnostics)) { Owner = this };
            stage = "window registration";
            _sftpBrowsers.Add(selected.Id, browser);
            browser.Closed += (_, _) => _sftpBrowsers.Remove(selected.Id);
            stage = "window display";
            browser.Show();
        }
        catch (Exception exception)
        {
            if (browser is not null)
            {
                _sftpBrowsers.Remove(selected.Id);
                await browser.ViewModel.DisposeAsync();
                if (browser.IsVisible)
                {
                    browser.Close();
                }
            }

            await _viewModel.LogDiagnosticAsync(
                "sftp.browser.open.failed",
                $"Failure stage: {stage}. Error type: {exception.GetType().FullName}.");
            MessageBox.Show(this, "The SFTP browser could not be opened. Other sessions were left unchanged.", "RelayDeck", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ServerList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Group headers expand/collapse; only a server row is allowed to start a connection.
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext
            is not ServerProfileItemViewModel server)
        {
            return;
        }

        _viewModel.SelectedServer = server;
        await RunUiActionAsync(ConnectAndReviewAsync);
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private async void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SessionTabViewModel tab })
        {
            await RunUiActionAsync(() => _viewModel.Sessions.CloseAsync(tab.Id));
        }
    }

    private async void DisconnectTab_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Sessions.ActiveTab is not null)
        {
            await RunUiActionAsync(() => _viewModel.Sessions.DisconnectAsync(_viewModel.Sessions.ActiveTab.Id));
        }
    }

    private async void ReconnectTab_Click(object sender, RoutedEventArgs e)
    {
        var tab = _viewModel.Sessions.ActiveTab;
        if (tab is not null)
        {
            await RunUiActionAsync(async () =>
            {
                await _viewModel.Sessions.ReconnectAsync(tab.Id);
                await ReviewSshHostKeyAsync();
            });
        }
    }

    private void Tools_Click(object sender, RoutedEventArgs e)
    {
        ToolsButton.ContextMenu.PlacementTarget = ToolsButton;
        ToolsButton.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        ToolsButton.ContextMenu.IsOpen = true;
    }

    private async void ImportConfiguration_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import RelayDeck servers",
            Filter = "RelayDeck configuration (*.relaydeck.json)|*.relaydeck.json|JSON files (*.json)|*.json",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) == true)
        {
            await RunUiActionAsync(() => _viewModel.ImportServersAsync(dialog.FileName));
        }
    }

    private async void ExportConfiguration_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export RelayDeck servers without credentials",
            Filter = "RelayDeck configuration (*.relaydeck.json)|*.relaydeck.json|JSON files (*.json)|*.json",
            FileName = $"relaydeck-{DateTime.Now:yyyy-MM-dd}.relaydeck.json",
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            await RunUiActionAsync(() => _viewModel.ExportServersAsync(dialog.FileName));
        }
    }

    private async void OpenDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (_diagnosticsDirectory is null)
        {
            return;
        }

        await RunUiActionAsync(async () =>
        {
            await _viewModel.LogDiagnosticAsync("diagnostics.opened", "The local diagnostics folder was opened by the user.");
            System.IO.Directory.CreateDirectory(_diagnosticsDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{_diagnosticsDirectory}\"",
                UseShellExecute = true,
            });
        });
    }

    private async void OpenEditor(ServerProfile? profile)
    {
        var editor = _viewModel.CreateEditor(profile);
        var dialog = new ServerEditorWindow(editor) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var credential = dialog.ReadAndClearPassword();
        await RunUiActionAsync(() => _viewModel.SaveServerAsync(editor, credential));
    }

    private async Task ConnectAndReviewAsync()
    {
        await _viewModel.ConnectSelectedAsync();
        await ReviewSshHostKeyAsync();
    }

    private async Task ReviewSshHostKeyAsync()
    {
        var tab = _viewModel.Sessions.ActiveTab;
        if (tab?.Session is not SshTerminalSession terminal
            || terminal.Ssh.PendingHostKey is not { } presented
            || terminal.Ssh.PendingHostKeyDecision is not (SshHostKeyTrustDecision.Unknown or SshHostKeyTrustDecision.Changed))
        {
            return;
        }

        var trusted = terminal.Ssh.PendingTrustedHostKey;
        var dialog = new HostKeyReviewWindow(presented, trusted) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (trusted is null)
        {
            await terminal.Ssh.TrustUnknownHostKeyAsync();
        }
        else
        {
            await terminal.Ssh.TrustChangedHostKeyAsync(trusted.HostKey.Fingerprint);
        }

        await _viewModel.Sessions.ReconnectAsync(tab.Id);
        RefreshSessionContent();
    }

    private void Sessions_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionCoordinator.ActiveTab))
        {
            RefreshSessionContent();
        }
    }

    private void Tabs_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
        {
            foreach (SessionTabViewModel tab in e.NewItems)
            {
                tab.PropertyChanged += SessionTab_PropertyChanged;
            }
        }

        if (e.OldItems is not null)
        {
            foreach (SessionTabViewModel tab in e.OldItems)
            {
                tab.PropertyChanged -= SessionTab_PropertyChanged;
            }
        }

        RefreshSessionContent();
    }

    private void SessionTab_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (ReferenceEquals(sender, _viewModel.Sessions.ActiveTab)
            && e.PropertyName is nameof(SessionTabViewModel.State) or nameof(SessionTabViewModel.RenderingError))
        {
            RefreshSessionContent();
        }
    }

    private void RefreshSessionContent()
    {
        var tab = _viewModel.Sessions.ActiveTab;
        WelcomePanel.Visibility = tab is null ? Visibility.Visible : Visibility.Collapsed;
        ActiveSessionPanel.Visibility = tab is null ? Visibility.Collapsed : Visibility.Visible;
        SessionContent.Content = null;

        if (tab is { RenderingError: null }
            && tab.State is SessionState.Connecting or SessionState.Connected or SessionState.Disconnecting)
        {
            if (tab.Session is RdpSession rdp)
            {
                SessionContent.Content = rdp.View;
            }
            else if (tab.Session is SshTerminalSession terminal)
            {
                terminal.View.ErrorOccurred -= Terminal_ErrorOccurred;
                terminal.View.ErrorOccurred += Terminal_ErrorOccurred;
                SessionContent.Content = terminal.View;
            }
        }

        SessionMessage.Visibility = SessionContent.Content is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Terminal_ErrorOccurred(object? sender, string diagnostic)
    {
        var tab = _viewModel.Sessions.Tabs.FirstOrDefault(item =>
            item.Session is SshTerminalSession terminal && ReferenceEquals(terminal.View, sender));
        if (tab is null)
        {
            return;
        }

        tab.SetRenderingError(diagnostic);
        if (ReferenceEquals(tab, _viewModel.Sessions.ActiveTab))
        {
            RefreshSessionContent();
        }
    }

    private async Task RunUiActionAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            await _viewModel.LogDiagnosticAsync("ui.action.failed", $"Error type: {exception.GetType().FullName}.");
            MessageBox.Show(this, "The action could not be completed. Other sessions were left open.", "RelayDeck", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task CloseSftpBrowserAsync(Guid profileId)
    {
        if (_sftpBrowsers.TryGetValue(profileId, out var browser))
        {
            await browser.DisposeAndCloseAsync();
            _sftpBrowsers.Remove(profileId);
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (_closeComplete)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        IsEnabled = false;
        try
        {
            foreach (var browser in _sftpBrowsers.Values.ToArray())
            {
                await browser.DisposeAndCloseAsync();
            }

            _sftpBrowsers.Clear();
            await _viewModel.ShutdownAsync();
        }
        catch (Exception)
        {
            MessageBox.Show(this, "Some local session resources may not have closed cleanly. RelayDeck will now exit.", "RelayDeck", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _closeComplete = true;
            // Let the cancelling WPF closing callback fully unwind before closing again.
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }
}
