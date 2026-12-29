using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>
/// The first start: how recordings become text, the audio folder, and that this is an alpha version. DialogResult true = "Get
/// started"; closed with X or Esc nothing was chosen.
/// </summary>
public sealed class WelcomeWindow : Window
{
    public WelcomeChoice Choice => new(way, folder);
    TranscribeWay way = TranscribeWay.OnThisPc;
    string folder;

    public WelcomeWindow(string folder)
    {
        this.folder = folder;
        Title = "Jotter";
        Width = 520; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/Controls.xaml") });
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Text");
        NoWhiteFlash.Apply(this);

        var page = new StackPanel { Margin = new Thickness(28, 24, 28, 20) };
        var title = Text(Strings.Get("WelcomeTitle"), 26);
        title.SetResourceReference(TextBlock.FontFamilyProperty, "SerifDisplay");
        page.Children.Add(title);

        page.Children.Add(Heading("WelcomeWay"));
        AddWay(TranscribeWay.OnThisPc, "WayLocal");
        AddWay(TranscribeWay.Cloud, "WayCloud");
        AddWay(TranscribeWay.Off, "WayOff");

        page.Children.Add(Heading("WelcomeFolder"));
        var row = new DockPanel();
        var change = new Button { Name = "ChangeFolder", Content = Strings.Get("WelcomeChange"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(change, Dock.Right);
        var path = Text(folder, 13);
        path.VerticalAlignment = VerticalAlignment.Center;
        change.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog();
            if (dlg.ShowDialog(this) == true) path.Text = this.folder = dlg.FolderName;
        };
        row.Children.Add(change);
        row.Children.Add(path);
        page.Children.Add(row);
        page.Children.Add(Muted(Strings.Get("WelcomeFolderInfo"), new Thickness(0, 4, 0, 0)));

        page.Children.Add(Muted(Strings.Get("WelcomeAlpha"), new Thickness(0, 18, 0, 0)));

        var start = new Button { Content = Strings.Get("WelcomeStart"), MinWidth = 110, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        start.Click += (_, _) => DialogResult = true;
        page.Children.Add(start);
        Content = page;
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; DialogResult = false; } };

        void AddWay(TranscribeWay which, string key)
        {
            var text = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
            text.Children.Add(Text(Strings.Get(key), 14));
            text.Children.Add(Muted(Strings.Get(key + "Info"), new Thickness(0, 2, 0, 0)));
            var choice = new RadioButton { Content = text, Tag = which, GroupName = "Way", IsChecked = which == way, Margin = new Thickness(0, 0, 0, 10), VerticalContentAlignment = VerticalAlignment.Top };
            choice.SetResourceReference(ForegroundProperty, "Text");
            System.Windows.Automation.AutomationProperties.SetName(choice, Strings.Get(key));
            choice.Checked += (_, _) => way = which;
            page.Children.Add(choice);
        }
    }

    static TextBlock Text(string text, double size) => new() { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };

    static TextBlock Heading(string key)
    {
        var t = Text(Strings.Get(key), 14);
        t.FontWeight = FontWeights.SemiBold;
        t.Margin = new Thickness(0, 18, 0, 10);
        return t;
    }

    static TextBlock Muted(string text, Thickness margin)
    {
        var t = Text(text, 12);
        t.Margin = margin;
        t.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return t;
    }
}
