using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;

namespace Jotter.App;

/// <summary>
/// The building blocks of the settings pages: group headings and "label | control" rows. In the look "Modern" the rows that follow
/// each other stand together as one card.
/// </summary>
static class SettingsLayout
{
    public const double LabelWidth = 190, Indent = 24;

    public static IBrush Res(string key) => Looks.Brush(key);

    /// <summary>A group heading: small gold capitals.</summary>
    public static void Group(this Panel page, string title)
    {
        page.Children.Add(new TextBlock
        {
            Text = Heading(title), FontWeight = FontWeight.SemiBold, FontSize = Look.IsModern ? 12.5 : 11, Foreground = Res("SecondaryText"),
            Margin = Look.IsModern ? new Thickness(4, page.Children.Count == 0 ? 6 : 18, 0, 8) : new Thickness(0, page.Children.Count == 0 ? 6 : 22, 0, 4)
        });
    }

    /// <summary>A heading as the look writes it: "Classic" in capitals.</summary>
    public static string Heading(string title) => Look.IsModern ? title : title.ToUpper(System.Globalization.CultureInfo.CurrentUICulture);

    /// <summary>One line of a settings page: with a hairline below it, or as a part of a card.</summary>
    static void Line(Panel page, Control content, double indent = 0)
    {
        if (Look.IsModern) { page.Children.Add(CardPart(page, content, indent)); return; }
        page.Children.Add(new Border { BorderBrush = Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(indent, 7, 0, 7), MinHeight = 44, Child = content });
    }

    sealed class Card : Border;

    /// <summary>Goes on with the card above, if there is one: only its first and its last line are round.</summary>
    static Card CardPart(Panel page, Control content, double indent)
    {
        var above = page.Children.Count > 0 ? page.Children[^1] as Card : null;
        if (above != null) above.CornerRadius = NoteListBox.Corners(first: above.CornerRadius.TopLeft > 0, last: false);
        return new Card
        {
            Background = Res("Panel"), CornerRadius = NoteListBox.Corners(first: above == null, last: true), Margin = new Thickness(0, 0, 0, 2),
            Padding = new Thickness(18 + indent, 9, 18, 9), MinHeight = 54, Child = content
        };
    }

    /// <summary>A line that was put together by the page itself. In the look "Classic" it stands there as it is, with its own margin.</summary>
    public static void Own(this Panel page, Control content, double indent = 0)
    {
        if (!Look.IsModern) { page.Children.Add(content); return; }
        content.Margin = new Thickness(0);
        content.VerticalAlignment = VerticalAlignment.Center;
        page.Children.Add(CardPart(page, content, indent));
    }

    /// <summary>A setting that needs the whole width of the page and stands below its own label.</summary>
    public static void Wide(this Panel page, Control content) => Line(page, content);

    /// <summary>One setting: the label (with an optional "?" tooltip) on the left, the control on the right.</summary>
    public static void Row(this Panel page, string label, Control control, string? tip = null, Control? icon = null)
    {
        var row = new Grid { VerticalAlignment = VerticalAlignment.Center };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, MaxWidth = LabelWidth - 30, VerticalAlignment = VerticalAlignment.Center };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Children = { text } };
        if (tip != null) icon ??= UiHelp.Icon(tip);
        if (icon != null) head.Children.Add(icon);
        Grid.SetColumn(control, 1);
        if (Look.IsModern && control is ComboBox { IsEditable: false } box) { box.HorizontalAlignment = HorizontalAlignment.Right; box.MinWidth = 200; }
        row.Children.Add(head); row.Children.Add(control);
        Line(page, row);
    }

    /// <summary>A switch on its own line: the text (with an optional "?" tooltip) on the left, the switch on the right.</summary>
    public static void Check(this Panel page, CheckBox box, string text, string? tip = null, double indent = 0)
    {
        box.Content = null;
        AutomationProperties.SetName(box, text);
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(12, 0, 0, 0);
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Cursor = new Cursor(StandardCursorType.Hand) };
        // The text belongs to the switch: it dims with it, and a click on it flips the switch (as a click on the switch would).
        box.PropertyChanged += (_, e) => { if (e.Property == InputElement.IsEnabledProperty) label.Opacity = box.IsEnabled ? 1 : 0.4; };
        label.PointerReleased += (_, e) =>
        {
            if (!box.IsEnabled || e.InitialPressMouseButton != MouseButton.Left) return;
            box.IsChecked = box.IsChecked != true;
            box.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, box));
        };
        // The (?) sits directly behind the text, not at the far right next to the switch.
        label.MaxWidth = Look.IsModern ? 350 - indent : 380;
        var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { label } };
        if (tip != null) head.Children.Add(UiHelp.Icon(tip));
        var row = new DockPanel();
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box); row.Children.Add(head);
        Line(page, row, indent);
    }

    /// <summary>A drop-down on its own line, laid out like a switch: the text and its "?" on the left, the box on the right.</summary>
    public static void Choice(this Panel page, ComboBox box, string text, Border icon, double indent = 0)
    {
        AutomationProperties.SetName(box, text);
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(12, 0, 0, 0);
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        box.PropertyChanged += (_, e) => { if (e.Property == InputElement.IsEnabledProperty) label.Opacity = box.IsEnabled ? 1 : 0.4; };
        var row = new DockPanel();
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box); row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { label, icon } });
        Line(page, row, indent);
    }

    public static TextBlock Note(this Panel page, string text, string brush = "Muted", double indent = 0)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Res(brush), Margin = Look.IsModern ? new Thickness(indent > 0 ? indent + 18 : 4, 6, 4, 8) : new Thickness(indent, 2, 0, 4) };
        page.Children.Add(note);
        return note;
    }

    /// <summary>A control with a button on its right ("Browse…").</summary>
    public static DockPanel WithButton(Control main, Button button)
    {
        DockPanel.SetDock(button, Dock.Right);
        button.Margin = new Thickness(8, 0, 0, 0);
        return new DockPanel { Children = { button, main } };
    }
}
