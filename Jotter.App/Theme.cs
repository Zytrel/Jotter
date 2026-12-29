using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Jotter.App;

/// <summary>
/// Switches the resource dictionaries at runtime. Modes: "dark" (default), "light", "system". The look ("classic", "modern") goes
/// with either: it brings its shapes and, for "modern", a few other colours.
/// </summary>
public static class Theme
{
    static readonly List<ResourceDictionary> current = [];
    static string mode = "dark";

    /// <summary>True while the look "Modern" is shown.</summary>
    public static bool IsModern { get; private set; }

    /// <summary>True while the dark theme is shown.</summary>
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
    public static void Apply(string newMode, string? look = null)
    {
        mode = newMode;
        if (look != null) IsModern = look == "modern";
        var name = Resolve(mode);
        var merged = Application.Current.Resources.MergedDictionaries;
        var before = current.ToList();
        current.Clear();
        // The later ones win: the colours of the look over those of the theme.
        foreach (var file in IsModern ? new[] { "Modern", name, "Modern" + name } : ["Classic", name])
        {
            var dict = new ResourceDictionary { Source = new Uri($"Themes/{file}.xaml", UriKind.Relative) };
            merged.Add(dict);
            current.Add(dict);
        }
        foreach (var dict in before) merged.Remove(dict);   // last, so that no key is missing in between
        IsDark = name == "Dark";
        windowIcon = BitmapFrame.Create(IconUri);
        foreach (Window w in Application.Current.Windows) w.Icon = windowIcon;
        Changed?.Invoke();
    }

    /// <summary>Changes the look and leaves the theme as it is.</summary>
    public static void UseLook(string look)
    {
        if (current.Count == 0 || IsModern != (look == "modern")) Apply(mode, look);
    }

    static string Resolve(string m) => m switch { "light" => "Light", "system" => SystemUsesLight() ? "Light" : "Dark", _ => "Dark" };

    static bool SystemUsesLight()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is int v && v == 1; }
        catch { return false; }
    }

    /// <summary>Re-applies the theme when Windows changes its setting while "system" is selected.</summary>
    public static void WatchSystem()
    {
        SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (mode == "system") Application.Current.Dispatcher.Invoke(() => Apply(mode));
        };
    }
}
