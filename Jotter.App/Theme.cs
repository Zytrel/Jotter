using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jotter.Core;
using Microsoft.Win32;

namespace Jotter.App;

/// <summary>
/// Switches the resource dictionaries at runtime. Modes: see <see cref="AppTheme"/>. The look ("classic", "modern") goes with each
/// of them: it brings its shapes and, for "modern", a few other colours.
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

    /// <summary>Raised after a theme was applied (for what is not styled by the dictionaries, like the tray icon).</summary>
    public static event Action? Changed;

    /// <summary>The app icon (windows and taskbar).</summary>
    public static Uri IconUri => new("pack://application:,,,/Assets/Jotter.ico");

    /// <summary>True when the Windows taskbar (and with it the tray) is light; it follows the Windows setting, not the app theme.</summary>
    public static bool TaskbarIsLight
    {
        get
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0) is int v && v == 1; }
            catch { return false; }
        }
    }

    static ImageSource? windowIcon;

    static Theme() => EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
        new RoutedEventHandler((sender, _) => { if (sender is Window w && windowIcon != null) w.Icon = windowIcon; }));

    /// <param name="look">"classic" or "modern"; null leaves it as it is.</param>
    /// <param name="colors">The colors of "Custom"; null leaves them as they are.</param>
    public static void Apply(string newMode, string? look = null, AppColors? colors = null)
    {
        mode = AppTheme.Stored(newMode);
        if (colors != null) own = colors;
        if (look != null) IsModern = look == "modern";
        var merged = Application.Current.Resources.MergedDictionaries;
        var before = current.ToList();
        current.Clear();
        foreach (var dict in Dictionaries(mode, own))
        {
            merged.Add(dict);
            current.Add(dict);
        }
        foreach (var dict in before) merged.Remove(dict);   // last, so that no key is missing in between
        IsDark = AppTheme.IsDark(mode, SystemIsDark, own);
        windowIcon = BitmapFrame.Create(IconUri);
        foreach (Window w in Application.Current.Windows) w.Icon = windowIcon;
        Changed?.Invoke();
    }

    /// <summary>
    /// What a theme is made of in the look that is on; the later ones win: the colours of the look over those of the theme, and those
    /// of a theme in colors over both. Also for a picture of a theme that is not on.
    /// </summary>
    public static IEnumerable<ResourceDictionary> Dictionaries(string theme, AppColors own)
    {
        var name = AppTheme.IsDark(theme, SystemIsDark, own) ? "Dark" : "Light";
        foreach (var file in IsModern ? new[] { "Modern", name, "Modern" + name } : ["Classic", name])
            yield return new ResourceDictionary { Source = new Uri($"pack://application:,,,/Jotter.App;component/Themes/{file}.xaml") };
        if (AppTheme.Colors(theme, own) is { } colors) yield return InColors(ThemeRoles.Of(colors, IsModern));
    }

    static ResourceDictionary InColors(ThemeRoles roles)
    {
        var dict = new ResourceDictionary();
        foreach (var (key, color) in roles.Solid) dict[key] = Frozen(new SolidColorBrush(Argb(color)));
        foreach (var (key, (top, bottom)) in roles.Gradients) dict[key] = Frozen(new LinearGradientBrush(Argb(top), Argb(bottom), new Point(0.5, 0), new Point(0.5, 1)));
        // The rim of the round button is a warm light on gold; on any other color it is a plain one.
        if (roles.Solid.ContainsKey("PrimaryFill"))
            dict["FillRim"] = Frozen(new LinearGradientBrush([new(Argb(0xAAFFFFFF), 0), new(Argb(0x00FFFFFF), 0.5), new(Argb(0x33000000), 1)], new Point(0.5, 0), new Point(0.5, 1)));
        return dict;
    }

    static T Frozen<T>(T brush) where T : Freezable { brush.Freeze(); return brush; }

    /// <summary>A color of <see cref="AppColors"/> (0xAARRGGBB).</summary>
    public static Color Argb(long argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    /// <summary>Changes the look and leaves the theme as it is.</summary>
    public static void UseLook(string look)
    {
        if (current.Count == 0 || IsModern != (look == "modern")) Apply(mode, look);
    }

    /// <summary>Whether Windows itself is set to dark apps.</summary>
    public static bool SystemIsDark
    {
        get
        {
            try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is not 1; }
            catch { return true; }
        }
    }

    /// <summary>Re-applies the theme when Windows changes its setting while "system" is selected.</summary>
    public static void WatchSystem()
    {
        SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (mode == AppTheme.System) Application.Current.Dispatcher.Invoke(() => Apply(mode));
        };
    }
}
