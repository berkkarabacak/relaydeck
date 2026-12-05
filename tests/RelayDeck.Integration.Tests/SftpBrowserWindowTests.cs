using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using RelayDeck.App;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.Integration.Tests;

[CollectionDefinition(WpfApplicationCollection.Name, DisableParallelization = true)]
public sealed class WpfApplicationCollection
{
    public const string Name = "WPF application";
}

[Collection(WpfApplicationCollection.Name)]
public sealed class SftpBrowserWindowTests
{
    [Fact]
    public void ProgressBinding_IsExplicitlyOneWayOnAnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            RelayDeck.App.App? app = null;
            SftpSession? session = null;
            try
            {
                app = new RelayDeck.App.App();
                app.InitializeComponent();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                session = new SftpSession(
                    SftpSessionTests.ValidProfile(),
                    new SftpCredentialProvider("disposable-test-value"),
                    new SftpMemoryKnownHostStore(),
                    new FakeSftpTransportFactory());
                var browser = new SftpBrowserWindow(new SftpBrowserViewModel(session));

                var binding = BindingOperations.GetBinding(browser.TransferProgress, System.Windows.Controls.ProgressBar.ValueProperty);

                Assert.NotNull(binding);
                Assert.Equal(BindingMode.OneWay, binding.Mode);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                session?.DisposeAsync().AsTask().GetAwaiter().GetResult();
                app?.Shutdown();
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "The SFTP browser binding check timed out.");
        if (failure is not null)
        {
            throw new InvalidOperationException("The SFTP browser binding check failed.", failure);
        }
    }
}
