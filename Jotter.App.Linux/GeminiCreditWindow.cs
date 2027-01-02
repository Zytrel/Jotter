using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Jotter.App;

/// <summary>
/// The Google account behind the Gemini key has no credit left: why, and how to get to the free tier. With a question it also
/// asks whether the local model may stand in (DialogResult true = yes; X and Esc = no), otherwise it only has "Close".
/// </summary>
public sealed class GeminiCreditWindow : Dialog
{
    const string ProjectsUrl = "https://aistudio.google.com/projects", ProjectsShown = "aistudio.google.com/projects";

    public GeminiCreditWindow(string? question) : base(480, 13)
    {
        Title = "Jotter";

        var panel = new StackPanel { Margin = new Thickness(20, 12, 20, 16) };
        panel.Children.Add(new TextBlock { Text = Strings.Get("GeminiCreditTitle"), FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(Line(Strings.Get("GeminiCreditWhy"), "Muted"));
        panel.Children.Add(new TextBlock { Text = Strings.Get("GeminiCreditFree"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 14, 0, 4) });
        for (var i = 1; i <= 3; i++)
        {
            var number = Line($"{i}.", "Muted");
            number.Width = 22;
            DockPanel.SetDock(number, Dock.Left);
            panel.Children.Add(new DockPanel { Margin = new Thickness(4, 0, 0, 2), Children = { number, Line(Strings.Get("GeminiCreditStep" + i), "Muted") } });
        }
        var link = Looks.Link(ProjectsShown, () => ApiKeyHelpWindow.Open(ProjectsUrl));
        link.Tip(ProjectsUrl);
        (link.HorizontalAlignment, link.Margin) = (HorizontalAlignment.Left, new Thickness(0, 6, 0, 10));
        panel.Children.Add(link);
        panel.Children.Add(Line(Strings.Get("GeminiCreditPay"), "Muted"));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        Button Add(string key)
        {
            var b = new Button { Content = Strings.Get(key), MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3) };
            buttons.Children.Add(b);
            return b;
        }
        if (question != null)
        {
            var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(0, 13, 0, 0), Child = Line(question, "Text") };
            line.Follow(Border.BorderBrushProperty, "Line");
            panel.Children.Add(line);
            var yes = Add("GeminiCreditLocal");
            yes.IsDefault = true;
            yes.Click += (_, _) => DialogResult = true;
            Add("GeminiCreditNotNow").IsCancel = true;
        }
        else
        {
            var close = Add("SettingsClose");
            close.IsDefault = close.IsCancel = true;
        }
        panel.Children.Add(buttons);
        Content = panel;
    }

    static TextBlock Line(string text, string color)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        block.Follow(TextBlock.ForegroundProperty, color);
        return block;
    }
}
