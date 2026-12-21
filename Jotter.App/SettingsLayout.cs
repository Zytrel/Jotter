using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>The building blocks of the settings pages: group headings and "label | control" rows.</summary>
static class SettingsLayout
{
    public const double LabelWidth = 190, Indent = 24;

    public static System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)Application.Current.FindResource(key);

    /// <summary>A group heading: small gold capitals.</summary>
    public static void Group(this Panel page, string title)
    {
        page.Children.Add(new TextBlock
        {
            Text = title.ToUpper(System.Globalization.CultureInfo.CurrentUICulture), FontWeight = FontWeights.SemiBold, FontSize = 11, Foreground = Res("Accent"),
            Margin = new Thickness(0, page.Children.Count == 0 ? 6 : 22, 0, 4)
        });
    }

    /// <summary>One line of a settings page with a hairline below it.</summary>
    static Border Line(FrameworkElement content, double indent = 0) => new()
    {
        BorderBrush = Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(indent, 7, 0, 7), MinHeight = 44, Child = content
    };

    /// <summary>One setting: the label (with an optional "?" tooltip) on the left, the control on the right.</summary>
    public static void Row(this Panel page, string label, FrameworkElement control, string? tip = null, FrameworkElement? icon = null)
    {
        var row = new Grid { VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, MaxWidth = LabelWidth - 30, VerticalAlignment = VerticalAlignment.Center };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Children = { text } };
        if (tip != null) icon ??= UiHelp.Icon(tip);
        if (icon != null) head.Children.Add(icon);
        Grid.SetColumn(control, 1);
        row.Children.Add(head); row.Children.Add(control);
        page.Children.Add(Line(row));
    }

    /// <summary>A switch on its own line: the text (with an optional "?" tooltip) on the left, the switch on the right.</summary>
    public static void Check(this Panel page, CheckBox box, string text, string? tip = null, double indent = 0)
    {
        box.Content = null;
        System.Windows.Automation.AutomationProperties.SetName(box, text);
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(12, 0, 0, 0);
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand };
        // The text belongs to the switch: it dims with it, and a click on it flips the switch (as a click on the switch would).
        box.IsEnabledChanged += (_, _) => label.Opacity = box.IsEnabled ? 1 : 0.4;
        label.MouseLeftButtonUp += (_, _) =>
        {
            if (!box.IsEnabled) return;
            box.IsChecked = box.IsChecked != true;
            box.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, box));
        };
        // The (?) sits directly behind the text, not at the far right next to the switch.
        label.MaxWidth = 380;
        var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { label } };
        if (tip != null) head.Children.Add(UiHelp.Icon(tip));
        var row = new DockPanel();
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box); row.Children.Add(head);
        page.Children.Add(Line(row, indent));
    }

    /// <summary>A drop-down on its own line, laid out like a switch: the text and its "?" on the left, the box on the right.</summary>
    public static void Choice(this Panel page, ComboBox box, string text, Border icon, double indent = 0)
    {
        System.Windows.Automation.AutomationProperties.SetName(box, text);
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(12, 0, 0, 0);
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        box.IsEnabledChanged += (_, _) => label.Opacity = box.IsEnabled ? 1 : 0.4;
        var row = new DockPanel();
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box); row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { label, icon } });
        page.Children.Add(Line(row, indent));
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
