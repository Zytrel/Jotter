using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>
/// Asked when the window is closed while recordings are processed: move to the tray and finish them, or keep the window open.
/// "Don't ask again" remembers the clicked answer (changeable in the settings). DialogResult true = move to the tray.
/// </summary>
public sealed class CloseBusyWindow : Window
{
    /// <summary>True only when a button was clicked with "Don't ask again" ticked (closing with X or Esc remembers nothing).</summary>
    public bool DontAskAgain { get; private set; }
    readonly CheckBox dontAsk = new() { Content = Strings.Get("DontAskAgain"), Margin = new Thickness(0, 14, 0, 0) };

    public CloseBusyWindow()
    {
        Title = "Jotter";
        Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        panel.Children.Add(new TextBlock { Text = Strings.Get("CloseWhileBusy"), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        dontAsk.SetResourceReference(ForegroundProperty, "Text");
        panel.Children.Add(dontAsk);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button Make(string text, bool toTray)
        {
            var b = new Button { Content = text, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), IsDefault = toTray, IsCancel = !toTray };
            b.Click += (_, _) => { DontAskAgain = dontAsk.IsChecked == true; DialogResult = toTray; };
            return b;
        }
        buttons.Children.Add(Make(Strings.Get("CloseBusyTray"), toTray: true));
        buttons.Children.Add(Make(Strings.Get("CloseBusyStay"), toTray: false));
        panel.Children.Add(buttons);
        Content = panel;
    }
}
