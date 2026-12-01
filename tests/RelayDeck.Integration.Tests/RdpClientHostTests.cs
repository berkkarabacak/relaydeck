using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using RelayDeck.Core;
using RelayDeck.Protocols.Rdp;

namespace RelayDeck.Integration.Tests;

public sealed class RdpClientHostTests
{
    [WindowsInteractiveFact]
    public void FiveActiveXControls_CanBeEmbeddedConfiguredSwitchedResizedAndDisposed()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                RunHostingCheck();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "The RDP hosting check timed out.");
        if (failure is not null)
        {
            throw new InvalidOperationException("The RDP hosting check failed.", failure);
        }
    }

    private static void RunHostingCheck()
    {
        Exception? uiFailure = null;
        var window = new Window
        {
            Width = 1200,
            Height = 420,
            ShowInTaskbar = false,
            ShowActivated = false,
            Title = "RelayDeck RDP hosting check",
        };
        var grid = new Grid();
        var hosts = new List<WindowsFormsHost>();
        var controls = new List<RdpClientHost>();

        for (var index = 0; index < 5; index++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var control = new RdpClientHost();
            var host = new WindowsFormsHost { Child = control };
            Grid.SetColumn(host, index);
            grid.Children.Add(host);
            hosts.Add(host);
            controls.Add(control);
        }

        window.Content = grid;
        window.Loaded += async (_, _) =>
        {
            try
            {
                await Task.Delay(250);

                foreach (var control in controls)
                {
                    control.Configure(ValidProfile(), password: null);
                    var security = control.GetSecuritySnapshot();
                    Assert.Equal(1U, security.AuthenticationLevel);
                    Assert.True(security.CredSspEnabled);
                    Assert.True(security.ClipboardEnabled);
                    Assert.False(security.DrivesEnabled);
                    Assert.False(security.PrintersEnabled);
                    Assert.False(security.PortsEnabled);
                    Assert.False(security.SmartCardsEnabled);
                    Assert.False(control.GetConnectionSnapshot().IsConnected);
                }

                for (var index = 0; index < hosts.Count; index++)
                {
                    foreach (var host in hosts)
                    {
                        host.Visibility = Visibility.Collapsed;
                    }

                    hosts[index].Visibility = Visibility.Visible;
                    await Task.Delay(50);
                }

                foreach (var host in hosts)
                {
                    host.Visibility = Visibility.Visible;
                }

                window.Width = 1000;
                window.Height = 500;
                await Task.Delay(250);
            }
            catch (Exception exception)
            {
                uiFailure = exception;
            }
            finally
            {
                foreach (var host in hosts)
                {
                    host.Child = null;
                }

                foreach (var control in controls)
                {
                    control.Dispose();
                }

                grid.Children.Clear();
                window.Close();
            }
        };
        window.Closed += (_, _) => Dispatcher.CurrentDispatcher.InvokeShutdown();

        window.Show();
        Dispatcher.Run();

        if (uiFailure is not null)
        {
            throw new InvalidOperationException("The WPF/ActiveX hosting operation failed.", uiFailure);
        }
    }

    private static ServerProfile ValidProfile() => ServerProfile.Create(ConnectionProtocol.Rdp) with
    {
        DisplayName = "Disconnected hosting test",
        HostName = "rdp-test.invalid",
        Username = "tester",
    };

    private sealed class WindowsInteractiveFactAttribute : FactAttribute
    {
        public WindowsInteractiveFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "The RDP ActiveX control is available only on Windows.";
            }
            else if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true"
                || Environment.GetEnvironmentVariable("CI") == "true")
            {
                Skip = "Interactive ActiveX hosting requires a local Windows desktop.";
            }
        }
    }
}
