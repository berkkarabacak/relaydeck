using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using RelayDeck.App;
using RelayDeck.Core;
using RelayDeck.Infrastructure;
using Color = System.Windows.Media.Color;

namespace RelayDeck.Integration.Tests;

public sealed class NavigationAndThemeTests
{
    [Fact]
    public void Search_UsesOrdinalIgnoreCaseAcrossUsernameAndGroup_AndPreservesVisibleSelection()
    {
        using var directory = new TemporaryDirectory();
        var viewModel = CreateViewModel(new RelayDeckDataPaths(directory.Root));
        var first = Item("Build server", "build.test", "administrator", "Production");
        var second = Item("Database", "database.test", "deploy", "Lab");
        viewModel.Servers.Add(first);
        viewModel.Servers.Add(second);
        viewModel.SelectedServer = second;

        viewModel.SearchText = "test";
        Assert.Equal(2, viewModel.VisibleServers.Count);
        Assert.Same(second, viewModel.SelectedServer);

        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            viewModel.SearchText = "ADMIN";
            Assert.Same(first, Assert.Single(viewModel.VisibleServers));
            Assert.Same(first, viewModel.SelectedServer);

            viewModel.SearchText = "lAb";
            Assert.Same(second, Assert.Single(viewModel.VisibleServers));
            Assert.Same(second, viewModel.SelectedServer);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void GroupedView_OrdersGroupsAndItems_AndRetainsLongNames()
    {
        using var directory = new TemporaryDirectory();
        var viewModel = CreateViewModel(new RelayDeckDataPaths(directory.Root));
        var longName = new string('N', 100);
        var longGroup = new string('L', 100);
        var zeta = Item("Zeta server", "zeta.test", "tester", "Zeta");
        var alpha = Item("Beta server", "beta.test", "tester", "Alpha");
        var anotherAlpha = Item("Another alpha", "another.test", "tester", "Alpha");
        var ungrouped = Item("Ungrouped server", "ungrouped.test", "tester", null);
        var extended = Item(longName, "long.test", "tester", longGroup);
        foreach (var server in new[] { zeta, alpha, ungrouped, extended, anotherAlpha })
        {
            viewModel.Servers.Add(server);
        }

        viewModel.SearchText = "test";
        var view = MainWindow.ConfigureServerGrouping(viewModel.VisibleServers);
        var groups = view.Groups!.Cast<CollectionViewGroup>().ToArray();

        Assert.Equal(new[] { "Alpha", longGroup, "Ungrouped", "Zeta" }, groups.Select(group => group.Name));
        Assert.Equal(2, groups[0].ItemCount);
        Assert.Equal(new[] { "Another alpha", "Beta server" },
            groups[0].Items.Cast<ServerProfileItemViewModel>().Select(item => item.DisplayName));
        Assert.Equal(longName, extended.DisplayName);
        Assert.Equal(longGroup, extended.GroupText);

        viewModel.SearchText = longGroup[^20..];
        Assert.Same(extended, Assert.Single(viewModel.VisibleServers));
        view.Refresh();
        var filteredGroup = Assert.Single(view.Groups!.Cast<CollectionViewGroup>());
        Assert.Equal(longGroup, filteredGroup.Name);
        Assert.Equal(1, filteredGroup.ItemCount);
    }

    [Fact]
    public void EmptyStates_DistinguishNoServersFromNoSearchResults()
    {
        using var directory = new TemporaryDirectory();
        var viewModel = CreateViewModel(new RelayDeckDataPaths(directory.Root));

        Assert.True(viewModel.HasNoVisibleServers);
        Assert.Equal("No saved servers", viewModel.EmptyStateTitle);
        Assert.Equal("Add a server to begin.", viewModel.EmptyStateDescription);

        viewModel.Servers.Add(Item("Only server", "only.test", "tester", null));
        viewModel.SearchText = "does not match";

        Assert.True(viewModel.HasNoVisibleServers);
        Assert.Null(viewModel.SelectedServer);
        Assert.Equal("No matching servers", viewModel.EmptyStateTitle);
        Assert.Contains("clear the search", viewModel.EmptyStateDescription, StringComparison.OrdinalIgnoreCase);

        viewModel.SearchText = string.Empty;
        Assert.False(viewModel.HasNoVisibleServers);
        Assert.NotNull(viewModel.SelectedServer);
    }

    [Fact]
    public async Task Theme_PersistsAcrossRestart_AndPreservesUnrelatedSettings()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var settingsStore = new SettingsStore(paths);
        await settingsStore.SaveAsync(AppSettings.Default with
        {
            SidebarCollapsed = true,
            RestoreWorkspace = false,
            ReconnectOnRestore = true,
        });
        var applied = new List<AppTheme>();
        var viewModel = CreateViewModel(paths, settingsStore, applied.Add);
        await viewModel.InitializeAsync();

        Assert.True(await viewModel.SetThemeAsync(AppTheme.Dark));
        Assert.Equal(AppTheme.Dark, viewModel.CurrentTheme);
        Assert.True(viewModel.IsDarkTheme);
        Assert.Equal("Light theme", viewModel.ThemeToggleText);
        Assert.Equal(new[] { AppTheme.Light, AppTheme.Dark }, applied);
        await viewModel.ShutdownAsync();

        var saved = await settingsStore.LoadAsync();
        Assert.Equal(AppTheme.Dark, saved.Theme);
        Assert.True(saved.SidebarCollapsed);
        Assert.False(saved.RestoreWorkspace);
        Assert.True(saved.ReconnectOnRestore);
        var json = await File.ReadAllTextAsync(paths.SettingsFile);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passphrase", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("privateKey", json, StringComparison.OrdinalIgnoreCase);

        var restoredApplied = new List<AppTheme>();
        var restored = CreateViewModel(paths, settingsStore, restoredApplied.Add);
        await restored.InitializeAsync();
        Assert.Equal(AppTheme.Dark, restored.CurrentTheme);
        Assert.Equal(AppTheme.Dark, Assert.Single(restoredApplied));
        await restored.ShutdownAsync();
    }

