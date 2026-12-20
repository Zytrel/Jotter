using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>
/// Jotter's replacement for the Windows MessageBox: same buttons and results, but in the app's theme (dark in the dark theme).
/// </summary>
public sealed class JotterMessage : Window
{
    MessageBoxResult result;

    JotterMessage(string message, string title, MessageBoxButton buttons, MessageBoxResult cancelResult, bool discard = false)
    {
        Title = title;
        Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);
        result = cancelResult;   // closing with X or Esc

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        void Add(string key, MessageBoxResult r, bool isDefault, bool isCancel)
        {
            var b = new Button { Content = Strings.Get(key), MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), IsDefault = isDefault, IsCancel = isCancel };
            b.Click += (_, _) => { result = r; DialogResult = true; };
            row.Children.Add(b);
        }
        if (discard)
        {
            Add("DiscardChanges", MessageBoxResult.Yes, false, false);
            Add("KeepEditing", MessageBoxResult.Cancel, true, true);
        }
        else switch (buttons)
        {
            case MessageBoxButton.OK: Add("Ok", MessageBoxResult.OK, true, true); break;
            case MessageBoxButton.OKCancel: Add("Ok", MessageBoxResult.OK, true, false); Add("Cancel", MessageBoxResult.Cancel, false, true); break;
            case MessageBoxButton.YesNo: Add("Yes", MessageBoxResult.Yes, true, false); Add("No", MessageBoxResult.No, false, true); break;
            default: Add("Yes", MessageBoxResult.Yes, true, false); Add("No", MessageBoxResult.No, false, false); Add("Cancel", MessageBoxResult.Cancel, false, true); break;
        }
        panel.Children.Add(row);
        Content = panel;
    }

    public static bool ConfirmDiscard(Window owner, string error)
    {
        var dlg = new JotterMessage(error + "\n\n" + Strings.Get("DiscardTranscript"), "Jotter",
            MessageBoxButton.OKCancel, MessageBoxResult.Cancel, discard: true)
            { Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        dlg.ShowDialog();
        return dlg.result == MessageBoxResult.Yes;
    }

    /// <summary>Like <see cref="MessageBox.Show(Window, string, string, MessageBoxButton, MessageBoxImage)"/>; the image is not shown.</summary>
    public static MessageBoxResult Show(Window? owner, string message, string title = "Jotter", MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None)
    {
        var cancel = buttons switch { MessageBoxButton.OK => MessageBoxResult.OK, MessageBoxButton.YesNo => MessageBoxResult.No, _ => MessageBoxResult.Cancel };
        var dlg = new JotterMessage(message, title, buttons, cancel);
        if (owner is { IsLoaded: true }) { dlg.Owner = owner; dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
        else dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.ShowDialog();
        return dlg.result;
    }

    public static MessageBoxResult Show(string message, string title = "Jotter", MessageBoxButton buttons = MessageBoxButton.OK, MessageBoxImage image = MessageBoxImage.None) =>
        Show(null, message, title, buttons, image);
}
