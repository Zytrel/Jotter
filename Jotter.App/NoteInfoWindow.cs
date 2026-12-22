using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Jotter.App;

/// <summary>The properties of the open note as label and value; the values can be selected and copied.</summary>
public sealed class NoteInfoWindow : Window
{
    public NoteInfoWindow(IReadOnlyList<(string Label, string Value)> rows)
    {
        Title = Strings.Get("NoteInfo");
        Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (label, value) in rows)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = new TextBlock { Text = label, FontSize = 13, Margin = new Thickness(0, 4, 18, 4) };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            // A read-only box without a frame: looks like text, but can be copied.
            var box = new TextBox
            {
                Text = value, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 4, 0, 4),
                Style = (Style)FindResource("PlainText"),
            };
            BindingOperations.SetBinding(box, System.Windows.Automation.AutomationProperties.NameProperty, new Binding { Source = label });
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
