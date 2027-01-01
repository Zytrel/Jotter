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
        // On the middle line of the first row of filters, which is 28 high in "Modern".
        AddAudioBtn.VerticalAlignment = modern ? VerticalAlignment.Top : VerticalAlignment.Center;
        AddAudioBtn.Margin = new Thickness(6, modern ? 1 : 0, 0, 0);
        AddAudioBtn.Width = AddAudioBtn.Height = modern ? 26 : 24;
        var sign = modern ? 1 : 0.92;
        AddAudioShape.LayoutTransform = new System.Windows.Media.ScaleTransform(sign, sign);
        ListHead.Margin = modern ? new Thickness(16, 6, 16, 0) : new Thickness(20, 14, 16, 6);

        RecordBtn.Style = (Style)FindResource(modern ? "RecordPill" : "RoundButton");
        RecordBtn.Width = modern ? double.NaN : 60;
        RecordBtn.Height = modern ? 50 : 60;
        RecordBtn.HorizontalAlignment = modern ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        RecordBtn.Margin = modern ? new Thickness(0, 0, 24, 16) : new Thickness(0, 0, 0, 18);
        PlayBtn.Style = RecordPauseBtn.Style = (Style)FindResource(modern ? "SquareButton" : "RoundButton");
        BackBtn.Style = ForwardBtn.Style = (Style)FindResource(modern ? "GhostButton" : "SideButton");
        RecordDiscardBtn.Style = RecordStopBtn.Style = (Style)FindResource(modern ? "RimButton" : "LargeSideButton");

        // The title comes first, then when the recording was made.
        Grid.SetRow(TitleRow, modern ? 0 : 1);
        Grid.SetRow(MetaRow, modern ? 1 : 0);
        TitleRow.Margin = new Thickness(0, modern ? 0 : 12, 0, 0);
        MetaRow.Margin = new Thickness(0, modern ? 6 : 0, 0, 0);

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
        LongFilter.ToolTip = LongChip.ToolTip = Strings.Get("FilterLongTip");
        AutomationProperties.SetName(LongFilter, Strings.Get("FilterLongTip"));
        RecordText.Text = Strings.Get("RecordShort");
        NoteMore.ToolTip = Strings.Get("MoreActions");
        AutomationProperties.SetName(NoteMore, Strings.Get("MoreActions"));
        UpdateNoteStar();
    }

    // ---- The chips over the list. They are bound to the filters of the look "Classic". ----

    bool IMainView.LongOnly => LongFilter.IsChecked == true;

    void AllChip_Click(object sender, RoutedEventArgs e)
    {
        UnreadFilter.IsChecked = StarFilter.IsChecked = LongFilter.IsChecked = false;
        Chip_Click(sender, e);
    }

    void Chip_Click(object sender, RoutedEventArgs e)
    {
        UpdateAllChip();
        presenter.ApplyFilter(keepOpen: false);
    }

    void UpdateAllChip() => AllChip.IsChecked = !(UnreadFilter.IsChecked == true || StarFilter.IsChecked == true || LongFilter.IsChecked == true);

    // ---- The open note ----

    void UpdateNoteStar()
    {
        var name = NotesList.SelectedItem as string;
        var starred = name != null && NoteRows.IsStarred(name);
        NoteStarShape.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, starred ? "Secondary" : "Muted");
        if (starred) NoteStarShape.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Secondary"); else NoteStarShape.Fill = Brushes.Transparent;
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
    /// <summary>The recording is being measured, and whether it was since the note was opened.</summary>
    bool audioExpected, audioRoomKept;
    string? audioRoomLanguage;

    /// <summary>What the line can say for each step: done or offered. The longer of the two texts sets the room.</summary>
    static readonly (string Done, string Offer)[] AudioSteps = [("Declicked", "DeclickNow"), ("Denoised", "DenoiseNow"), ("Normalized", "NormalizeNow"), ("Trimmed", "TrimNow")];

    /// <summary>Fills the unseen copies of the line and the chips that keep the room (see MainWindow.xaml).</summary>
    void FillAudioRoom()
    {
        if (audioRoomLanguage == Strings.Language) return;
        audioRoomLanguage = Strings.Language;
        AudioRoom.Children.Clear();
        AudioChipRoom.Children.Clear();
        foreach (var (done, offer) in AudioSteps)
        {
            AudioRoom.Children.Add(Either(new TextBlock { Text = Strings.Get(done), TextWrapping = TextWrapping.Wrap }, new TextBlock { Text = Strings.Get(offer), TextWrapping = TextWrapping.Wrap }));
            AudioChipRoom.Children.Add(Either(DoneChip(Strings.Get(done)), Chip(Strings.Get(offer), () => { })));
        }
        var button = new Border { Width = RestoreAudio.Width + RestoreAudio.Margin.Left, Height = RestoreAudio.Height };
        DotLine.SetJoined(button, true);
        AudioRoom.Children.Add(button);
        AudioChipRoom.Children.Add(Chip(Strings.Get("RestoreAudio"), () => { }));

        static Grid Either(UIElement a, UIElement b) => new() { Children = { a, b } };
    }

    /// <summary>What was done and can be done with the audio: a line of text behind the date, or chips in the look "Modern".</summary>
    void ShowAudioLine()
    {
        AudioActions.Children.RemoveRange(0, AudioActions.Children.Count - 1);   // all but the restore button
        AudioChips.Children.Clear();
        FillAudioRoom();
        AudioPlace.Visibility = modern ? Visibility.Collapsed : audioLine != null ? Visibility.Visible : audioExpected ? Visibility.Hidden : Visibility.Collapsed;
        AudioChipRoom.Visibility = audioRoomKept ? Visibility.Hidden : Visibility.Collapsed;
        NoteLine.InvalidateMeasure();   // hidden to visible alone would not draw its dot
        if (audioLine is not { } line) return;
        if (modern)
        {
            foreach (var item in line.Items)
                if (item.Click is { } click) AudioChips.Children.Add(Chip(item.Text, click));
                else AudioChips.Children.Add(DoneChip(item.Text));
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
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "PrimaryText");
            link.Click += (_, _) => click();
            entry.Inlines.Add(link);
        }
        RestoreAudio.Visibility = line.CanRestore ? Visibility.Visible : Visibility.Hidden;   // its place stays free
    }

    static TextBlock DoneChip(string text)
    {
        var done = new TextBlock { Text = "✓ " + text, FontSize = 12, Height = 28, Padding = new Thickness(0, 6, 0, 0), Margin = new Thickness(0, 0, 14, 8) };
        done.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return done;
    }

    Button Chip(string text, Action click)
    {
        var chip = new Button { Content = text, Style = (Style)FindResource("ActionChip") };
        chip.Click += (_, _) => click();
        return chip;
    }
}
