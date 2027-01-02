using System.Globalization;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// Switches the resource dictionaries at runtime. Modes: see <see cref="AppTheme"/>. The look ("classic", "modern") goes with each
/// of them: it brings its shapes and, for "modern", a few other colours. The dictionaries are those of the Windows app, built into
/// this program as they are and read by <see cref="Read"/>: a color changed there is changed here, too.
/// </summary>
public static class Theme
{
    static readonly List<ResourceDictionary> current = [];
    static string mode = AppTheme.Dark;
    /// <summary>Those of the theme "Custom".</summary>
    static AppColors own = new();

    /// <summary>True while the look "Modern" is shown.</summary>
    public static bool IsModern { get; private set; }

    /// <summary>True while a dark theme is shown.</summary>
    public static bool IsDark { get; private set; } = true;

    /// <summary>Raised after a theme was applied, and when the system changed its colors (for the tray icon).</summary>
    public static event Action? Changed;

    /// <summary>
    /// True when the panel the tray icon sits on is light. No desktop tells its color: GNOME's is always dark, the others follow
    /// the colors of the system.
    /// </summary>
    public static bool PanelIsLight =>
        !(Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Contains("GNOME", StringComparison.OrdinalIgnoreCase) && !SystemIsDark;

    /// <param name="look">"classic" or "modern"; null leaves it as it is.</param>
    /// <param name="colors">The colors of "Custom"; null leaves them as they are.</param>
    public static void Apply(string newMode, string? look = null, AppColors? colors = null)
    {
        mode = AppTheme.Stored(newMode);
        if (colors != null) own = colors;
        if (look != null) IsModern = look == "modern";
        var app = Application.Current!;
        var merged = app.Resources.MergedDictionaries;
        var before = current.ToList();
        current.Clear();
        foreach (var dict in Dictionaries(mode, own))
        {
            merged.Add(dict);
            current.Add(dict);
        }
        foreach (var dict in before) merged.Remove(dict);   // last, so that no key is missing in between
        // Marked text: WPF lays the color over it at 40 %.
        app.Resources["Selection"] = new SolidColorBrush(app.FindResource("Primary") is ISolidColorBrush b ? b.Color : Colors.Goldenrod, 0.4).ToImmutable();
        IsDark = AppTheme.IsDark(mode, SystemIsDark, own);
        app.RequestedThemeVariant = IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
        Changed?.Invoke();
    }

    /// <summary>
    /// What a theme is made of in the look that is on; the later ones win: the colours of the look over those of the theme, and those
    /// of a theme in colors over both. Also for a picture of a theme that is not on.
    /// </summary>
    public static IEnumerable<ResourceDictionary> Dictionaries(string theme, AppColors own)
    {
        var name = AppTheme.IsDark(theme, SystemIsDark, own) ? "Dark" : "Light";
        foreach (var file in IsModern ? new[] { "Modern", name, "Modern" + name } : ["Classic", name]) yield return Read(file);
        if (AppTheme.Colors(theme, own) is { } colors) yield return InColors(ThemeRoles.Of(colors, IsModern));
    }

    /// <summary>One of the dictionaries of the Windows app. It holds only colors and numbers, so a few lines understand all of it.</summary>
    internal static ResourceDictionary Read(string name)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream($"Themes/{name}.xaml") ?? throw new InvalidOperationException("No theme " + name);
        var dict = new ResourceDictionary();
        foreach (var e in XDocument.Load(stream).Root!.Elements())
            dict[(string)e.Attribute(x + "Key")!] = e.Name.LocalName switch
            {
                "SolidColorBrush" => new SolidColorBrush(Color.Parse((string)e.Attribute("Color")!)).ToImmutable(),
                "LinearGradientBrush" => Gradient(e),
                "DropShadowEffect" => Shadow(e),
                "Double" => Number(e.Value),
                "Visibility" => e.Value.Trim() == "Visible",
                "CornerRadius" => CornerRadius.Parse(e.Value),
                "Thickness" => Thickness.Parse(e.Value),
                var other => throw new InvalidOperationException($"Themes/{name}.xaml holds a {other}, which Theme.Read does not know"),
            };
        return dict;
    }

    static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    static object Gradient(XElement e)
    {
        RelativePoint At(string name) => new(Point.Parse((string)e.Attribute(name)!), RelativeUnit.Relative);
        var brush = new LinearGradientBrush { StartPoint = At("StartPoint"), EndPoint = At("EndPoint") };
        foreach (var stop in e.Elements()) brush.GradientStops.Add(new GradientStop(Color.Parse((string)stop.Attribute("Color")!), Number((string)stop.Attribute("Offset")!)));
        return brush.ToImmutable();
    }

    static object Shadow(XElement e) => Shadow(Number((string)e.Attribute("BlurRadius")!), Number((string)e.Attribute("ShadowDepth")!), Number((string)e.Attribute("Opacity")!));

    /// <summary>A shadow straight below, given as WPF does. Avalonia means something else by the radius: its blur is about twice as wide.</summary>
    internal static DropShadowEffect Shadow(double radius, double depth, double opacity) =>
        new() { BlurRadius = Math.Max(0, (radius / 3 - 0.5) / 0.57735), OffsetX = 0, OffsetY = depth, Opacity = opacity, Color = Colors.Black };

    static ResourceDictionary InColors(ThemeRoles roles)
    {
        var dict = new ResourceDictionary();
        foreach (var (key, color) in roles.Solid) dict[key] = new SolidColorBrush(Argb(color)).ToImmutable();
        foreach (var (key, (top, bottom)) in roles.Gradients) dict[key] = Down((Argb(top), 0), (Argb(bottom), 1));
        // The rim of the round button is a warm light on gold; on any other color it is a plain one.
        if (roles.Solid.ContainsKey("PrimaryFill")) dict["FillRim"] = Down((Argb(0xAAFFFFFF), 0), (Argb(0x00FFFFFF), 0.5), (Argb(0x33000000), 1));
        return dict;
    }

    static IBrush Down(params (Color Color, double At)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative) };
        foreach (var (color, at) in stops) brush.GradientStops.Add(new GradientStop(color, at));
        return brush.ToImmutable();
    }

    /// <summary>A color of <see cref="AppColors"/> (0xAARRGGBB).</summary>
    public static Color Argb(long argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    /// <summary>Changes the look and leaves the theme as it is.</summary>
    public static void UseLook(string look)
    {
        if (current.Count == 0 || IsModern != (look == "modern")) Apply(mode, look);
    }

    /// <summary>Whether the desktop is set to dark (its settings portal says so; without one it counts as light).</summary>
    public static bool SystemIsDark
    {
        get
        {
            try { return Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant != PlatformThemeVariant.Light; }
            catch { return true; }
        }
    }

    /// <summary>Re-applies the theme when the desktop changes its setting while "system" is selected.</summary>
    public static void WatchSystem()
    {
        if (Application.Current?.PlatformSettings is not { } system) return;
        system.ColorValuesChanged += (_, _) => { if (mode == AppTheme.System) Apply(mode); else Changed?.Invoke(); };
    }
}
