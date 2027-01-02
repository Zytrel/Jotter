using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Jotter.Core;

namespace Jotter.App;

/// <summary>The menu of the settings (a plain list, or cards with icons in the look "Modern") and the choice between the looks.</summary>
public partial class SettingsSheet
{
    /// <summary>What the template of a menu card shows besides its content.</summary>
    public sealed record NavCard(string? Heading, CornerRadius Corners);

    // Drawn in a box of 24 x 24.
    static readonly Dictionary<string, string> Icons = new()
    {
        ["PageGeneral"] = "M12,3 L3,11 H5 V20 H10 V14 H14 V20 H19 V11 H21 Z",
        ["PageFiles"] = "M10,4 H4 A2,2 0 0 0 2,6 V18 A2,2 0 0 0 4,20 H20 A2,2 0 0 0 22,18 V8 A2,2 0 0 0 20,6 H12 Z",
        ["PageTuning"] = "M3,17 V19 H9 V17 Z M3,5 V7 H13 V5 Z M13,21 V19 H21 V17 H13 V15 H11 V21 Z M7,9 V11 H3 V13 H7 V15 H9 V9 Z M21,13 V11 H11 V13 Z M15,9 H17 V7 H21 V5 H17 V3 H15 Z",
        ["PageTranscription"] = "M7,18 H9 V6 H7 Z M11,22 H13 V2 H11 Z M3,14 H5 V10 H3 Z M15,18 H17 V6 H15 Z M19,10 V14 H21 V10 Z",
        ["PageOnline"] = "M19,10 A7,7 0 0 0 5.5,8.5 A6,6 0 0 0 6,20 H19 A5,5 0 0 0 19,10 Z",
        ["PageAccess"] = "F0 M12.6,10 A6,6 0 1 0 12.6,14 H16 V18 H20 V14 H22 V10 Z M7,14 A2,2 0 1 1 7.01,14 Z",
        ["PageUpdates"] = "M12,4 A8,8 0 1 0 20,12 H18 A6,6 0 1 1 12,6 V9 L17,5 L12,1 Z",
        ["PageAbout"] = "F0 M12,2 A10,10 0 1 0 12.01,2 Z M13,17 H11 V11 H13 Z M13,9 H11 V7 H13 Z",
        ["ReleaseNotes"] = "F0 M4,4 H20 V20 H4 Z M7,8 H9 V10 H7 Z M11,8 H17 V10 H11 Z M7,13 H9 V15 H7 Z M11,13 H17 V15 H11 Z",
    };

    readonly Dictionary<string, TextBlock> sublines = [];

    void ApplyModern()
    {
        Width = 790;
        Columns.ColumnDefinitions[0].Width = new GridLength(270);
        HeadText.Margin = new Thickness(24, 22, 10, 16);
        Nav.ItemContainerTheme = (ControlTheme)Resources["NavCard"]!;
        Pages.Margin = new Thickness(18, 0, 24, 18);
    }

    /// <summary>Adds a menu entry with its page; a sub-entry is indented below the one before it, a heading starts a new card.</summary>
    void AddPage(string titleKey, Control page, bool sub = false, string? heading = null)
    {
        var title = new TextBlock { Text = Strings.Get(titleKey), Margin = new Thickness(sub && !Look.IsModern ? SettingsLayout.Indent / 2 : 0, 0, 0, 0) };
        if (sub && !Look.IsModern) title.FontSize = 12;
        var item = new ListBoxItem { Tag = page };
        if (Look.IsModern) MakeCard(item, title, titleKey, heading); else item.Content = title;
        Nav.Items.Add(item);
        page.IsVisible = false;
        Pages.Children.Add(page);
    }

    void MakeCard(ListBoxItem item, TextBlock title, string key, string? heading)
    {
        title.FontSize = 13.5;
        title.FontWeight = FontWeight.SemiBold;
        var shape = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(Icons[key]), Fill = SettingsLayout.Res("Secondary") };
        var icon = new Viewbox { Width = 20, Height = 20, Margin = new Thickness(0, 0, 14, 0), Child = new Canvas { Width = 24, Height = 24, Children = { shape } } };
        var sub = new TextBlock { FontSize = 11.5, Foreground = SettingsLayout.Res("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0), IsVisible = false };
        sublines[key] = sub;
        DockPanel.SetDock(icon, Dock.Left);
        item.Content = new DockPanel { Children = { icon, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, sub } } } };
        AutomationProperties.SetName(item, title.Text);

        var above = Nav.ItemCount > 0 && heading == null ? (ListBoxItem)Nav.Items[Nav.ItemCount - 1]! : null;
        if (above?.DataContext is NavCard card) above.DataContext = card with { Corners = NoteListBox.Corners(first: card.Corners.TopLeft > 0, last: false) };
        item.DataContext = new NavCard(heading == null ? null : Strings.Get(heading), NoteListBox.Corners(first: above == null, last: true));
    }

    /// <summary>The second lines of the menu cards: the folder, and who makes the transcripts.</summary>
    void UpdateSublines()
    {
        if (!Look.IsModern || api == null) return;   // the files page is built before the menu is complete
        Say("PageFiles", SettingsForm.ShortPath(Result.Folder));
        Say("PageTranscription", api.TranscribeProvider is { } provider ? ApiProviders.Get(provider).Name : Strings.Get("WayLocal"));
        var online = api.Providers;
        Say("PageOnline", online.Count == 0 ? Strings.Get("WayOff") : string.Join(", ", online.Select(p => ApiProviders.Get(p).Name)));

        void Say(string key, string text)
        {
            if (!sublines.TryGetValue(key, out var line)) return;
            line.Text = text;
            line.IsVisible = text.Length > 0;
        }
    }

    // ---- The look ----

    readonly List<RadioButton> lookParts = [];

    /// <summary>The looks side by side in one frame.</summary>
    Border LookChoice()
    {
        var parts = new StackPanel { Orientation = Orientation.Horizontal };
        var looks = SettingsForm.Looks;
        for (var i = 0; i < looks.Length; i++)
        {
            var part = new RadioButton
            {
                Content = looks[i].Label, GroupName = "Look", Name = looks[i].Code, IsChecked = looks[i].Code == Result.Look,
                CornerRadius = new CornerRadius(i == 0 ? 9 : 0, i == looks.Length - 1 ? 9 : 0, i == looks.Length - 1 ? 9 : 0, i == 0 ? 9 : 0)
            };
            part.Theme = Looks.Named("SegmentPart");
            lookParts.Add(part);
            parts.Children.Add(part);
        }
        if (lookParts.All(p => p.IsChecked != true)) lookParts[0].IsChecked = true;   // a name from a later version
        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = parts, HorizontalAlignment = Look.IsModern ? HorizontalAlignment.Right : HorizontalAlignment.Left };
        frame.Follow(Border.BorderBrushProperty, "ChipLine");
        return frame;
    }

    string PickedLook => lookParts.First(p => p.IsChecked == true).Name!;
}
