using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using System.Diagnostics;
using Jotter.Core;

namespace Jotter.App;

/// <summary>The About page and the Release Notes page of the settings sheet.</summary>
static class AboutPage
{
    public const string HomepageUrl = "https://pji-soft.github.io/Jotter/";
    public const string AndroidPageUrl = "https://pji-soft.github.io/Jotter/Android/";
    public const string RepoUrl = "https://github.com/Zytrel/Jotter";
    const string LicenseUrl = "https://www.gnu.org/licenses/gpl-3.0.html";

    /// <summary>Logo, name and version, then links (homepage, license, issues) and credits.</summary>
    public static StackPanel About()
    {
        var page = new StackPanel();
        var serif = (FontFamily)Application.Current!.FindResource("SerifDisplay")!;

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        var logo = new Image { Source = new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Jotter/Assets/Logo.png"))), Width = 64, Height = 64 };
        RenderOptions.SetBitmapInterpolationMode(logo, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        var name = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.Children.Add(new TextBlock { Text = "Jotter", FontFamily = serif, FontSize = 32 });
        var version = new TextBlock { Text = Strings.Get("AboutVersion", VersionInfo.Text), FontSize = 12, FontWeight = FontWeight.SemiBold, Foreground = SettingsLayout.Res("PrimaryText") };
        name.Children.Add(new Border
        {
            Background = SettingsLayout.Res("Selected"), CornerRadius = new CornerRadius(11), Padding = new Thickness(11, 3, 11, 4), Margin = new Thickness(0, 4, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Child = version
        });
        head.Children.Add(logo); head.Children.Add(name);
        page.Children.Add(head);
        page.Children.Add(new TextBlock
        {
            Text = Strings.Get("AboutTagline"), FontFamily = (FontFamily)Application.Current!.FindResource("Serif")!, FontSize = 16, TextWrapping = TextWrapping.Wrap,
            Foreground = SettingsLayout.Res("Muted"), Margin = new Thickness(0, 8, 0, 0)
        });

        page.Group(Strings.Get("AboutLinks"));
        page.Row(Strings.Get("AboutHomepage"), Link("pji-soft.github.io/Jotter", () => Open(HomepageUrl)));
        page.Row("Android", Link("pji-soft.github.io/Jotter/Android", () => Open(AndroidPageUrl)));
        page.Row(Strings.Get("AboutLicense"), Link("GPL-3.0-or-later", () => Open(LicenseUrl)));
        page.Row(Strings.Get("AboutIssues"), Link(Strings.Get("AboutIssuesLink"), () => Open(RepoUrl + "/issues")));

        page.Group(Strings.Get("AboutCredits"));
        page.Row(Strings.Get("CreditAuthor"), Plain("Zytrel"));
        page.Row(Strings.Get("CreditContributor"), Plain(Strings.Get("CreditFabloan")));
        page.Row("Newsreader", Plain(Strings.Get("CreditNewsreader")));
        page.Row("Whisper, whisper.cpp", Plain(Strings.Get("CreditWhisper")));
        page.Row("Parakeet TDT 0.6B v3", Plain(Strings.Get("CreditParakeet")));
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
        var serif = (FontFamily)Application.Current!.FindResource("SerifDisplay")!;
        var releases = ReleaseNotes.Load(Strings.Language);
        if (releases.Count == 0) { page.Note(Strings.Get("ReleaseNotesMissing")); return page; }
        foreach (var release in releases)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, page.Children.Count == 0 ? 6 : 22, 0, 0) };
            var title = new TextBlock { Text = release.IsUnreleased ? Strings.Get("ReleaseNotesUnreleased") : release.Version, FontFamily = serif, FontSize = 21, VerticalAlignment = VerticalAlignment.Top };
            head.Children.Add(title);
            if (release.Version.Equals(VersionInfo.Current, StringComparison.OrdinalIgnoreCase))
            {
                var badge = new Border
                {
                    Background = SettingsLayout.Res("Secondary"), CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = Strings.Get("ReleaseNotesInstalled"), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = SettingsLayout.Res("OnSecondary") }
                };
                CentreOnCapitals(badge, title);
                head.Children.Add(badge);
            }
            page.Children.Add(head);
            if (release.Date != null) page.Children.Add(new TextBlock { Text = release.Date, FontSize = 12, Foreground = SettingsLayout.Res("Muted"), Margin = new Thickness(0, 0, 0, 2) });
            foreach (var group in release.Groups)
            {
                if (group.Title != null)
                    page.Children.Add(new TextBlock
                    {
                        Text = SettingsLayout.Heading(group.Title), FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = SettingsLayout.Res("SecondaryText"), Margin = new Thickness(0, 12, 0, 1)
                    });
                foreach (var item in ReleaseNotes.ForApp(group, ReleaseNotes.Linux))
                {
                    var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                    var dot = new Avalonia.Controls.Shapes.Ellipse { Width = 5, Height = 5, Fill = SettingsLayout.Res("Secondary"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(2, 7, 11, 0) };
                    DockPanel.SetDock(dot, Dock.Left);
                    row.Children.Add(dot);
                    row.Children.Add(new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap });
                    page.Children.Add(row);
                }
            }
            page.Children.Add(new Border { BorderBrush = SettingsLayout.Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 16, 0, 0) });
        }
        return page;
    }

    /// <summary>
    /// Puts the middle of <paramref name="badge"/> on the middle of the digits and capitals of <paramref name="title"/>
    /// (both top aligned). The line box of the serif font has its middle elsewhere.
    /// </summary>
    static void CentreOnCapitals(Control badge, TextBlock title)
    {
        var unlimited = Size.Infinity;
        title.Measure(unlimited);
        badge.Measure(unlimited);
        var face = new Typeface(title.FontFamily, title.FontStyle, title.FontWeight).GlyphTypeface;
        // As high as an "H": not every font says how high its capitals are.
        var capHeight = face.CharacterToGlyphMap.TryGetGlyph('H', out var glyph) && face.TryGetGlyphMetrics(glyph, out var h) ? (double)h.Height / face.Metrics.DesignEmHeight * title.FontSize : title.FontSize * 0.68;
        var top = title.TextLayout.Baseline - capHeight / 2 - badge.DesiredSize.Height / 2;
        badge.Margin = new Thickness(10, Math.Max(0, top), 0, 0);
    }

    static TextBlock Plain(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = SettingsLayout.Res("Muted") };

    static Button Link(string text, Action open)
    {
        var link = Looks.Link(text, open);
        (link.VerticalAlignment, link.HorizontalAlignment) = (VerticalAlignment.Center, HorizontalAlignment.Left);
        return link;
    }

    static void Open(string url)
    {
        try { Jotter.Linux.Opener.Open(url); }
        catch (Exception ex) { Log.Error("Opening a link failed", ex); }
    }
}
