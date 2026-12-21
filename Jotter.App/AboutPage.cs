using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jotter.Core;

namespace Jotter.App;

/// <summary>The About page and the Release Notes page of the settings sheet.</summary>
static class AboutPage
{
    public const string HomepageUrl = "https://pji-soft.github.io/Jotter/";
    public const string RepoUrl = "https://github.com/Zytrel/Jotter";
    const string LicenseUrl = "https://www.gnu.org/licenses/gpl-3.0.html";

    /// <summary>Logo, name and version, then links (homepage, license, issues) and credits.</summary>
    public static StackPanel About()
    {
        var page = new StackPanel();
        var serif = (FontFamily)Application.Current.FindResource("SerifDisplay");

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        var logo = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Logo.png")), Width = 64, Height = 64 };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var name = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock { Text = "Jotter", FontFamily = serif, FontSize = 32 });
        var version = new TextBlock { Text = Strings.Get("AboutVersion", VersionInfo.Text), FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = SettingsLayout.Res("Accent") };
        name.Children.Add(new Border
        {
            Background = SettingsLayout.Res("Selected"), CornerRadius = new CornerRadius(11), Padding = new Thickness(11, 3, 11, 4), Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Child = version
        });
        head.Children.Add(logo); head.Children.Add(name);
        page.Children.Add(head);
        page.Children.Add(new TextBlock
        {
            Text = Strings.Get("AboutTagline"), FontFamily = (FontFamily)Application.Current.FindResource("Serif"), FontSize = 16, TextWrapping = TextWrapping.Wrap,
            Foreground = SettingsLayout.Res("Muted"), Margin = new Thickness(0, 8, 0, 0)
        });

        page.Group(Strings.Get("AboutLinks"));
        page.Row(Strings.Get("AboutHomepage"), Link("pji-soft.github.io/Jotter", () => Open(HomepageUrl)));
        page.Row(Strings.Get("AboutLicense"), Link("GPL-3.0-or-later", () => Open(LicenseUrl)));
        page.Row(Strings.Get("AboutIssues"), Link(Strings.Get("AboutIssuesLink"), () => Open(RepoUrl + "/issues")));

        page.Group(Strings.Get("AboutCredits"));
        page.Row(Strings.Get("CreditAuthor"), Plain("Zytrel"));
        page.Row("Newsreader", Plain(Strings.Get("CreditNewsreader")));
        page.Row("Whisper, whisper.cpp", Plain(Strings.Get("CreditWhisper")));
        page.Row("llama.cpp, LLamaSharp", Plain(Strings.Get("CreditLlama")));
        page.Row("NAudio", Plain(Strings.Get("CreditNAudio")));
        page.Row(Strings.Get("CreditMore"), Link("THIRD-PARTY-NOTICES.md", () => Open(RepoUrl + "/blob/main/THIRD-PARTY-NOTICES.md")));
        page.Note(Strings.Get("AboutWarranty")).Margin = new Thickness(0, 14, 0, 4);
        return page;
    }

    /// <summary>The release notes: the built-in RELEASENOTES.md (German: RELEASENOTES.de.md), newest release first; the running version is marked.</summary>
    public static StackPanel ReleaseNotesPage()
    {
        var page = new StackPanel();
        var serif = (FontFamily)Application.Current.FindResource("SerifDisplay");
        var releases = ReleaseNotes.Load(Strings.Language);
        if (releases.Count == 0) { page.Note(Strings.Get("ReleaseNotesMissing")); return page; }
        foreach (var release in releases)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, page.Children.Count == 0 ? 6 : 22, 0, 0) };
            head.Children.Add(new TextBlock { Text = release.IsUnreleased ? Strings.Get("ReleaseNotesUnreleased") : release.Version, FontFamily = serif, FontSize = 21, VerticalAlignment = VerticalAlignment.Bottom });
            if (release.Version.Equals(VersionInfo.Current, StringComparison.OrdinalIgnoreCase))
            {
                head.Children.Add(new Border
                {
                    Background = SettingsLayout.Res("Gold"), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(10, 0, 0, 1), VerticalAlignment = VerticalAlignment.Bottom,   // bottoms line up, so the badge text sits on the heading baseline
                   
                    Child = new TextBlock { Text = Strings.Get("ReleaseNotesInstalled"), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = SettingsLayout.Res("OnGold") }
                });
            }
            page.Children.Add(head);
            if (release.Date != null) page.Children.Add(new TextBlock { Text = release.Date, FontSize = 12, Foreground = SettingsLayout.Res("Muted"), Margin = new Thickness(0, 0, 0, 2) });
            foreach (var item in release.Items)
            {
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                var dot = new System.Windows.Shapes.Ellipse { Width = 5, Height = 5, Fill = SettingsLayout.Res("Gold"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 7, 11, 0) };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                row.Children.Add(new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap });
                page.Children.Add(row);
            }
            page.Children.Add(new Border { BorderBrush = SettingsLayout.Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 16, 0, 0) });
        }
        return page;
    }

    static TextBlock Plain(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = SettingsLayout.Res("Muted") };

    static TextBlock Link(string text, Action open)
    {
        var link = new Hyperlink(new Run(text)) { Foreground = SettingsLayout.Res("Accent") };
        link.Click += (_, _) => open();
        return new TextBlock(link) { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    }

    static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Opening a link failed", ex); }
    }
}
