using System.IO;
using System.Windows;
using RelayDeck.Infrastructure;

namespace RelayDeck.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var overridePath = Environment.GetEnvironmentVariable("RELAYDECK_DATA_DIRECTORY");
            var paths = string.IsNullOrWhiteSpace(overridePath)
                ? RelayDeckDataPaths.ForCurrentUser()
                : new RelayDeckDataPaths(overridePath);
            var profiles = new ServerProfileStore(paths);
            var workspace = new WorkspaceStore(paths);
            var credentials = new WindowsCredentialStore();
            var credentialProvider = new PromptCredentialProvider(credentials);
            var knownHosts = new KnownHostsStore(paths);
            var sessions = new RelaySessionFactory(credentialProvider, knownHosts, paths);
            var settings = new SettingsStore(paths);
            var viewModel = new MainViewModel(
                profiles,
                workspace,
                credentials,
                sessions,
                settings,
                theme => ThemeManager.Apply(Resources, theme));
            MainWindow = new MainWindow(viewModel);
            MainWindow.Show();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                "RelayDeck could not initialize its local storage. No connection was started. Check the application-data folder and try again.",
                "RelayDeck",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
