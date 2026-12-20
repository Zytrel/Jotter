using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;
using Jotter.Local;

namespace Jotter.App;

/// <summary>Lists the downloaded local models with Re-download and Delete. The explicit click is the user's decision; Delete still asks, and a model in use is blocked.</summary>
public partial class ModelsWindow : Window
{
    readonly string modelsDir;
    readonly Func<ISet<string>> inUse;
    bool downloading;

    public ModelsWindow(string modelsDir, Func<ISet<string>> inUse)
    {
        this.modelsDir = modelsDir;
        this.inUse = inUse;
        InitializeComponent();
        NoWhiteFlash.Apply(this);
        Title = Strings.Get("ModelsTitle");
        IntroText.Text = Strings.Get("ModelsIntro");
        NoneText.Text = Strings.Get("ModelsNone");
        CloseBtn.Content = Strings.Get("ModelClose");
        Closing += (_, e) => { if (downloading) e.Cancel = true; };
        Refresh();
    }

    static string NameOf(LocalModel m) => m.Id == ModelManager.LlmId ? Strings.Get("ModelAiName") : Strings.Get("Model." + m.Id);

    void Refresh()
    {
        Rows.Children.Clear();
        var models = ModelManager.Downloaded(modelsDir);
        NoneText.Visibility = models.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var m in models) Rows.Children.Add(BuildRow(m));
    }

    UIElement BuildRow(LocalModel m)
    {
        var mb = ModelManager.SizeOf(modelsDir, m) / 1_000_000;
        var name = new TextBlock { Text = NameOf(m), TextWrapping = TextWrapping.Wrap };
        var info = new TextBlock { Text = $"{mb} MB", FontSize = 12, Foreground = (System.Windows.Media.Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap };
        var texts = new StackPanel { Children = { name, info } };
        var redo = new Button { Content = Strings.Get("ModelRedownload"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        var del = new Button { Content = Strings.Get("ModelDelete"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { redo, del } };
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        row.Children.Add(texts);

        bool Blocked()
        {
            if (!inUse().Contains(m.Id)) return false;
            info.Text = $"{mb} MB · {Strings.Get("ModelInUse")}";
            JotterMessage.Show(this, Strings.Get("ModelInUseBlocked"), "Jotter", MessageBoxButton.OK, MessageBoxImage.Information);
            return true;
        }

        del.Click += (_, _) =>
        {
            if (downloading || Blocked()) return;
            if (JotterMessage.Show(this, Strings.Get("ModelDeleteConfirm", NameOf(m), mb.ToString()), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try { ModelManager.Delete(modelsDir, m); }
            catch (Exception ex) { Log.Error("Could not delete model " + m.FileName, ex); info.Text = Strings.Get("ModelFailed", ex.Message); return; }
            Refresh();
        };

        redo.Click += async (_, _) =>
        {
            if (downloading || Blocked()) return;
            if (JotterMessage.Show(this, Strings.Get("ModelRedownloadConfirm", NameOf(m), mb.ToString()), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            downloading = true; redo.IsEnabled = false; del.IsEnabled = false;
            info.Text = Strings.Get("ModelDownloadingNoPct");
            try
            {
                await Task.Run(() => ModelManager.RedownloadAsync(modelsDir, m,
                    p => Dispatcher.Invoke(() => info.Text = p.Percent >= 0 ? Strings.Get("ModelDownloading", p.Percent) : Strings.Get("ModelDownloadingNoPct")),
                    CancellationToken.None));
                info.Text = $"{ModelManager.SizeOf(modelsDir, m) / 1_000_000} MB · {Strings.Get("ModelDone")}";
            }
            catch (Exception ex) { Log.Error("Re-download failed for " + m.FileName, ex); info.Text = Strings.Get("ModelFailed", ex.Message); }
            finally { downloading = false; redo.IsEnabled = true; del.IsEnabled = true; }
        };
        return row;
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
