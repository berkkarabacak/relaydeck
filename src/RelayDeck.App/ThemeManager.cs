using System.Windows;
using System.Windows.Media;
using RelayDeck.Core;

namespace RelayDeck.App;

internal static class ThemeManager
{
    private static readonly IReadOnlyDictionary<AppTheme, IReadOnlyDictionary<string, Color>> Palettes =
        new Dictionary<AppTheme, IReadOnlyDictionary<string, Color>>
        {
            [AppTheme.Light] = Palette(
                window: "F4F6FA",
                surface: "FFFFFF",
                ink: "182230",
                muted: "526078",
                border: "CBD2DC",
                accent: "4338CA",
                accentHover: "3730A3",
                accentInk: "3730A3",
                selection: "E0E7FF",
                hover: "E9EDF3",
                iconSurface: "EAECF0",
                iconInk: "475467",
                previewBadge: "EEF2FF",
                focus: "175CD3",
                connected: "079455",
                idle: "7A879B",
                tooltip: "182230",
                tooltipInk: "FFFFFF"),
            [AppTheme.Dark] = Palette(
                window: "101622",
                surface: "171F2C",
                ink: "F2F5F9",
                muted: "B0BACA",
                border: "3D4A5E",
                accent: "6155D9",
                accentHover: "5146C4",
                accentInk: "C7D2FE",
                selection: "303B5C",
                hover: "253043",
                iconSurface: "2B3749",
                iconInk: "D0D7E4",
                previewBadge: "292E4A",
                focus: "9DB8FF",
                connected: "47CD89",
                idle: "7A879B",
                tooltip: "F2F5F9",
                tooltipInk: "101828"),
        };

    internal static IEnumerable<string> ResourceKeys => Palettes[AppTheme.Light].Keys;

    internal static void Apply(ResourceDictionary resources, AppTheme theme)
    {
        ArgumentNullException.ThrowIfNull(resources);
        if (!Palettes.TryGetValue(theme, out var palette))
        {
            throw new ArgumentOutOfRangeException(nameof(theme));
        }

        // All consumers use DynamicResource, so replacing a palette brush updates the UI.
        foreach (var (key, color) in palette)
        {
            if (resources[key] is not SolidColorBrush)
            {
                throw new InvalidOperationException($"The theme resource '{key}' is missing or invalid.");
            }

            resources[key] = new SolidColorBrush(color);
        }
    }

    internal static Color GetColor(AppTheme theme, string key) => Palettes[theme][key];

    private static IReadOnlyDictionary<string, Color> Palette(
        string window,
        string surface,
        string ink,
        string muted,
        string border,
        string accent,
        string accentHover,
        string accentInk,
        string selection,
        string hover,
        string iconSurface,
        string iconInk,
        string previewBadge,
        string focus,
        string connected,
        string idle,
        string tooltip,
        string tooltipInk) =>
        new Dictionary<string, Color>(StringComparer.Ordinal)
        {
            ["WindowBrush"] = Parse(window),
            ["SurfaceBrush"] = Parse(surface),
            ["InkBrush"] = Parse(ink),
            ["MutedBrush"] = Parse(muted),
            ["BorderBrush"] = Parse(border),
            ["AccentBrush"] = Parse(accent),
            ["AccentHoverBrush"] = Parse(accentHover),
            ["AccentInkBrush"] = Parse(accentInk),
            ["SelectionBrush"] = Parse(selection),
            ["HoverBrush"] = Parse(hover),
            ["IconSurfaceBrush"] = Parse(iconSurface),
            ["IconInkBrush"] = Parse(iconInk),
            ["PreviewBadgeBrush"] = Parse(previewBadge),
            ["FocusBrush"] = Parse(focus),
            ["ConnectedBrush"] = Parse(connected),
            ["IdleBrush"] = Parse(idle),
            ["TooltipBrush"] = Parse(tooltip),
            ["TooltipInkBrush"] = Parse(tooltipInk),
        };

    private static Color Parse(string rgb) =>
        Color.FromRgb(
            Convert.ToByte(rgb[..2], 16),
            Convert.ToByte(rgb.Substring(2, 2), 16),
            Convert.ToByte(rgb.Substring(4, 2), 16));
}
