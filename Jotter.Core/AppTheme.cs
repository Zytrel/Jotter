namespace Jotter.Core;

/// <summary>The setting "Theme": follow the system, always light or dark, one of the ready themes in colors, or colors of the user's own (<see cref="AppColors"/>). The same names as in the Android app.</summary>
public static class AppTheme
{
    public const string System = "system", Light = "light", Dark = "dark", Custom = "custom";
    public const string Ink = "ink", Aurora = "aurora", Sunset = "sunset", Sage = "sage";
    /// <summary>In the order in which they are offered.</summary>
    public static readonly string[] All = [System, Light, Dark, Ink, Aurora, Sunset, Sage, Custom];

    static readonly Dictionary<string, AppColors> Ready = new()
    {
        // Midnight blue, with the feather in gold.
        [Ink] = AppColors.Stored("#7CA8FF", "#E9BE6A", "#111A2E"),
        // Northern lights: green and violet over a dark sea.
        [Aurora] = AppColors.Stored("#4FDBA6", "#B7A2FF", "#0E1E20"),
        // Embers: copper and pale gold on red-brown; the copper keeps away from the red of deleting.
        [Sunset] = AppColors.Stored("#F28C4E", "#F5C97A", "#2B1614"),
        // The light one: deep green and brown on sage, so that it does not pass for the light theme.
        [Sage] = AppColors.Stored("#23665A", "#8A5614", "#D3DFCF"),
    };

    /// <summary>The theme for what the settings hold; a name from a later version is the default, dark.</summary>
    public static string Stored(string? saved) => saved != null && All.Contains(saved) ? saved : Dark;

    /// <summary>The colors a theme is made of: <paramref name="own"/> for <see cref="Custom"/>, and null for the graphite and gold of system, light and dark.</summary>
    public static AppColors? Colors(string theme, AppColors own) => theme == Custom ? own : Ready.GetValueOrDefault(theme);

    /// <summary>
    /// The colors "Custom" has while nobody has set any for it: those of a ready theme that is on, otherwise gold on the page of the
    /// light or the dark theme, whichever shows. Once colors were set, they are it (<paramref name="own"/>), whatever theme is on.
    /// </summary>
    public static AppColors CustomStart(string theme, AppColors own, bool systemDark) =>
        theme == Custom || own.Background != null ? own
        : Ready.GetValueOrDefault(theme) ?? own with { Background = IsDark(theme, systemDark, own) ? AppColors.Graphite : AppColors.LightPage };

    /// <summary>
    /// Whether the colors of "Custom" were really picked. "Custom" starts with those of the theme that was on, so they can also be just
    /// the ones of a ready theme, or gold on the page of the dark or the light one.
    /// </summary>
    public static bool Picked(AppColors own) =>
        own.Background != null && !Ready.ContainsValue(own) && own != new AppColors(Background: AppColors.Graphite) && own != new AppColors(Background: AppColors.LightPage);

    /// <summary>Whether a theme is a dark one while Windows itself is dark or not; one in colors is what its background is.</summary>
    public static bool IsDark(string theme, bool systemDark, AppColors own) => theme switch
    {
        Light => false,
        System => systemDark,
        _ => Colors(theme, own) is not { } colors || PageColors.IsDark(colors.Page),
    };

    /// <summary>
    /// Where the button with the sun and the moon leads from <paramref name="theme"/>: to the light or the dark theme, or back to the
    /// theme in colors (<paramref name="left"/>) that was left by it before. Also what to remember for the next click.
    /// </summary>
    public static (string Theme, string Left) Switched(string theme, string left, bool systemDark, AppColors own)
    {
        var dark = IsDark(theme, systemDark, own);
        var back = Colors(left, own) != null && IsDark(left, systemDark, own) != dark;
        return (back ? left : dark ? Light : Dark, Colors(theme, own) != null ? theme : "");
    }
}
