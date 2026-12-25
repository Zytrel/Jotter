using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>
/// A yes/no question in Jotter's theme (light/dark) with a "Don't ask again" box, used instead of the Windows MessageBox
/// where the answer can be remembered. DialogResult true = the first (default) button.
/// With a third answer (<c>other</c>), <see cref="Other"/> tells that one apart; DialogResult is true for it as well.
/// </summary>
public sealed class ConfirmWindow : Window
{
    /// <summary>True only when a button was clicked with "Don't ask again" ticked (closing with X or Esc remembers nothing).</summary>
    public bool DontAskAgain { get; private set; }
    /// <summary>The third answer was chosen.</summary>
    public bool Other { get; private set; }
    readonly CheckBox dontAsk = new() { Content = Strings.Get("DontAskAgain"), Margin = new Thickness(0, 14, 0, 0) };

    public ConfirmWindow(string title, string message, string yes, string no, bool remember = true, string? other = null)
    {
        Title = title;
        Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        dontAsk.SetResourceReference(ForegroundProperty, "Text");
        if (remember) panel.Children.Add(dontAsk);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button Make(string text, bool result)
        {
            var b = new Button { Content = text, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), IsDefault = result, IsCancel = !result };
            b.Click += (_, _) => { DontAskAgain = dontAsk.IsChecked == true; DialogResult = result; };
            return b;
        }
        buttons.Children.Add(Make(yes, true));
        if (other != null)
        {
            var b = Make(other, true);
            b.IsDefault = false;
            b.Click += (_, _) => Other = true;
            buttons.Children.Add(b);
        }
        buttons.Children.Add(Make(no, false));
        panel.Children.Add(buttons);
        Content = panel;
    }
}
