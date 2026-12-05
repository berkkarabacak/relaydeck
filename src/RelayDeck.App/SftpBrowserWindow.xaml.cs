using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RelayDeck.Core;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.App;

public partial class SftpBrowserWindow : Window
{
    private readonly SftpBrowserViewModel _viewModel;
    private bool _closeComplete;

    public SftpBrowserWindow(SftpBrowserViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = viewModel;
        Loaded += SftpBrowserWindow_Loaded;
    }

    internal SftpBrowserViewModel ViewModel => _viewModel;

    private async void SftpBrowserWindow_Loaded(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(ConnectAndReviewAsync);

    private async void Connect_Click(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(ConnectAndReviewAsync);

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(() => _viewModel.RefreshAsync());

    private async void Up_Click(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(() => _viewModel.UpAsync());

    private async void Go_Click(object sender, RoutedEventArgs e) =>
        await RunUiActionAsync(() => _viewModel.GoAsync());

    private async void RemotePath_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel.CanNavigate)
        {
            e.Handled = true;
            await RunUiActionAsync(() => _viewModel.GoAsync());
        }
    }

    private async void Entries_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && EntriesList.ContainerFromElement(source) is ListViewItem
            && _viewModel.SelectedEntry is { IsDirectory: true })
        {
            await RunUiActionAsync(() => _viewModel.OpenSelectedAsync());
        }
    }

    private async void Entries_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel.SelectedEntry is { IsDirectory: true })
        {
            e.Handled = true;
            await RunUiActionAsync(() => _viewModel.OpenSelectedAsync());
        }
    }

    private async void Upload_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a local file to upload to the current remote directory",
            Filter = "All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await RunUiActionAsync(() => _viewModel.UploadAsync(
            dialog.FileName,
            () => MessageBox.Show(
                this,
                "The remote destination already exists. Replace it with the selected local file? A cancelled or interrupted replacement may leave a partial remote file.",
                "Confirm remote overwrite",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes));
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedEntry is not { IsDirectory: false } entry)
        {
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Choose the local destination for this remote file",
            Filter = "All files (*.*)|*.*",
            FileName = entry.Name,
            AddExtension = false,
            OverwritePrompt = false,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        await RunUiActionAsync(() => _viewModel.DownloadAsync(
            dialog.FileName,
            () => MessageBox.Show(
                this,
                "The local destination already exists. Replace it only after the complete remote file has been received?",
                "Confirm local overwrite",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes));
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _viewModel.CancelActiveTransfer();

    private async Task ConnectAndReviewAsync()
    {
        await _viewModel.ConnectAsync();
        var session = _viewModel.Session;
        if (session.PendingHostKey is not { } presented
            || session.PendingHostKeyDecision is not (SshHostKeyTrustDecision.Unknown or SshHostKeyTrustDecision.Changed))
        {
            return;
        }

        var trusted = session.PendingTrustedHostKey;
        var dialog = new HostKeyReviewWindow(presented, trusted, reconnect: false) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (trusted is null)
        {
            await session.TrustUnknownHostKeyAsync();
        }
        else
        {
            await session.TrustChangedHostKeyAsync(trusted.HostKey.Fingerprint);
        }

        await _viewModel.ConnectAsync();
    }

    internal async Task DisposeAndCloseAsync()
    {
        if (_closeComplete)
        {
            return;
        }

        IsEnabled = false;
        await _viewModel.DisposeAsync();
        _closeComplete = true;
        Close();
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
            MessageBox.Show(
                this,
                "The SFTP window could not complete the action. Other RelayDeck sessions were left open.",
                "SFTP preview",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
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
            await _viewModel.DisposeAsync();
        }
        catch (Exception)
        {
            MessageBox.Show(
                this,
                "The SFTP connection may not have closed cleanly. Its local window will now close without affecting other sessions.",
                "SFTP preview",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            _closeComplete = true;
            _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }
}
