using System.Windows;
using System.Windows.Controls;

using Jotter.Core;
using Jotter.Local;

namespace Jotter.App;

/// <summary>
/// Measures how fast the speech models are on this PC (settings, transcription page): one line per model, one column per device.
/// What is listed and what the cells say is in <see cref="BenchmarkForm"/>. Closing it ends a run or a download first.
/// </summary>
public sealed class BenchmarkWindow : Window
{
    readonly BenchmarkForm form;
    readonly string modelsDir;
    readonly Func<(ISet<string> Used, bool Busy)> use;
    readonly StackPanel rows = new();
    readonly TextBlock note = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    internal readonly Button StartBtn = new() { MinWidth = 100, Padding = new Thickness(14, 5, 14, 5) }, CloseBtn = new() { IsCancel = true, MinWidth = 90, Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(8, 0, 0, 0) };
    CancellationTokenSource? work;   // the run or the download in progress
    SpeechModel? downloading;
    string progress = "";
    bool closing;

    public BenchmarkWindow(BenchmarkForm form, string modelsDir, Func<(ISet<string> Used, bool Busy)> use)
    {
        this.form = form;
        this.modelsDir = modelsDir;
        this.use = use;
        Title = Strings.Get("BenchmarkTitle");
        Width = 640; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 13;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { StartBtn, CloseBtn } };
        DockPanel.SetDock(buttons, Dock.Right);
        note.Margin = new Thickness(0, 0, 12, 0);
        note.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        Content = new StackPanel
        {
            Margin = new Thickness(20, 16, 20, 16),
            Children = { Text(Strings.Get("BenchmarkIntro"), "Muted", margin: new Thickness(0, 0, 0, 14)), rows, new DockPanel { Margin = new Thickness(0, 14, 0, 0), Children = { buttons, note } } }
        };
        CloseBtn.Content = Strings.Get("ModelClose");
        CloseBtn.Click += (_, _) => Close();
        StartBtn.Click += async (_, _) => { if (work != null) Stop(); else await MeasureAsync(); };
        Closing += (_, e) =>
        {
            if (work == null) return;
            e.Cancel = closing = true;   // closes by itself as soon as the helper has let go of the model
            Stop();
        };
        Refresh();
    }

    static TextBlock Text(string text, string color, double size = 13, Thickness margin = default)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Margin = margin };
        block.SetResourceReference(TextBlock.ForegroundProperty, color);
        return block;
    }

    void Refresh()
    {
        rows.Children.Clear();
        var used = use().Used;
        var head = Row();
        Put(head, 0, Text(Strings.Get("BenchmarkModel"), "Muted", 12));
        for (var i = 0; i < form.Devices.Count; i++) Put(head, i + 1, Text(Strings.Get(form.Devices[i] == WhisperDevice.Cpu ? "BenchmarkCpu" : "BenchmarkCard"), "Muted", 12));
        AddLine(head);
        foreach (var m in form.Models)
        {
            var row = Row();
            var size = Text(BenchmarkForm.SizeOf(m), "Muted", 12);
            if (used.Contains(m.Id))
            {
                var mark = new System.Windows.Documents.Run(" " + Strings.Get("ModelUsed"));
                mark.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
                size.Inlines.Add(mark);
            }
            Put(row, 0, new StackPanel { Children = { Text(BenchmarkForm.NameOf(m), "Text"), size } });
            for (var i = 0; i < form.Devices.Count; i++)
            {
                var cell = form.Cell(m, form.Devices[i]);
                var said = Text(cell.Text, cell.Measured ? "Text" : "Muted");
                if (cell.Measured) said.FontWeight = FontWeights.SemiBold;
                var parts = new StackPanel { Children = { said } };
                if (cell.Detail.Length > 0) parts.Children.Add(Text(cell.Detail, "Muted", 12));
                Put(row, i + 1, parts);
            }
            if (form.Offered(m)) Put(row, form.Devices.Count + 1, DownloadButton(m));
            AddLine(row);
        }
        StartBtn.Content = Strings.Get(work == null ? "BenchmarkStart" : work.IsCancellationRequested ? "Cancelling" : "Cancel");
        StartBtn.IsEnabled = work is not { IsCancellationRequested: true };
    }

    Button DownloadButton(WhisperModelInfo m)
    {
        var b = new Button { Content = downloading == m.Type ? progress : Strings.Get("BenchmarkDownload"), Padding = new Thickness(10, 3, 10, 3), IsEnabled = work == null };
        System.Windows.Automation.AutomationProperties.SetName(b, Strings.Get("BenchmarkDownload") + " " + BenchmarkForm.NameOf(m));
        b.Click += async (_, _) => await DownloadAsync(m);
        return b;
    }

    Grid Row()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        foreach (var _ in form.Devices) row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        return row;
    }

    static void Put(Grid row, int column, FrameworkElement what)
    {
        what.VerticalAlignment = VerticalAlignment.Center;
        if (what is Button) what.HorizontalAlignment = HorizontalAlignment.Right; else what.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(what, column);
        row.Children.Add(what);
    }

    void AddLine(Grid row)
    {
        var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 6, 0, 6), Child = row };
        line.SetResourceReference(Border.BorderBrushProperty, "Line");
        rows.Children.Add(line);
    }

    void Stop() { work?.Cancel(); Refresh(); }

    async Task MeasureAsync()
    {
        if (work != null) return;
        note.Text = "";
        using var cts = work = new CancellationTokenSource();
        try { note.Text = await form.RunAsync(Refresh, cts.Token) ?? ""; }
        catch (Exception ex) { Log.Error("The benchmark failed", ex); note.Text = ex.Message; }
        finally { Ended(); }
    }

    async Task DownloadAsync(WhisperModelInfo m)
    {
        if (work != null) return;
        note.Text = "";
        progress = Strings.Get("ModelDownloadingNoPct");
        downloading = m.Type;
        using var cts = work = new CancellationTokenSource();
        Refresh();
        try
        {
            var file = ModelManager.Catalog.First(x => x.Id == m.Id);
            await Task.Run(() => ModelManager.RedownloadAsync(modelsDir, file, p => Dispatcher.BeginInvoke(() =>
            {
                var now = p.Percent >= 0 ? Strings.Get("ModelDownloading", p.Percent) : Strings.Get("ModelDownloadingNoPct");
                if (downloading == null || now == progress) return;
                progress = now;
                Refresh();
            }), cts.Token));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("Download failed for " + m.Id, ex); note.Text = Strings.Get("ModelFailed", ex.Message); }
        finally { downloading = null; Ended(); }
    }

    void Ended()
    {
        work = null;
        Refresh();
        if (closing) Close();
    }
}
