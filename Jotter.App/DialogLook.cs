using System.Windows;

namespace Jotter.App;

/// <summary>
/// What a window built in code needs to look like those from XAML: the font, the styles of the controls, the colors of the
/// theme, and no white flash when it opens.
/// </summary>
static class DialogLook
{
    /// <summary>Call in the window's constructor.</summary>
    public static void Apply(Window window, double? fontSize = null)
    {
        window.FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        if (fontSize is { } size) window.FontSize = size;
        window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        window.SetResourceReference(Window.BackgroundProperty, "Panel");
        window.SetResourceReference(Window.ForegroundProperty, "Text");
        NoWhiteFlash.Apply(window);
    }
}
