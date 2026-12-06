using System.Windows;
using Microsoft.Win32;

namespace Jotter.App;

/// <summary>Switches between the light and dark resource dictionaries at runtime. Modes: "dark" (default), "light", "system".</summary>
public static class Theme
{
    static ResourceDictionary? current;
    static string mode = "dark";

    public static void Apply(string newMode)
    {
        mode = newMode;
        var name = Resolve(mode);
        var dict = new ResourceDictionary { Source = new Uri($"Themes/{name}.xaml", UriKind.Relative) };
        var merged = Application.Current.Resources.MergedDictionaries;
        if (current != null) merged.Remove(current);
        merged.Add(dict);
        current = dict;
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
