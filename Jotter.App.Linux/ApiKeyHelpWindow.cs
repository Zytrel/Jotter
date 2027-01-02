using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>"How to get API keys": what each online provider offers, with a link to the page that creates its key.</summary>
public sealed class ApiKeyHelpWindow : Dialog
{
    public ApiKeyHelpWindow() : base(480, 13)
    {
        Title = Strings.Get("KeyHelpTitle");
        Opened += (_, _) => { if (Screens.ScreenFromWindow(this) is { } screen) MaxHeight = screen.WorkingArea.Height / screen.Scaling - 40; };   // scrolls on a small screen

        var list = new StackPanel { Margin = new Thickness(20, 10, 20, 0) };
        list.Children.Add(Muted(Strings.Get("KeyHelpIntro"), new Thickness(0, 0, 0, 4)));
        var entries = ApiKeyHelp.Entries;
        foreach (var entry in entries) list.Children.Add(Entry(entry, last: entry == entries[^1]));

        var close = new Button
        {
            Content = Strings.Get("SettingsClose"), MinWidth = 90, Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(20, 8, 20, 16), HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true,
        };
        DockPanel.SetDock(close, Dock.Bottom);
        Content = new DockPanel { Children = { close, new ScrollViewer { VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = list } } };
    }

    static Border Entry(ApiKeyHelpEntry entry, bool last)
    {
        var label = new TextBlock { Text = entry.Label, FontSize = 11 };
        label.Follow(TextBlock.ForegroundProperty, entry.Free ? "SecondaryText" : "Muted");
        var badge = new Border
        {
            Child = label, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        badge.Follow(Border.BorderBrushProperty, entry.Free ? "SecondaryText" : "Line");
        var name = new TextBlock { Text = entry.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        var link = Looks.Link(entry.Shown, () => Open(entry.Url));
        link.Tip(entry.Url);
        link.HorizontalAlignment = HorizontalAlignment.Left;

        var box = new Border
        {
            Padding = new Thickness(0, 11, 0, 11), BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1),
            Child = new StackPanel
            {
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { name, badge } },
                    Muted(entry.Text, new Thickness(0, 3, 0, 4)),
                    link,
                }
            }
        };
        box.Follow(Border.BorderBrushProperty, "Line");
        return box;
    }

    static TextBlock Muted(string text, Thickness margin)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = margin };
        block.Follow(TextBlock.ForegroundProperty, "Muted");
        return block;
    }

    internal static void Open(string url)
    {
        try { Jotter.Linux.Opener.Open(url); }
        catch (Exception ex) { Log.Error("Opening a link failed", ex); }
    }
}
