using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Jotter.App;

/// <summary>
/// The look "Modern", taken over from the Android fork of Fabloan: chips over the list, the notes of a day as one card with the
/// beginning of the transcript, the title with a star and a menu, a rounded player. Colours, shapes and what is only there in one
/// of the looks come from the dictionaries (Themes/Classic.xaml, Themes/Modern.xaml); here is what cannot be said there.
/// </summary>
public partial class MainWindow
{
    static readonly Geometry PlusShape = Geometry.Parse("M6,0.8 V11.2 M0.8,6 H11.2");
    static readonly Geometry FileShape = Geometry.Parse("M9,1 H3 A1.5,1.5 0 0 0 1.5,2.5 V15.5 A1.5,1.5 0 0 0 3,17 H12 A1.5,1.5 0 0 0 13.5,15.5 V5.5 Z M9,1 V5.5 H13.5 M7.5,14 V8.5 M5.2,10.7 L7.5,8.4 L9.8,10.7");

    bool modern;
    (DataTemplate Entry, DataTemplate Heading)? classicList;

    void ApplyLook()
    {
        if (modern == Theme.IsModern) return;
        modern = Theme.IsModern;
        classicList ??= (NotesList.ItemTemplate, NotesList.GroupStyle[0].HeaderTemplate);

        NotesList.ItemTemplate = modern ? (DataTemplate)FindResource("CardEntry") : classicList.Value.Entry;
        if (modern) NotesList.ItemContainerStyle = (Style)FindResource("CardRow"); else NotesList.ClearValue(ItemsControl.ItemContainerStyleProperty);
        NotesList.GroupStyle[0] = new GroupStyle { HeaderTemplate = modern ? (DataTemplate)FindResource("CardHeading") : classicList.Value.Heading };
        AddAudioShape.Data = modern ? FileShape : PlusShape;
        AddAudioBtn.VerticalAlignment = modern ? VerticalAlignment.Top : VerticalAlignment.Center;
        ListHead.Margin = modern ? new Thickness(16, 6, 16, 0) : new Thickness(20, 14, 16, 6);

        RecordBtn.Style = (Style)FindResource(modern ? "RecordPill" : "GoldRoundButton");
        RecordBtn.Width = modern ? double.NaN : 60;
        RecordBtn.Height = modern ? 50 : 60;
        RecordBtn.HorizontalAlignment = modern ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        RecordBtn.Margin = modern ? new Thickness(0, 0, 24, 16) : new Thickness(0, 0, 0, 18);
        PlayBtn.Style = (Style)FindResource(modern ? "FlatGoldButton" : "GoldRoundButton");

        // The title comes first, then when the recording was made.
        Grid.SetRow(TitleRow, modern ? 0 : 1);
        Grid.SetRow(MetaRow, modern ? 1 : 0);
        TitleRow.Margin = new Thickness(0, modern ? 0 : 12, 0, 0);
        MetaRow.Margin = new Thickness(0, modern ? 6 : 0, 0, 0);

        // "Long" is there in this look only: it must not go on filtering unseen.
        if (!modern && LongChip.IsChecked == true) { LongChip.IsChecked = false; presenter.ApplyFilter(); }
        ShowAudioLine();
        UpdateNoteStar();
        FitTitle();
    }

    void ApplyLookLanguage()
    {
        AllChip.Content = Strings.Get("FilterAll");
        StarredChip.Content = Strings.Get("FilterStarred");
        StarredChip.ToolTip = Strings.Get("StarredOnly");
        LongChip.Content = Strings.Get("FilterLong");
        LongChip.ToolTip = Strings.Get("FilterLongTip");
        RecordText.Text = Strings.Get("RecordShort");
        NoteMore.ToolTip = Strings.Get("MoreActions");
        AutomationProperties.SetName(NoteMore, Strings.Get("MoreActions"));
        UpdateNoteStar();
    }

    // ---- The chips over the list. "Unread" and "Starred" are bound to the filters of the look "Classic". ----

    bool IMainView.LongOnly => LongChip.IsChecked == true;

    void AllChip_Click(object sender, RoutedEventArgs e)
    {
        UnreadFilter.IsChecked = StarFilter.IsChecked = LongChip.IsChecked = false;
        Chip_Click(sender, e);
    }

