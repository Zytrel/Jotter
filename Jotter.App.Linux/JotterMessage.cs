using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Jotter.App;

/// <summary>A question or a message with its buttons, in the app's theme.</summary>
public sealed class JotterMessage : Dialog
{
    Answer result;

    JotterMessage(string message, string title, Ask buttons, Answer closed, bool discard = false) : base(440)
    {
        Title = title;
        result = closed;   // closing with X or Esc

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        void Add(string key, Answer answer, bool isDefault, bool isCancel)
        {
            var b = new Button { Content = Strings.Get(key), MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 3, 10, 3), IsDefault = isDefault, IsCancel = isCancel };
            b.Click += (_, _) => { result = answer; DialogResult = true; };
            row.Children.Add(b);
        }
        if (discard)
        {
            Add("DiscardChanges", Answer.Yes, false, false);
            Add("KeepEditing", Answer.Cancel, true, true);
        }
        else switch (buttons)
        {
            case Ask.Ok: Add("Ok", Answer.Ok, true, true); break;
            case Ask.OkCancel: Add("Ok", Answer.Ok, true, false); Add("Cancel", Answer.Cancel, false, true); break;
            case Ask.YesNo: Add("Yes", Answer.Yes, true, false); Add("No", Answer.No, false, true); break;
            default: Add("Yes", Answer.Yes, true, false); Add("No", Answer.No, false, false); Add("Cancel", Answer.Cancel, false, true); break;
        }
        panel.Children.Add(row);
        Content = panel;
    }

    /// <summary>The question before edits are lost ("Discard" / "Keep editing"). True = discard; Esc and X keep editing.</summary>
    public static async Task<bool> ConfirmDiscardAsync(Window? owner, string question)
    {
        var dlg = new JotterMessage(question, "Jotter", Ask.OkCancel, Answer.Cancel, discard: true);
        await dlg.ShowAsync(owner);
        return dlg.result == Answer.Yes;
    }

    public static async Task<Answer> AskAsync(Window? owner, string message, string title = "Jotter", Ask buttons = Ask.Ok)
    {
        var dlg = new JotterMessage(message, title, buttons, buttons switch { Ask.Ok => Answer.Ok, Ask.YesNo => Answer.No, _ => Answer.Cancel });
        await dlg.ShowAsync(owner);
        return dlg.result;
    }
}
