using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Controls.Documents;
using Avalonia.Threading;
using Jotter.Core;
using Jotter.Local;

namespace Jotter.App;

/// <summary>Lists the downloaded local models with Re-download and Delete, and marks the ones the settings use. The explicit click is the user's decision; Delete still asks, and a used model is blocked while a run is going on.</summary>
public sealed class ModelsWindow : Dialog
{
    readonly string modelsDir;
    readonly Func<(ISet<string> Used, bool Busy)> use;
    bool downloading;
    readonly StackPanel Rows = new();
    readonly TextBlock NoneText = new() { Margin = new Thickness(0, 4, 0, 8), IsVisible = false };

    public ModelsWindow(string modelsDir, Func<(ISet<string> Used, bool Busy)> use) : base(560)
    {
        this.modelsDir = modelsDir;
        this.use = use;
        Title = Strings.Get("ModelsTitle");
        MaxHeight = 640;
        var intro = new TextBlock { Text = Strings.Get("ModelsIntro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) }.Follow(TextBlock.ForegroundProperty, "Muted");
        NoneText.Follow(TextBlock.ForegroundProperty, "Muted");
        NoneText.Text = Strings.Get("ModelsNone");
        var close = new Button { Content = Strings.Get("ModelClose"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(18, 5, 18, 5), IsDefault = true, IsCancel = true };
        Content = new StackPanel { Margin = new Thickness(20, 20, 20, 14), Children = { intro, Rows, NoneText, close } };
        Closing += (_, e) => { if (downloading) e.Cancel = true; };
        Refresh();
    }

    static string NameOf(LocalModel m) => m.Id == ModelManager.LlmId ? Strings.Get("ModelAiName") : Strings.Get("Model." + m.Id);

    void Refresh()
    {
        Rows.Children.Clear();
        var models = ModelManager.Downloaded(modelsDir);
        NoneText.IsVisible = models.Count == 0;
        foreach (var m in models) Rows.Children.Add(BuildRow(m));
    }

    Control BuildRow(LocalModel m)
    {
        var mb = ModelManager.SizeOf(modelsDir, m) / 1_000_000;
        var name = new TextBlock { Text = NameOf(m), TextWrapping = TextWrapping.Wrap };
        var info = new TextBlock { FontSize = 12, Foreground = Looks.Brush("Muted"), TextWrapping = TextWrapping.Wrap };
        void ShowSize(long size, string? note = null)
        {
            info.Text = note == null ? $"{size} MB" : $"{size} MB · {note}";
            if (!use().Used.Contains(m.Id)) return;
            var mark = new Run(" " + Strings.Get("ModelUsed"));
            mark.Follow(TextElement.ForegroundProperty, "SecondaryText");
            info.Inlines!.Add(mark);
        }
        ShowSize(mb);
        var texts = new StackPanel { Children = { name, info } };
        var redo = new Button { Content = Strings.Get("ModelRedownload"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        var del = new Button { Content = Strings.Get("ModelDelete"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { redo, del } };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(texts);

        async Task<bool> BlockedAsync()
        {
            var (used, busy) = use();
            if (!busy || !used.Contains(m.Id)) return false;
            ShowSize(mb, Strings.Get("ModelInUse"));
            await JotterMessage.AskAsync(this, Strings.Get("ModelInUseBlocked"));
            return true;
        }

        del.Click += async (_, _) =>
        {
            if (downloading || await BlockedAsync()) return;
            if (await JotterMessage.AskAsync(this, Strings.Get("ModelDeleteConfirm", NameOf(m), mb.ToString()), buttons: Ask.YesNo) != Answer.Yes) return;
            try { ModelManager.Delete(modelsDir, m); }
            catch (Exception ex) { Log.Error("Could not delete model " + m.FileName, ex); info.Text = Strings.Get("ModelFailed", ex.Message); return; }
            Refresh();
        };

        redo.Click += async (_, _) =>
        {
            if (downloading || await BlockedAsync()) return;
            if (await JotterMessage.AskAsync(this, Strings.Get("ModelRedownloadConfirm", NameOf(m), mb.ToString()), buttons: Ask.YesNo) != Answer.Yes) return;
            downloading = true; redo.IsEnabled = false; del.IsEnabled = false;
            info.Text = Strings.Get("ModelDownloadingNoPct");
            try
            {
                await Task.Run(() => ModelManager.RedownloadAsync(modelsDir, m,
                    p => Dispatcher.UIThread.Post(() => info.Text = p.Percent >= 0 ? Strings.Get("ModelDownloading", p.Percent) : Strings.Get("ModelDownloadingNoPct")),
                    CancellationToken.None));
                ShowSize(ModelManager.SizeOf(modelsDir, m) / 1_000_000, Strings.Get("ModelDone"));
            }
            catch (Exception ex) { Log.Error("Re-download failed for " + m.FileName, ex); info.Text = Strings.Get("ModelFailed", ex.Message); }
            finally { downloading = false; redo.IsEnabled = true; del.IsEnabled = true; }
        };
        return row;
    }
}
