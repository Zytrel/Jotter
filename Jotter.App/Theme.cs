using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Jotter.App;

/// <summary>Switches between the light and dark resource dictionaries at runtime. Modes: "dark" (default), "light", "system".</summary>
public static class Theme
{
    static ResourceDictionary? current;
    static string mode = "dark";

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

    /// <summary>The simplified, feather-only tray icon for the taskbar colour (cream on a dark taskbar, graphite on a light one).</summary>
    public static Uri TrayIconUri => new($"pack://application:,,,/Assets/{(TaskbarIsLight ? "TrayLight" : "TrayDark")}.ico");

    static ImageSource? windowIcon;

    static Theme() => EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
        new RoutedEventHandler((sender, _) => { if (sender is Window w && windowIcon != null) w.Icon = windowIcon; }));

    public static void Apply(string newMode)
    {
        mode = newMode;
        var name = Resolve(mode);
        var dict = new ResourceDictionary { Source = new Uri($"Themes/{name}.xaml", UriKind.Relative) };
        var merged = Application.Current.Resources.MergedDictionaries;
        if (current != null) merged.Remove(current);
        merged.Add(dict);
        current = dict;
        IsDark = name == "Dark";
        windowIcon = BitmapFrame.Create(IconUri);
        foreach (Window w in Application.Current.Windows) w.Icon = windowIcon;
        Changed?.Invoke();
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
