using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayDeck.Core;
using RelayDeck.Protocols.Rdp;

namespace RelayDeck.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _closeComplete;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = viewModel;
        _viewModel.Sessions.PropertyChanged += Sessions_PropertyChanged;
        _viewModel.Sessions.Tabs.CollectionChanged += Tabs_CollectionChanged;
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e) => await RunUiActionAsync(async () =>
    {
        await _viewModel.InitializeAsync();
        RefreshSessionContent();
    });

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
            await RunUiActionAsync(() => _viewModel.DeleteServerAsync(selected.Id));
        }
    }

    private async void ConnectSelected_Click(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(() => _viewModel.ConnectSelectedAsync());

    private async void ServerList_MouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        await RunUiActionAsync(() => _viewModel.ConnectSelectedAsync());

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
        if (_viewModel.Sessions.ActiveTab is not null)
        {
            await RunUiActionAsync(() => _viewModel.Sessions.ReconnectAsync(_viewModel.Sessions.ActiveTab.Id));
        }
    }

    private async void OpenEditor(ServerProfile? profile)
    {
        var editor = _viewModel.CreateEditor(profile);
        var dialog = new ServerEditorWindow(editor) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var password = dialog.ReadAndClearPassword();
        await RunUiActionAsync(() => _viewModel.SaveServerAsync(editor, password));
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
        if (ReferenceEquals(sender, _viewModel.Sessions.ActiveTab) && e.PropertyName == nameof(SessionTabViewModel.State))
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

        if (tab?.Session is RdpSession rdp && tab.State is SessionState.Connecting or SessionState.Connected or SessionState.Disconnecting)
        {
            SessionContent.Content = rdp.View;
            SessionMessage.Visibility = Visibility.Collapsed;
        }
        else
        {
            SessionMessage.Visibility = Visibility.Visible;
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
        catch (Exception)
        {
            MessageBox.Show(this, "The action could not be completed. Other sessions were left open.", "RelayDeck", MessageBoxButton.OK, MessageBoxImage.Error);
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
