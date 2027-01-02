using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Jotter.App;

/// <summary>The properties of the open note as label and value; the values can be selected and copied.</summary>
public sealed class NoteInfoWindow : Dialog
{
    public NoteInfoWindow(IReadOnlyList<(string Label, string Value)> rows) : base(460)
    {
        Title = Strings.Get("NoteInfo");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        foreach (var (label, value) in rows)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = new TextBlock { Text = label, FontSize = 13, Margin = new Thickness(0, 4, 18, 4) };
            name.Follow(TextBlock.ForegroundProperty, "Muted");
            // A read-only box without a frame: looks like text, but can be copied.
            var box = new TextBox
            {
                Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 4, 0, 4),
                Theme = Looks.Named("PlainText"),
            };
            box.Name(label);
            Grid.SetRow(name, row); Grid.SetRow(box, row); Grid.SetColumn(box, 1);
            grid.Children.Add(name); grid.Children.Add(box);
        }

        var close = new Button
        {
            Content = Strings.Get("SettingsClose"), MinWidth = 80, Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true,
        };
        var panel = new StackPanel { Margin = new Thickness(20, 14, 20, 16) };
        panel.Children.Add(grid);
        panel.Children.Add(close);
        Content = panel;
    }
}