    [Fact]
    public async Task ThemeSaveFailure_RestoresPreviousTheme_AndDoesNotExposeDiagnosticDetails()
    {
        using var directory = new TemporaryDirectory();
        var store = new RejectingSettingsStore();
        var applied = new List<AppTheme>();
        var viewModel = CreateViewModel(new RelayDeckDataPaths(directory.Root), store, applied.Add);
        await viewModel.InitializeAsync();

        Assert.False(await viewModel.ToggleThemeAsync());

        Assert.Equal(AppTheme.Light, viewModel.CurrentTheme);
        Assert.Equal(new[] { AppTheme.Light, AppTheme.Dark, AppTheme.Light }, applied);
        Assert.Contains("previous theme was restored", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(RejectingSettingsStore.DiagnosticCanary, viewModel.StatusMessage, StringComparison.Ordinal);
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public void ThemeManager_ReplacesPaletteBrushes_InBothThemes()
    {
        var resources = new ResourceDictionary();
        foreach (var key in ThemeManager.ResourceKeys)
        {
            resources.Add(key, new SolidColorBrush(Colors.Transparent));
        }

        var originalSurface = (SolidColorBrush)resources["SurfaceBrush"];
        ThemeManager.Apply(resources, AppTheme.Dark);
        var darkSurface = Assert.IsType<SolidColorBrush>(resources["SurfaceBrush"]);
        var darkTooltipInk = Assert.IsType<SolidColorBrush>(resources["TooltipInkBrush"]);
        Assert.NotSame(originalSurface, darkSurface);
        Assert.Equal(ThemeManager.GetColor(AppTheme.Dark, "SurfaceBrush"), darkSurface.Color);
        Assert.Equal(ThemeManager.GetColor(AppTheme.Dark, "TooltipInkBrush"), darkTooltipInk.Color);

        ThemeManager.Apply(resources, AppTheme.Light);
        var lightSurface = Assert.IsType<SolidColorBrush>(resources["SurfaceBrush"]);
        var lightTooltipInk = Assert.IsType<SolidColorBrush>(resources["TooltipInkBrush"]);
        Assert.NotSame(darkSurface, lightSurface);
        Assert.Equal(ThemeManager.GetColor(AppTheme.Light, "SurfaceBrush"), lightSurface.Color);
        Assert.Equal(ThemeManager.GetColor(AppTheme.Light, "TooltipInkBrush"), lightTooltipInk.Color);
    }

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void ThemePalette_MaintainsReadableTextStatusAndFocusContrast(AppTheme theme)
    {
        AssertContrast(theme, "InkBrush", "SurfaceBrush", 4.5);
        AssertContrast(theme, "MutedBrush", "SurfaceBrush", 4.5);
        AssertContrast(theme, "MutedBrush", "HoverBrush", 4.5);
        AssertContrast(theme, "InkBrush", "SelectionBrush", 4.5);
        AssertContrast(theme, "IconInkBrush", "IconSurfaceBrush", 4.5);
        AssertContrast(theme, "AccentInkBrush", "PreviewBadgeBrush", 4.5);
        AssertContrast(theme, "TooltipInkBrush", "TooltipBrush", 4.5);
        AssertContrast(theme, "ConnectedBrush", "SurfaceBrush", 3.0);
        AssertContrast(theme, "FocusBrush", "SurfaceBrush", 3.0);
        AssertContrast(theme, "FocusBrush", "SelectionBrush", 3.0);

        var whiteOnAccent = ContrastRatio(Colors.White, ThemeManager.GetColor(theme, "AccentBrush"));
        Assert.True(whiteOnAccent >= 4.5, $"{theme} primary-button contrast was {whiteOnAccent:F2}:1.");
    }

    [Fact]
    public void WpfResources_UpdateDynamicElementBrushes_OnAnStaThread()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // Do not create a global Application: unrelated tests run concurrently.
                var resources = new ResourceDictionary();
                foreach (var key in ThemeManager.ResourceKeys)
                {
                    resources.Add(key, new SolidColorBrush(Colors.Transparent));
                }
                var surface = new System.Windows.Controls.Border();
                _ = new Window { Resources = resources, Content = surface };
                surface.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "SurfaceBrush");
                var initial = Assert.IsType<SolidColorBrush>(surface.Background);

                ThemeManager.Apply(resources, AppTheme.Dark);
                var dark = Assert.IsType<SolidColorBrush>(surface.Background);
                Assert.NotSame(initial, dark);
                Assert.Equal(ThemeManager.GetColor(AppTheme.Dark, "SurfaceBrush"), dark.Color);

                ThemeManager.Apply(resources, AppTheme.Light);
                var light = Assert.IsType<SolidColorBrush>(surface.Background);
                Assert.NotSame(dark, light);
                Assert.Equal(ThemeManager.GetColor(AppTheme.Light, "SurfaceBrush"), light.Color);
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

        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "The application-resource check timed out.");
        if (failure is not null)
        {
            throw new InvalidOperationException("The application-resource check failed.", failure);
        }
    }

    private static void AssertContrast(AppTheme theme, string foreground, string background, double minimum)
    {
        var ratio = ContrastRatio(ThemeManager.GetColor(theme, foreground), ThemeManager.GetColor(theme, background));
        Assert.True(ratio >= minimum, $"{theme} {foreground} on {background} was {ratio:F2}:1; expected at least {minimum:F2}:1.");
    }

    private static double ContrastRatio(Color first, Color second)
    {
        var lighter = Math.Max(Luminance(first), Luminance(second));
        var darker = Math.Min(Luminance(first), Luminance(second));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Channel(byte value)
        {
            var normalized = value / 255d;
            return normalized <= 0.04045
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static ServerProfileItemViewModel Item(string name, string host, string username, string? group) =>
        new(ServerProfile.Create(ConnectionProtocol.Ssh) with
        {
            DisplayName = name,
            HostName = host,
            Username = username,
            Group = group,
        });

    private static MainViewModel CreateViewModel(
        RelayDeckDataPaths paths,
        ISettingsStore? settingsStore = null,
        Action<AppTheme>? applyTheme = null) =>
        new(
            new ServerProfileStore(paths),
            new WorkspaceStore(paths),
            new NullCredentialStore(),
            new UnusedSessionFactory(),
            settingsStore,
            applyTheme);

    private sealed class RejectingSettingsStore : ISettingsStore
    {
        public const string DiagnosticCanary = "rd-014-diagnostic-canary-not-a-secret";
        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(AppSettings.Default with { SidebarCollapsed = true });
        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            Task.FromException(new IOException(DiagnosticCanary));
    }

    private sealed class NullCredentialStore : ICredentialStore
    {
        public string? Read(CredentialReference reference) => null;
        public void Save(CredentialReference reference, string secret) { }
        public void Delete(CredentialReference reference) { }
    }

    private sealed class UnusedSessionFactory : ISessionFactory
    {
        public IRemoteSession Create(ServerProfile profile, Guid sessionId) =>
            throw new InvalidOperationException("This navigation test must not create a remote session.");
    }
}
