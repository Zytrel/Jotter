using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>Small circled "?" with a hover tooltip, used next to settings that need a short explanation.</summary>
public static class UiHelp
{
    static System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)Application.Current.FindResource(key);

    public static ToolTip Tip(string text) => new() { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 380 } };

    public static Border Icon(string tip) => Icon(Tip(tip));

    /// <summary>"?" whose tooltip is a list of names, each with a short explanation.</summary>
    public static Border Icon(IEnumerable<(string Name, string Text)> entries)
    {
        var list = new StackPanel { MaxWidth = 380 };
        foreach (var (name, text) in entries)
        {
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            line.Inlines.Add(new System.Windows.Documents.Run(name) { FontWeight = FontWeights.SemiBold });
            if (text.Length > 0) line.Inlines.Add((name.Length > 0 ? ": " : "") + text);
            list.Children.Add(line);
        }
        return Icon(new ToolTip { Content = list });
    }

    static Border Icon(ToolTip tip)
    {
        var tb = new TextBlock { Text = "?", FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var icon = new Border
        {
            Width = 16, Height = 16, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Res("Muted"),
            Background = System.Windows.Media.Brushes.Transparent, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Help, Child = tb, ToolTip = tip
        };
        ToolTipService.SetInitialShowDelay(icon, 100);
        ToolTipService.SetShowDuration(icon, 40000);
        icon.MouseEnter += (_, _) => { icon.BorderBrush = Res("PrimaryText"); tb.Foreground = Res("PrimaryText"); };
        icon.MouseLeave += (_, _) => { icon.BorderBrush = Res("Muted"); tb.Foreground = Res("Muted"); };
        return icon;
    }

    /// <summary>Label text followed by its "?" icon.</summary>
    public static StackPanel Label(string text, string tip) => new()
    {
        Orientation = Orientation.Horizontal,
        Children = { new TextBlock { Text = text, Foreground = Res("Muted") }, Icon(tip) }
    };
}
