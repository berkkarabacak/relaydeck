using RelayDeck.Core;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class WorkspaceAndSettingsStoreTests
{
    [Fact]
    public async Task MissingWorkspaceAndSettings_ReturnSafeDefaults()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);

        var workspace = await new WorkspaceStore(paths).LoadAsync();
        var settings = await new SettingsStore(paths).LoadAsync();

        Assert.Equal(WorkspaceState.Empty, workspace);
        Assert.Equal(AppSettings.Default, settings);
        Assert.False(settings.ReconnectOnRestore);
        Assert.False(File.Exists(paths.WorkspaceFile));
        Assert.False(File.Exists(paths.SettingsFile));
    }

    [Fact]
    public async Task Workspace_RoundTrip_PreservesOrderLayoutAndTiles()
    {
        using var directory = new TemporaryDirectory();
        var store = new WorkspaceStore(new RelayDeckDataPaths(directory.Root));
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var workspace = WorkspaceState.Empty.ChangeLayout(WorkspaceLayout.OneByTwo)
            .AddSession(first)
            .AddSession(second)
            .Activate(second);

        await store.SaveAsync(workspace);
        var restored = await store.LoadAsync();

        Assert.Equal(workspace.SessionOrder, restored.SessionOrder);
        Assert.Equal(workspace.Layout, restored.Layout);
        Assert.Equal(workspace.ActiveSessionId, restored.ActiveSessionId);
        Assert.Equal(workspace.TileAssignments, restored.TileAssignments);
    }

    [Fact]
    public async Task Workspace_InvalidTile_IsRejectedWithoutCreatingFile()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var store = new WorkspaceStore(paths);
        var id = Guid.NewGuid();
        var workspace = WorkspaceState.Empty.AddSession(id) with
        {
            TileAssignments = new Dictionary<Guid, int> { [id] = 1 },
        };

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(workspace));
        Assert.False(File.Exists(paths.WorkspaceFile));
    }

    [Fact]
    public async Task Settings_RoundTrip_AndInvalidThemeValidation()
    {
        using var directory = new TemporaryDirectory();
        var store = new SettingsStore(new RelayDeckDataPaths(directory.Root));
        var settings = AppSettings.Default with
        {
            Theme = AppTheme.Dark,
            SidebarCollapsed = true,
            RestoreWorkspace = false,
        };

        await store.SaveAsync(settings);
        Assert.Equal(settings, await store.LoadAsync());
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(settings with { Theme = (AppTheme)999 }));
    }

    [Fact]
    public async Task Settings_VersionOneWithoutTheme_LoadsLightAndPreservesOtherValues()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        Directory.CreateDirectory(directory.Root);
        await File.WriteAllTextAsync(paths.SettingsFile, """
            {
              "schemaVersion": 1,
              "data": {
                "sidebarCollapsed": true,
                "restoreWorkspace": false,
                "reconnectOnRestore": true
              }
            }
            """);

        var restored = await new SettingsStore(paths).LoadAsync();

        Assert.Equal(AppTheme.Light, restored.Theme);
        Assert.True(restored.SidebarCollapsed);
        Assert.False(restored.RestoreWorkspace);
        Assert.True(restored.ReconnectOnRestore);
    }
}
