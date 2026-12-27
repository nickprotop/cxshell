using SharpConsoleUI;
using SharpConsoleUI.Themes;
using cxshell.Shared;

namespace cxshell.Settings;

/// <summary>
/// The accent color chosen in Settings, laid over whatever theme is active. Choosing another theme
/// keeps the accent; choosing "Theme default" gives the theme's own colors back.
/// </summary>
public static class Accent
{
    public const string SettingKey = "colors.accent";

    /// <summary>Keeps the colors of the theme.</summary>
    public const string ThemeDefault = "theme";

    /// <summary>Line is for borders and titles on a dark background, Fill goes behind white text.</summary>
    private sealed record Shades(Color Line, Color Fill);

    private static readonly Dictionary<string, Shades> Colors = new()
    {
        ["blue"] = new(new Color(90, 170, 255), new Color(0, 95, 175)),
        ["green"] = new(new Color(100, 210, 140), new Color(0, 110, 60)),
        ["orange"] = new(new Color(255, 165, 80), new Color(165, 80, 0)),
        ["pink"] = new(new Color(255, 120, 170), new Color(170, 0, 90)),
        ["purple"] = new(new Color(175, 150, 255), new Color(95, 60, 175)),
    };

    private static ITheme? _base;
    private static ITheme? _applied;

    /// <summary>Apply the saved accent and keep it when the user switches theme.</summary>
    public static void Attach(ConsoleWindowSystem ws)
    {
        _base = ws.ThemeStateService.CurrentTheme;
        ws.ThemeStateService.ThemeChanged += (_, e) =>
        {
            if (ReferenceEquals(e.NewTheme, _applied) || ReferenceEquals(e.NewTheme, _base)) return;
            _base = e.NewTheme;
            // Queued, so everyone listening sees this change finish before the next one starts.
            ws.EnqueueOnUIThread(() => Apply(ws));
        };
        Apply(ws);
    }

    /// <summary>Apply the accent that is saved now.</summary>
    public static void Apply(ConsoleWindowSystem ws)
    {
        _base ??= ws.ThemeStateService.CurrentTheme;
        var theme = Over(_base, SettingsStore.GetString(ws, SettingKey, ThemeDefault));
        _applied = theme;
        ws.ThemeStateService.SetTheme(theme);
    }

    /// <summary>The theme with the accent over it, or the theme itself when the key names no color.</summary>
    public static ITheme Over(ITheme theme, string key)
    {
        if (!Colors.TryGetValue(key, out var c)) return theme;
        return Theme.From(theme).With(t =>
        {
            t.ActiveBorderForegroundColor = c.Line;
            t.ActiveTitleForegroundColor = c.Line;
            t.ButtonFocusedBackgroundColor = c.Fill;
            t.ButtonFocusedForegroundColor = Color.White;
            t.ListSelectedBackgroundColor = c.Fill;
            t.ListSelectedForegroundColor = Color.White;
            t.DropdownHighlightBackgroundColor = c.Fill;
            t.DropdownHighlightForegroundColor = Color.White;
            t.MenuDropdownHighlightBackgroundColor = c.Fill;
            t.MenuDropdownHighlightForegroundColor = Color.White;
        }).Build();
    }
}
