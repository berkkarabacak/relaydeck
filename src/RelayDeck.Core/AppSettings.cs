namespace RelayDeck.Core;

public enum AppTheme
{
    Light = 0,
    Dark = 1,
}

public sealed record AppSettings
{
    public static AppSettings Default { get; } = new();

    public AppTheme Theme { get; init; } = AppTheme.Light;
    public bool SidebarCollapsed { get; init; }
    public bool RestoreWorkspace { get; init; } = true;
    public bool ReconnectOnRestore { get; init; }

    public IReadOnlyList<string> Validate()
    {
        return Enum.IsDefined(Theme) ? Array.Empty<string>() : ["A valid application theme is required."];
    }
}
