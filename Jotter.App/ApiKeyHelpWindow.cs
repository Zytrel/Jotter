using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Jotter.Core;

namespace Jotter.App;

/// <summary>"How to get API keys": what each online provider offers, with a link to the page that creates its key.</summary>
public sealed class ApiKeyHelpWindow : Window
{
    public ApiKeyHelpWindow()
    {
        Title = Strings.Get("KeyHelpTitle");
        Width = 480; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        MaxHeight = SystemParameters.WorkArea.Height;   // scrolls on a small screen
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);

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
        Content = new DockPanel { Children = { close, new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list } } };
    }

    static Border Entry(ApiKeyHelpEntry entry, bool last)
    {
        var label = new TextBlock { Text = entry.Label, FontSize = 11 };
        label.SetResourceReference(TextBlock.ForegroundProperty, entry.Free ? "Accent" : "Muted");
        var badge = new Border
        {
            Child = label, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 1),
            Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        badge.SetResourceReference(Border.BorderBrushProperty, entry.Free ? "Accent" : "Line");
        var name = new TextBlock { Text = entry.Name, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        var link = new Hyperlink(new Run(entry.Shown)) { ToolTip = entry.Url };
        link.SetResourceReference(TextElement.ForegroundProperty, "Accent");
        link.Click += (_, _) => Open(entry.Url);

        var box = new Border
        {
            Padding = new Thickness(0, 11, 0, 11), BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1),
            Child = new StackPanel
            {
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Children = { name, badge } },
                    Muted(entry.Text, new Thickness(0, 3, 0, 4)),
                    new TextBlock(link) { HorizontalAlignment = HorizontalAlignment.Left },
                }
            }
        };
        box.SetResourceReference(Border.BorderBrushProperty, "Line");
        return box;
    }

    static TextBlock Muted(string text, Thickness margin)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = margin };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return block;
    }

    internal static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Opening a link failed", ex); }
    }
}