    void Chip_Click(object sender, RoutedEventArgs e)
    {
        UpdateAllChip();
        presenter.ApplyFilter(keepOpen: false);
    }

    void UpdateAllChip() => AllChip.IsChecked = !(UnreadFilter.IsChecked == true || StarFilter.IsChecked == true || LongChip.IsChecked == true);

    // ---- The open note ----

    void UpdateNoteStar()
    {
        var name = NotesList.SelectedItem as string;
        var starred = name != null && NoteRows.IsStarred(name);
        NoteStarShape.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, starred ? "Gold" : "Muted");
        if (starred) NoteStarShape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Gold"); else NoteStarShape.Fill = Brushes.Transparent;
        NoteStar.ToolTip = Strings.Get(starred ? "StarRemove" : "StarAdd");
        AutomationProperties.SetName(NoteStar, (string)NoteStar.ToolTip);
    }

    async void NoteStar_Click(object sender, RoutedEventArgs e)
    {
        if (NotesList.SelectedItem is string name) await presenter.ToggleStarAsync(name);
    }

    internal ContextMenu? OpenNoteMenu { get; private set; }

    /// <summary>What the look "Classic" has as buttons: rename, transcribe again, info, delete.</summary>
    void NoteMore_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { Style = (Style)FindResource("NoteMenu"), PlacementTarget = NoteMore, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        Add("Rename", !TitleBox.IsReadOnly, () => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, BeginRename));   // the closing menu gives the focus back first
        Add("Retranscribe", RetranscribeBtn.IsEnabled, () => Retranscribe_Click(this, e));
        Add("NoteInfo", InfoBtn.IsEnabled, () => Info_Click(this, e));
        Add("Delete", DeleteBtn.IsEnabled, () => Delete_Click(this, e));
        OpenNoteMenu = menu;
        menu.IsOpen = true;

        void Add(string key, bool enabled, Action click)
        {
            var item = new MenuItem { Header = Strings.Get(key), Style = (Style)FindResource("NoteMenuItem"), IsEnabled = enabled, Tag = key };
            item.Click += (_, _) => click();
            menu.Items.Add(item);
        }
    }

    (IReadOnlyList<AudioActionItem> Items, bool CanRestore)? audioLine;

    /// <summary>What was done and can be done with the audio: a line of text behind the date, or chips in the look "Modern".</summary>
    void ShowAudioLine()
    {
        AudioActions.Children.RemoveRange(0, AudioActions.Children.Count - 1);   // all but the restore button
        AudioChips.Children.Clear();
        AudioActions.Visibility = audioLine != null && !modern ? Visibility.Visible : Visibility.Collapsed;
        if (audioLine is not { } line) return;
        if (modern)
        {
            foreach (var item in line.Items)
                if (item.Click is { } click) AudioChips.Children.Add(Chip(item.Text, click));
                else
                {
                    var done = new TextBlock { Text = "✓ " + item.Text, FontSize = 12, Height = 28, Padding = new Thickness(0, 6, 0, 0), Margin = new Thickness(0, 0, 14, 8) };
                    done.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                    AudioChips.Children.Add(done);
                }
            if (line.CanRestore) AudioChips.Children.Add(Chip(Strings.Get("RestoreAudio"), presenter.RestoreAudio));
            return;
        }
        foreach (var item in line.Items)
        {
            var text = new System.Windows.Documents.Run(item.Text);
            var entry = new TextBlock { TextWrapping = TextWrapping.Wrap };
            AudioActions.Children.Insert(AudioActions.Children.Count - 1, entry);
            if (item.Click is not { } click) { entry.Inlines.Add(text); continue; }
            var link = new System.Windows.Documents.Hyperlink(text) { TextDecorations = null, Cursor = System.Windows.Input.Cursors.Hand };
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
            link.Click += (_, _) => click();
            entry.Inlines.Add(link);
        }
        RestoreAudio.Visibility = line.CanRestore ? Visibility.Visible : Visibility.Collapsed;
    }

    Button Chip(string text, Action click)
    {
        var chip = new Button { Content = text, Style = (Style)FindResource("ActionChip") };
        chip.Click += (_, _) => click();
        return chip;
    }
}
