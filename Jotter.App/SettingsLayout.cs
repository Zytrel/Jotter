using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>The building blocks of the settings pages: group headings and "label | control" rows.</summary>
static class SettingsLayout
{
    public const double LabelWidth = 190, Indent = 24;

    public static System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)Application.Current.FindResource(key);

    public static void Group(this Panel page, string title)
    {
        page.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, page.Children.Count == 0 ? 10 : 16, 0, 4) });
        page.Children.Add(new Border { Height = 1, Background = Res("Line"), Margin = new Thickness(0, 0, 0, 6) });
    }

    /// <summary>One setting: the label (with an optional "?" tooltip) on the left, the control on the right.</summary>
    public static void Row(this Panel page, string label, FrameworkElement control, string? tip = null, FrameworkElement? icon = null)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, MaxWidth = LabelWidth - 30, VerticalAlignment = VerticalAlignment.Center };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Children = { text } };
        if (tip != null) icon ??= UiHelp.Icon(tip);
        if (icon != null) head.Children.Add(icon);
        Grid.SetColumn(control, 1);
        row.Children.Add(head); row.Children.Add(control);
        page.Children.Add(row);
    }

    /// <summary>A check box on its own line, with an optional "?" tooltip.</summary>
    public static void Check(this Panel page, CheckBox box, string text, string? tip = null, double indent = 0)
    {
        box.Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        box.MaxWidth = 440;
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(indent, 4, 0, 4), Children = { box } };
        if (tip != null) line.Children.Add(UiHelp.Icon(tip));
        page.Children.Add(line);
    }

    public static TextBlock Note(this Panel page, string text, string brush = "Muted", double indent = 0)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Res(brush), Margin = new Thickness(indent, 2, 0, 4) };
        page.Children.Add(note);
        return note;
    }

    /// <summary>A control with a button on its right ("Browse…").</summary>
    public static DockPanel WithButton(FrameworkElement main, Button button)
    {
        DockPanel.SetDock(button, Dock.Right);
        button.Margin = new Thickness(8, 0, 0, 0);
        return new DockPanel { Children = { button, main } };
    }
}
