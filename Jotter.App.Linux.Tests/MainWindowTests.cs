using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Jotter.Linux;
using Jotter.Local;
using Jotter.Tests;
using Look = Jotter.App.Theme;

namespace Jotter.App.Tests;

/// <summary>
/// The main window as a person uses it, like the tests of the same name for Windows (Jotter.App.Tests): the real window is opened
/// on a folder of test notes and clicked, typed into and closed. What Jotter does behind the window has its own tests without a
/// window (MainPresenterTests); these make sure the window, its controls and its dialogs are really connected to it.
/// </summary>
[Collection(WindowCollection.Name)]
public class MainWindowTests(TestApp app)
{
    const string Dentist = "2026-12-03 0505 - Dentist call";
    const string Milk = "2026-12-04 1830 - Buy milk";

    static int Seconds(string? time) { var parts = time!.Split(':'); return int.Parse(parts[0]) * 60 + int.Parse(parts[1]); }

    // ---- Start, list and the open note ----

    [Fact] public void The_window_opens_and_shows_the_notes_of_the_folder() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist tomorrow."); s.Note(Milk, "And bread.");
        var w = await s.Start();
        Assert.Equal([Milk, Dentist], s.Listed());
        Assert.Equal("2", w.CountText.Text);
        Assert.EndsWith("notes", w.FolderText.Text);
        Assert.Equal(Strings.Get("Processing") + " " + Strings.Get("ProcessingOff"), w.StatusText.Text);
        Assert.False(w.AutoSwitch.IsChecked);
        Assert.True(w.EmptyPage.IsEffectivelyVisible);
        Assert.False(w.NotePage.IsEffectivelyVisible);
        Assert.False(w.ProgressStrip.IsEffectivelyVisible);
        Assert.False(w.DriveCloudHost.IsEffectivelyVisible);   // no Google Drive: no cloud
        Assert.False(w.Scrim.IsEffectivelyVisible);
        // The rows are drawn with their titles, and the three lights say what they stand for.
        Assert.Contains(Ui.Texts(s.Row(Milk)), t => t.Contains("Buy milk"));
        Assert.Contains(Ui.Texts(s.Row(Dentist)), t => t.Contains("Dentist call"));
        Assert.All(new[] { w.CpuLight, w.GpuLight, w.CloudLight }, light => Assert.False(string.IsNullOrEmpty(light.TipOf() as string)));
        Assert.Equal(Strings.Get("UnreadCount", 0), AutomationProperties.GetName(w.UnreadFilter));
    });

    [Fact] public void Without_a_folder_the_window_says_what_to_do() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Folder = "";
        var w = await s.Start();
        Assert.Empty(w.NotesList.Items);
        Assert.Equal(Strings.Get("FolderNone"), w.FolderText.Text);
        Assert.Equal(Strings.Get("FolderNotSet"), w.StatusText.Text);
    });

    [Fact] public void Choosing_a_note_shows_title_transcript_length_and_waveform() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist tomorrow."); s.Note(Milk, "Only the text is left.", audio: false);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        Assert.True(w.NotePage.IsEffectivelyVisible);
        Assert.False(w.EmptyPage.IsEffectivelyVisible);
        Assert.Equal("Dentist call", w.TitleBox.Text);
        Assert.Equal("Call the dentist tomorrow.", w.TranscriptBox.Text);
        Assert.False(w.TranscriptBox.IsReadOnly);
        Assert.StartsWith("2026-12-03  ·  05:05", w.MetaText.Text);
        Assert.True(w.PlayBtn.IsEffectivelyEnabled && w.BackBtn.IsEffectivelyEnabled && w.ForwardBtn.IsEffectivelyEnabled && w.SpeedBtn.IsEffectivelyEnabled);
        Assert.True(w.DeleteBtn.IsEffectivelyEnabled && w.InfoBtn.IsEffectivelyEnabled && w.RetranscribeBtn.IsEffectivelyEnabled);
        await Ui.Until(() => w.TotalText.Text == "0:12", "the length of the recording is shown");
        Assert.EndsWith("0:12", w.MetaText.Text);
        await Ui.Until(() => w.Wave.Peaks != null, "the waveform is measured");

        // A transcript without its recording can be read, not played.
        w.NotesList.SelectedItem = Milk;
        Assert.Equal("Only the text is left.", w.TranscriptBox.Text);
        Assert.Equal(Strings.Get("TranscriptOnly"), w.MetaText.Text);
        Assert.False(w.PlayBtn.IsEffectivelyEnabled || w.BackBtn.IsEffectivelyEnabled || w.SpeedBtn.IsEffectivelyEnabled);
        Assert.True(w.RetranscribeBtn.IsEffectivelyEnabled);
    });

    [Fact] public void Save_changes_saves_an_edited_transcript_and_another_note_asks_first() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentis."); s.Note(Milk, "Buy milk.");
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        Assert.False(w.TranscriptSaveBtn.IsEffectivelyVisible);   // showing a transcript is no edit
        w.TranscriptBox.Text = "Call the dentist.";
        Assert.True(w.TranscriptSaveBtn.IsEffectivelyVisible);
        Assert.Equal(Strings.Get("SaveChanges"), w.TranscriptSaveBtn.Content);
        Assert.False(w.TitleSaveBtn.IsEffectivelyVisible);
        Assert.Equal("Call the dentis.", s.Text(Dentist));   // not with every key, and not by itself

        // Another note: the question comes first, and "Keep editing" stays on this one.
        var asked = "";
        var keep = Ui.Expect<JotterMessage>(d => { asked = string.Join(" ", Ui.Texts(d)); Ui.Click(Ui.ButtonWith(d, Strings.Get("KeepEditing"))); });
        w.NotesList.SelectedItem = Milk;
        await keep.Done();
        Assert.Contains(Strings.Get("DiscardTranscript"), asked);
        Assert.Equal(Dentist, w.NotesList.SelectedItem);
        Assert.Equal("Call the dentist.", w.TranscriptBox.Text);
        Assert.Equal("Call the dentis.", s.Text(Dentist));

        Ui.Click(w.TranscriptSaveBtn);
        Assert.Equal("Call the dentist.", s.Text(Dentist));
        Assert.False(w.TranscriptSaveBtn.IsEffectivelyVisible);
        w.NotesList.SelectedItem = Milk;   // nothing open any more: no question
        await Ui.Until(() => w.TranscriptBox.Text == "Buy milk.", "the other note shows");
        Assert.Equal("Buy milk.", s.Text(Milk));

        // "Discard" goes on to the other note and leaves the file as it was.
        w.TranscriptBox.Text = "Buy oat milk.";
        var discard = Ui.Expect<JotterMessage>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("DiscardChanges"))));
        w.NotesList.SelectedItem = Dentist;
        await discard.Done();
        await Ui.Until(() => Equals(w.NotesList.SelectedItem, Dentist) && w.TranscriptBox.Text == "Call the dentist.", "the note chosen before the question shows");
        Assert.Equal("Buy milk.", s.Text(Milk));
        Assert.False(w.TranscriptSaveBtn.IsEffectivelyVisible);
    });

    [Fact] public void A_click_on_a_correction_keeps_it_and_removes_the_mark() => app.Run(async () =>
    {
        using var s = new Session(app);
        const string text = "Heute beim Zahnarzt anrufen und den Termin verschieben, weil die Vormittage wegen der Montagsrunde („Montagsrunte“?) voll sind. Vorher noch mit Frau („Kowalke“?) sprechen.";
        s.Note(Dentist, text); s.Note(Milk, "Nothing marked.");
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.Marks.PointOf(1) != null, "the marked passages are underlined");
        Assert.Equal(["Montagsrunde", "Kowalke"], w.Marks.Passages.Select(p => p.Keep));

        // Looked at in both themes, with the mouse on the first passage.
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        var first = w.Marks.PointOf(0)!.Value;
        foreach (var theme in new[] { "light", "dark" })
        {
            Theme.Apply(theme);
            w.Marks.Hover(first);
            Assert.Equal(0, w.Marks.Hovered);
            await Ui.Settle();
            Ui.Shot(w, Path.Combine(shots, $"transcript-marks-{theme}.png"));
        }

        // Beside a passage nothing happens, and neither when the mouse was dragged.
        w.Marks.Press(new Point(2, 2), true); w.Marks.Release(new Point(2, 2));
        w.Marks.Press(first, true); w.Marks.Release(new Point(first.X + 30, first.Y));
        Assert.Equal(text, w.TranscriptBox.Text);
        Assert.False(w.TranscriptSaveBtn.IsEffectivelyVisible);

        w.Marks.Press(first, true); w.Marks.Release(first);
        Assert.Equal(text.Replace(" („Montagsrunte“?)", ""), w.TranscriptBox.Text);
        Assert.True(w.TranscriptSaveBtn.IsEffectivelyVisible);   // an edit like typing: saved by the button only
        Assert.Equal(text, s.Text(Dentist));
        Assert.Equal(-1, w.Marks.Hovered);

        // The other passage was not corrected: the heard word stays. Undo brings the mark back.
        await Ui.Until(() => w.Marks.Passages.Count == 1 && w.Marks.PointOf(0) != null, "the lines follow the text");
        var second = w.Marks.PointOf(0)!.Value;
        w.Marks.Press(second, true); w.Marks.Release(second);
        Assert.EndsWith("mit Frau Kowalke sprechen.", w.TranscriptBox.Text);
        Assert.Null(w.Marks.PointOf(0));
        w.TranscriptBox.Undo();
        Assert.EndsWith("mit Frau („Kowalke“?) sprechen.", w.TranscriptBox.Text);

        // Not while the transcript cannot be edited.
        await Ui.Until(() => w.Marks.PointOf(0) != null, "the line is back");
        w.TranscriptBox.IsReadOnly = true;
        second = w.Marks.PointOf(0)!.Value;
        w.Marks.Press(second, true); w.Marks.Release(second);
        Assert.Single(w.Marks.Passages);
        w.TranscriptBox.IsReadOnly = false;

        Ui.Click(w.TranscriptSaveBtn);
        Assert.Equal(text.Replace(" („Montagsrunte“?)", ""), s.Text(Dentist));
        w.NotesList.SelectedItem = Milk;
        await Ui.Until(() => w.TranscriptBox.Text == "Nothing marked.", "the other note shows");
        Assert.Empty(w.Marks.Passages);
        Assert.Null(w.Marks.PointOf(0));
    });

    [Fact] public void Marked_passages_are_only_measured_again_when_they_move() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Heute beim Zahnarzt anrufen wegen der Montagsrunde („Montagsrunte“?). Vorher noch mit Frau („Kowalke“?) sprechen.");
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.Marks.PointOf(1) != null, "the marked passages are underlined");
        await Ui.Settle();

        // A playing recording moves its waveform with every frame, and each time the window is laid out: the lines stay as they are.
        var (walks, passes, first) = (w.Marks.Walks, 0, w.Marks.PointOf(0)!.Value);
        EventHandler count = (_, _) => passes++;
        w.TranscriptBox.LayoutUpdated += count;
        for (var i = 1; i <= 20; i++) { w.Wave.Progress = i / 40.0; w.UpdateLayout(); }
        w.TranscriptBox.LayoutUpdated -= count;
        Assert.True(passes >= 20, $"Only {passes} layout passes");
        Assert.Equal(walks, w.Marks.Walks);
        Assert.Equal(first, w.Marks.PointOf(0)!.Value);

        // Larger letters push the passages along: the lines follow.
        w.TranscriptBox.FontSize += 4;
        await Ui.Until(() => w.Marks.Walks > walks && w.Marks.PointOf(0) is { } moved && moved != first, "the lines follow the larger letters");
    });

    [Fact] public void The_lines_under_marked_passages_fit_their_letters_also_across_line_ends() => app.Run(async () =>
    {
        using var s = new Session(app);
        const string sentence = "Dann haben wir über die Planung für das nächste Quartal gesprochen, und Herr Kowalke („Kowalge“?) meinte, dass die Zahlen aus der Montagsrunde („Montagsrunte“?) noch nicht stimmen. ";
        s.Note(Dentist, string.Concat(Enumerable.Repeat(sentence, 4)).TrimEnd());
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.Marks.Passages.Count == 8 && w.Marks.PointOf(0) != null, "the marked note shows");
        var box = w.TranscriptBox;

        // What asking for the place of every single letter gives: on each line of a passage, one line from its first to its last letter there.
        List<(int Passage, Rect Area)> ByLetter()
        {
            var lines = new List<(int, Rect)>();
            var text = box.Text!;
            for (var i = 0; i < w.Marks.Passages.Count; i++)
            {
                var p = w.Marks.Passages[i];
                if (TextLines.Of(box, p.Start, p.End) is [var start, ..] && start.Top > box.Bounds.Height) break;   // out of sight, like all after it
                Rect? line = null;
                for (var c = p.Start; c < p.End; c++)
                {
                    if (char.IsWhiteSpace(text[c])) continue;
                    var letter = TextLines.Of(box, c, c + 1).Single();
                    if (line is { } on && Math.Abs(on.Y - letter.Y) < 1) line = on.Union(letter);
                    else { if (line is { } full) lines.Add((i, full)); line = letter; }
                }
                if (line is { } end) lines.Add((i, end));
            }
            return lines;
        }
        static string Show(IEnumerable<(int Passage, Rect Area)> lines) => string.Join(" | ", lines.Select(l => $"{l.Passage}: {l.Area.X:0.#},{l.Area.Y:0.#} {l.Area.Width:0.#}x{l.Area.Height:0.#}"));
        bool Fits()
        {
            var (drawn, letters) = (w.Marks.Lines.ToList(), ByLetter());
            return drawn.Count == letters.Count && drawn.Zip(letters).All(x => x.First.Passage == x.Second.Passage
                && Math.Abs(x.First.Area.X - x.Second.Area.X) < 0.01 && Math.Abs(x.First.Area.Y - x.Second.Area.Y) < 0.01
                && Math.Abs(x.First.Area.Width - x.Second.Area.Width) < 0.01 && Math.Abs(x.First.Area.Height - x.Second.Area.Height) < 0.01);
        }

        // In narrower windows the passages wrap at other places, some of them twice.
        var wrapped = 0;
        foreach (var width in new[] { w.Width, 1000, 900, 820 })
        {
            w.Width = width;
            await Ui.Settle();
            try { await Ui.Until(Fits, "the lines fit the letters", seconds: 5); }
            catch (TimeoutException) { Assert.Fail($"Window {width} wide, box {box.Bounds.Width:0}: drawn {Show(w.Marks.Lines)}; by letter {Show(ByLetter())}"); }
            wrapped = Math.Max(wrapped, w.Marks.Lines.GroupBy(l => l.Passage).Max(g => g.Count()));
        }
        Assert.True(wrapped >= 2, "No passage wrapped: this test checked nothing");
    });

    [Fact] public void A_transcript_held_by_another_program_does_not_end_the_app() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist.");
        var w = await s.Start();
        using (new FileStream(Path.Combine(s.Folder, Dentist + ".txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            w.NotesList.SelectedItem = Dentist;
            Assert.Equal(Dentist, w.NotesList.SelectedItem);
            Assert.Equal("", w.TranscriptBox.Text);
            Assert.True(w.TranscriptBox.IsReadOnly);   // typing would replace the text that is in the file
            Assert.Equal(Strings.Get("TranscriptReadFailed"), w.StatusText.Text);
        }
        Ui.Click(w.DriveRefresh);   // the next look at the folder
        await Ui.Until(() => w.TranscriptBox.Text == "Call the dentist.", "the transcript shows once it can be read");
        Assert.False(w.TranscriptBox.IsReadOnly);
        Assert.Equal("Call the dentist.", s.Text(Dentist));
    });

    [Fact] public void An_empty_list_says_Working_while_lengths_are_read() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Milk);
        var w = await s.Start();
        ((IMainView)w).ShowListHeader(0, false, true);
        Assert.False(w.NoResults.IsEffectivelyVisible);   // a quick read shows nothing in between
        await Ui.Until(() => w.NoResults.IsEffectivelyVisible, "\"Working\" shows after a moment");
        Assert.Equal(Strings.Get("ListReading"), w.NoResults.Text);
        ((IMainView)w).ShowListHeader(0, true, false);
        Assert.Equal((true, Strings.Get("NoNotesFound")), (w.NoResults.IsEffectivelyVisible, w.NoResults.Text));
        ((IMainView)w).ShowListHeader(0, false, false);
        Assert.False(w.NoResults.IsEffectivelyVisible);
    });

    [Fact] public void The_search_box_filters_the_list() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Ask about the appointment."); s.Note(Milk, "And bread.");
        var w = await s.Start();
        Assert.True(w.SearchHint.IsEffectivelyVisible);
        w.SearchBox.Text = "BREAD";
        Assert.False(w.SearchHint.IsEffectivelyVisible);
        await Ui.Until(() => s.Listed().SequenceEqual([Milk]), "the list shows what the search finds");
        w.SearchBox.Text = "nothing like it";
        await Ui.Until(() => w.NoResults.IsEffectivelyVisible, "\"nothing found\" shows");
        Assert.Empty(s.Listed());
        Ui.Click(w.SearchClearBtn);
        Assert.Equal("", w.SearchBox.Text);
        await Ui.Until(() => s.Listed().SequenceEqual([Milk, Dentist]), "the whole list is back");
        Assert.False(w.NoResults.IsEffectivelyVisible);
        // Esc empties the box as well.
        w.SearchBox.Text = "dentist";
        Ui.Press(w.SearchBox, Key.Escape);
        Assert.Equal("", w.SearchBox.Text);
    });

    [Fact] public void A_note_that_arrives_later_is_unread_until_it_is_opened() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        Assert.Equal(Strings.Get("UnreadCount", 0), AutomationProperties.GetName(w.UnreadFilter));   // what is there at the first look is not new
        s.Note(Milk);
        Ui.Click(w.DriveRefresh);
        await Ui.Until(() => s.Listed().SequenceEqual([Milk, Dentist]), "the new note is listed");
        await Ui.Until(() => Equals(AutomationProperties.GetName(w.UnreadFilter), Strings.Get("UnreadCount", 1)), "the new note counts as unread");
        Ui.Click(w.UnreadFilter);
        Assert.True(w.UnreadFilter.IsChecked);
        Assert.Equal([Milk], s.Listed());
        w.NotesList.SelectedItem = Milk;
        Assert.Equal(Strings.Get("UnreadCount", 0), AutomationProperties.GetName(w.UnreadFilter));
    });

    // ---- Stars, deleting, renaming ----

    [Fact] public void A_star_click_redraws_the_entries_in_place() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        await s.Start();
        var rows = (s.Row(Dentist), s.Row(Milk));
        var star = s.Star(Dentist);
        Assert.False(Ui.Seen(star));   // no star, no mouse over the entry
        Ui.Click(star, mustBeVisible: false);
        await Ui.Until(() => NoteRows.IsStarred(Dentist), "the star is set");
        await Ui.Until(() => Ui.Seen(star), "the star shows");
        // The same entries as before: building the list anew made it jerk.
        Assert.Same(rows.Item1, s.Row(Dentist));
        Assert.Same(rows.Item2, s.Row(Milk));
        Assert.Same(star, s.Star(Dentist));
    });

    [Fact] public void The_star_behind_unread_shows_starred_notes_only() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        Assert.Equal(Strings.Get("StarredOnly"), w.StarFilter.TipOf());
        Assert.True(w.UnreadFilter.TranslatePoint(new Point(), w)!.Value.X < w.StarFilter.TranslatePoint(new Point(), w)!.Value.X);
        Ui.Click(s.Star(Dentist), mustBeVisible: false);
        await Ui.Until(() => NoteRows.IsStarred(Dentist), "the star is set");
        Ui.Click(w.StarFilter);
        Assert.True(w.StarFilter.IsChecked);
        Assert.Equal([Dentist], s.Listed());
        Ui.Click(w.StarFilter);
        Assert.Equal([Milk, Dentist], s.Listed());
    });

    [Fact] public void The_long_filter_behind_the_star_shows_long_notes_only() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        Assert.Equal(Strings.Get("FilterLongTip"), w.LongFilter.TipOf());
        double Left(Control e) => e.TranslatePoint(new Point(), w)!.Value.X;
        Assert.True(Left(w.StarFilter) < Left(w.LongFilter) && Left(w.LongFilter) < Left(w.AddAudioBtn));
        await Ui.Until(() => NoteRows.Durations.ContainsKey(Dentist) && NoteRows.Durations.ContainsKey(Milk), "the lengths are read");
        NoteRows.Durations[Dentist] = TimeSpan.FromMinutes(2);
        Ui.Click(w.LongFilter);
        Assert.True(w.LongFilter.IsChecked);
        Assert.Equal([Dentist], s.Listed());
        // Together with the star: both have to be true.
        Ui.Click(w.StarFilter);
        Assert.Empty(s.Listed());
        Ui.Click(w.StarFilter);
        // It is the same filter as the chip of the look "Modern".
        Assert.True(w.LongChip.IsChecked);
        Ui.Click(w.LongFilter);
        Assert.Equal([Milk, Dentist], s.Listed());
    });

    [Fact] public void The_head_of_the_list_cuts_nothing_off() => app.Run(async () =>
    {
        foreach (var (theme, language) in new[] { ("dark", "de"), ("light", "en") })
        {
            using var s = new Session(app);
            (s.Settings.Theme, s.Settings.UiLanguage) = (theme, language);
            Theme.Apply(theme); Strings.Language = language;
            s.Note(Dentist); s.Note(Milk);
            var w = await s.Start();
            foreach (var unread in new[] { 3, 128 })
                foreach (var width in new[] { 260.0, 340, 460 })
                {
                    w.ListColumn.Width = new GridLength(width);
                    ((IMainView)w).ShowListHeader(unread, false, false);
                    w.UpdateLayout();
                    var parts = new Control[] { w.ListHeader, w.CountText, w.UnreadFilter, w.StarFilter, w.LongFilter, w.AddAudioBtn }.Where(e => e.IsEffectivelyVisible).ToList();
                    for (var i = 0; i < parts.Count; i++)
                    {
                        var left = parts[i].TranslatePoint(new Point(), w.ListHead)!.Value.X;
                        var end = i + 1 < parts.Count ? parts[i + 1].TranslatePoint(new Point(), w.ListHead)!.Value.X : w.ListHead.Bounds.Width;
                        Assert.True(left >= 0 && left + parts[i].Bounds.Width <= end + 0.5, $"{parts[i].Name} at {width}, {unread} unread, {language}");
                    }
                    // Neither text is cut: each has the width it asks for without a limit.
                    foreach (var text in new[] { w.ListHeader, w.UnreadText }.Where(t => t.IsEffectivelyVisible))
                    {
                        var free = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                        free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        Assert.True(text.Bounds.Width >= free.DesiredSize.Width - 0.5, $"\"{text.Text}\" at {width}, {language}");
                    }
                    Assert.Equal(width > 260, w.ListHeader.IsEffectivelyVisible);
                    if (width == 460) Assert.Equal(Strings.Get("UnreadCount", unread), w.UnreadText.Text);
                    if (width == 340) Assert.Equal(unread.ToString(), w.UnreadText.Text);
                    if (unread == 3) Picture(w, $"list-head-{theme}-{width}");
                }
        }
    });

    [Fact] public void A_star_protects_a_note_from_deleting() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        Ui.Click(s.Star(Dentist), mustBeVisible: false);   // the star of the row
        await Ui.Until(() => NoteRows.IsStarred(Dentist), "the star is set");
        w.NotesList.SelectedItem = Dentist;
        var said = "";
        var told = Ui.Expect<JotterMessage>(d => { said = string.Join(" ", Ui.Texts(d)); Ui.Click(Ui.ButtonWith(d, Strings.Get("Ok"))); });
        Ui.Click(w.DeleteBtn);   // the bin above the note
        await told.Done();
        Assert.Contains(Strings.Get("StarredDelete"), said);
        Assert.Equal(2, s.Files().Length);

        Ui.Click(s.Star(Dentist), mustBeVisible: false);
        await Ui.Until(() => !NoteRows.IsStarred(Dentist), "the star is gone");
        var asked = Ui.Expect<ConfirmWindow>(d => Ui.Click(Ui.All<Button>(d).First(b => b.IsDefault)));
        Ui.Click(w.DeleteBtn);   // the bin above the note
        await asked.Done();
        await Ui.Until(() => s.Files().Length == 0, "the note is removed");
        Assert.Contains(Dentist + ".wav", app.Trash.Removed);   // into the trash, not deleted for good
        Assert.Empty(s.Listed());
        Assert.True(w.EmptyPage.IsEffectivelyVisible);
    });

    [Fact] public void The_bin_of_a_list_entry_deletes_that_note_and_leaves_the_open_one() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        var bin = s.Bin(Milk);
        // Without the mouse over the entry it is not drawn, but it keeps its room: the title must not move when it shows up.
        Assert.False(Ui.Seen(bin));
        Assert.Equal(Strings.Get("Delete"), bin.TipOf());
        Assert.True(RowBin.GetRoomOpen(bin));
        // The star comes first, the bin after it.
        Assert.True(s.Star(Milk).TranslatePoint(new Point(), w)!.Value.X < bin.TranslatePoint(new Point(), w)!.Value.X);
        var asked = "";
        var question = Ui.Expect<ConfirmWindow>(d => { asked = string.Join(" ", Ui.Texts(d)); Ui.Click(Ui.All<Button>(d).First(b => b.IsDefault)); });
        Ui.Click(bin, mustBeVisible: false);
        await question.Done();
        Assert.Contains(Milk, asked);
        await Ui.Until(() => s.Files().Length == 2, "the note of that entry is removed");
        Assert.Contains(Milk + ".wav", app.Trash.Removed);
        Assert.Equal([Dentist], s.Listed());
        Assert.Equal(Dentist, w.NotesList.SelectedItem);
        Assert.False(w.EmptyPage.IsEffectivelyVisible);

        // A star keeps the bin away, and a click that still arrives is answered with a hint.
        Ui.Click(s.Star(Dentist), mustBeVisible: false);
        await Ui.Until(() => NoteRows.IsStarred(Dentist), "the star is set");
        // Its room closes too, so the star sits at the right edge of the entry.
        await Ui.Until(() => !RowBin.GetRoomOpen(s.Bin(Dentist)), "the room of the bin closes");
        Assert.False(Ui.Seen(s.Bin(Dentist)));
        var told = Ui.Expect<JotterMessage>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("Ok"))));
        Ui.Click(s.Bin(Dentist), mustBeVisible: false);
        await told.Done();
        Assert.Equal(2, s.Files().Length);
    });

    [Fact] public void Deleting_leaves_the_other_entries_and_the_open_note_alone() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.ConfirmDelete = false;
        var today = DateTime.Today.ToString("yyyy-MM-dd");
        var alone = s.Note(today + " 0905 - Alone under its heading");
        var notes = Enumerable.Range(10, 40).Select(i => s.Note($"2025-03-04 11{i} - Note {i}")).Reverse().ToArray();   // as listed: newest first
        var w = await s.Start();
        Assert.Equal([alone, .. notes], s.Listed());
        string[] Headings() => w.NotesList.Rows.OrderBy(w.NotesList.IndexFromContainer).Select(NoteListBox.GetHeading).OfType<string>().ToArray();
        Assert.Equal(2, Headings().Length);
        w.NotesList.SelectedItem = notes[2];
        await Ui.Settle();
        var chosen = 0;
        w.NotesList.SelectionChanged += (_, _) => chosen++;

        // The only note of its heading, with another note open: the heading goes, everything else is the same as before.
        var rows = (s.Row(notes[0]), s.Row(notes[2]));
        Ui.Click(s.Bin(alone), mustBeVisible: false);
        await Ui.Until(() => s.Listed().Length == 40, "the note is gone from the list");
        await Ui.Settle();
        Assert.Single(Headings());
        Assert.Same(rows.Item1, s.Row(notes[0]));   // building the list anew made it flicker
        Assert.Same(rows.Item2, s.Row(notes[2]));
        Assert.True(rows.Item2.IsSelected);
        Assert.Equal(0, chosen);   // the open note was not closed and opened again

        // The open note itself, further down in the list: the entries above stay where they are, the ones below move up.
        var scroller = Ui.All<ScrollViewer>(w.NotesList).First();
        w.NotesList.SelectedItem = notes[20];
        w.NotesList.ScrollIntoView(notes[20]);
        await Ui.Settle();
        double Top(string name) => s.Row(name).TranslatePoint(new Point(), w.NotesList)!.Value.Y;
        var (offset, above, own) = (scroller.Offset.Y, Top(notes[19]), Top(notes[20]));
        Assert.True(offset > 0);
        var before = (s.Row(notes[19]), s.Row(notes[18]));
        Ui.Click(w.DeleteBtn);
        await Ui.Until(() => s.Listed().Length == 39, "the open note is gone from the list");
        await Ui.Settle();
        Assert.Same(before.Item1, s.Row(notes[19]));
        Assert.Same(before.Item2, s.Row(notes[18]));
        Assert.Equal(offset, scroller.Offset.Y, 1.0);
        Assert.Equal(above, Top(notes[19]), 1.0);
        Assert.Equal(own, Top(notes[21]), 1.0);
        Assert.Null(w.NotesList.SelectedItem);
        Assert.True(w.EmptyPage.IsEffectivelyVisible);

        // A new note goes in at its place, under a heading of its own again.
        var late = s.Note(today + " 0910 - Late");
        Ui.Click(w.DriveRefresh);
        await Ui.Until(() => s.Listed().Length == 40, "the new note is listed");
        Assert.Equal([late, .. notes.Where(n => n != notes[20])], s.Listed());
        Assert.Same(before.Item1, s.Row(notes[19]));
        scroller.ScrollToHome();   // the headings are drawn by the entries on screen
        await Ui.Settle();
        Assert.Equal(2, Headings().Length);
        Assert.Equal(Strings.Get("GroupToday"), Headings()[0], ignoreCase: true);
    });

    [Fact] public void A_deleted_note_can_be_brought_back_with_Undo() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.ConfirmDelete = false;
        s.Note(Dentist, "Call the dentist."); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Settle();
        Ui.Click(w.DeleteBtn);
        await Ui.Until(() => s.Listed().Length == 1, "the note is gone from the list");
        Assert.True(w.MessageBar.IsEffectivelyVisible);
        Assert.Equal(Strings.Get("NoteDeleted", "Dentist call"), w.BarText.Text);
        await Ui.Settle();
        Picture(w, "undo");
        // The bar stands above the record button, not over it.
        Assert.True(w.MessageBar.TranslatePoint(new Point(0, w.MessageBar.Bounds.Height), w)!.Value.Y <= w.RecordBtn.TranslatePoint(new Point(), w)!.Value.Y);
        Ui.Click(w.BarUndo);
        await Ui.Until(() => s.Listed().Length == 2, "the note is back");
        Assert.Equal(Dentist, w.NotesList.SelectedItem);
        Assert.Equal("Call the dentist.", w.TranscriptBox.Text);
        Assert.False(w.MessageBar.IsEffectivelyVisible);
        Assert.Equal(4, s.Files().Length);
    });

    [Fact] public void Files_dropped_on_the_window_become_notes() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        var outside = Path.Combine(Directory.CreateDirectory(Path.Combine(s.Data, "elsewhere")).FullName, "Interview.wav");
        Wav.Write(outside, 3);
        // Through the text box in the middle: it must not take the files for text.
        Assert.True(await Ui.Drop(w.TranscriptBox, outside));
        await Ui.Until(() => s.Listed().Length == 2, "the file is listed");
        await Ui.Until(() => ((string?)w.NotesList.SelectedItem)?.EndsWith(" - Interview") == true, "its note is open");
        Assert.Equal(Strings.Get("AudioAddedOne"), w.BarText.Text);
        Assert.True(File.Exists(outside));
    });

    [Fact] public void The_first_start_asks_on_one_page() => app.Run(async () =>
    {
        using var s = new Session(app);
        (s.Settings.Folder, s.Settings.AlphaNoticeShown) = ("", false);
        var texts = "";
        var welcome = Ui.Expect<WelcomeWindow>(d =>
        {
            d.UpdateLayout();
            Picture(d, "welcome");
            texts = string.Join(" ", Ui.Texts(d));
            Ui.All<RadioButton>(d).Single(r => (TranscribeWay)r.Tag! == TranscribeWay.Off).IsChecked = true;
            Ui.Click(Ui.ButtonWith(d, Strings.Get("WelcomeStart")));
        });
        var w = await s.Start();
        await welcome.Done();
        await Ui.Settle();
        var folder = Path.Combine(s.Data, "Jotter");
        Assert.Contains(folder, texts);
        Assert.True(Directory.Exists(folder));
        Assert.Equal((folder, false, true), (s.Saved().Folder, s.Saved().AutoTranscribe, s.Saved().AlphaNoticeShown));
        Assert.EndsWith("Jotter", w.FolderText.Text);   // a long path is cut at its front
    });

    [Fact] public void The_passage_that_is_heard_is_marked_behind_the_text() => app.Run(async () =>
    {
        using var s = new Session(app);
        var sentences = Enumerable.Range(1, 60).Select(i => $"This is sentence number {i} of a long note.").ToArray();
        s.Note(Dentist, string.Join(" ", sentences));
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Settle();
        IMainView view = w;
        var text = w.TranscriptBox.Text!;
        TextPassage Passage(int i) { var at = text.IndexOf(sentences[i], StringComparison.Ordinal); return new(at, at + sentences[i].Length); }
        view.ShowHeard(Passage(0));
        await Ui.Settle();
        Assert.NotEmpty(w.Heard.Lines);
        Picture(w, "heard");
        Assert.Equal(0, Ui.Scroller(w.TranscriptBox).Offset.Y);
        view.ShowHeard(Passage(59));   // out of sight: the text goes along
        await Ui.Until(() => Ui.Scroller(w.TranscriptBox).Offset.Y > 0, "the text scrolls to the passage");
        view.ShowHeard(null);
        Assert.Empty(w.Heard.Lines);
    });

    /// <summary>For a look without a Linux PC at hand: see "Keep the window pictures" in build.yml.</summary>
    void Picture(Window w, string name)
    {
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        Ui.Shot(w, Path.Combine(shots, name + ".png"));
    }

    /// <summary>The look is chosen in the settings; the window changes at once and back again.</summary>
    [Fact] public void The_look_Modern_is_chosen_in_the_settings_and_back() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist and ask for Friday."); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Settle();
        Assert.False(w.Chips.IsEffectivelyVisible);
        Assert.True(w.DeleteBtn.IsEffectivelyVisible);
        async Task Choose(string look)
        {
            var opened = Ui.Expect<SettingsSheet>(d =>
            {
                for (var i = 0; i < d.Nav.Items.Count; i++) { d.ShowPage(i); d.UpdateLayout(); }
                Ui.All<RadioButton>(d).Single(r => r.Name == look).IsChecked = true;
                Ui.Click(d.OkBtn);
            });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
            await Ui.Settle();
            Assert.Equal(look, s.Saved().Look);
            Assert.Equal(Dentist, w.NotesList.SelectedItem);
        }
        await Choose("modern");
        Assert.True(Look.IsModern);
        Assert.True(w.Chips.IsEffectivelyVisible);
        Assert.False(w.DeleteBtn.IsEffectivelyVisible);
        await Ui.Until(() => Ui.Texts(s.Row(Dentist)).Contains("Call the dentist and ask for Friday."), "the entry shows how the transcript begins");
        Assert.True(w.TitleRow.TranslatePoint(new Point(), w)!.Value.Y < w.MetaRow.TranslatePoint(new Point(), w)!.Value.Y, "the title stands over the date");
        await Choose("classic");
        Assert.False(Look.IsModern);
        Assert.False(w.Chips.IsEffectivelyVisible);
        Assert.Equal(60, w.RecordBtn.Bounds.Width);
        Assert.DoesNotContain("Call the dentist and ask for Friday.", Ui.Texts(s.Row(Dentist)));
        Assert.True(w.TitleRow.TranslatePoint(new Point(), w)!.Value.Y > w.MetaRow.TranslatePoint(new Point(), w)!.Value.Y);
    });

    /// <summary>
    /// "Classic" has the round buttons of the watch beside the big gold one, "Modern" keeps its own. The disc of the button that
    /// adds audio files is in both.
    /// </summary>
    [Fact] public void The_round_buttons_of_the_watch_are_in_the_look_Classic_only() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist and ask for Friday."); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        static bool Round(Button b) => Ui.Part(b, "Disc") is Avalonia.Controls.Shapes.Ellipse { Fill: ILinearGradientBrush };
        foreach (var (look, theme) in new[] { ("classic", "dark"), ("modern", "dark"), ("modern", "light"), ("classic", "light") })
        {
            ((IMainView)w).ApplyTheme(theme, look);
            await Ui.Settle();
            Assert.True(Round(w.AddAudioBtn));
            // A little less high than the filters beside it, on their middle line.
            Control filter = look == "classic" ? w.LongFilter : Ui.Part(w.AllChip, "B")!;
            double Middle(Control e) => e.TranslatePoint(new Point(0, e.Bounds.Height / 2), w)!.Value.Y;
            Assert.Equal(filter.Bounds.Height - 2, w.AddAudioBtn.Bounds.Height, 1);
            Assert.Equal(Middle(filter), Middle(w.AddAudioBtn), 1);
            foreach (var b in new[] { w.BackBtn, w.ForwardBtn }) Assert.Equal(look == "classic", Round(b));
            Picture(w, $"round-buttons-{look}-{theme}");
            Ui.Click(w.RecordBtn);
            await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
            s.Platform.Recorder.Speak(2);
            w.UpdateLayout();
            // The gold ones too: a disc in "Classic", a square with round corners in "Modern".
            foreach (var b in new[] { w.PlayBtn, w.RecordPauseBtn }) Assert.Equal(look == "classic", Ui.Part(b, "E") is Avalonia.Controls.Shapes.Ellipse);
            foreach (var b in new[] { w.RecordDiscardBtn, w.RecordStopBtn })
            {
                Assert.Equal(look == "classic", Round(b));
                Assert.Equal((56, 56), (b.Bounds.Width, b.Bounds.Height));
            }
            Picture(w, $"round-buttons-{look}-{theme}-recording");
            var question = Ui.Expect<ConfirmWindow>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("DiscardChanges"))));
            Ui.Click(w.RecordDiscardBtn);
            await question.Done();
            await Ui.Until(() => !w.RecordPage.IsEffectivelyVisible, "the page is gone");
        }
    });

    [Fact] public void The_chips_of_the_look_Modern_filter_the_list() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Look = "modern";
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Milk;
        await Ui.Settle();
        // The star of the open note, and the chip that shows only those.
        Ui.Click(w.NoteStar);
        await Ui.Until(() => NoteRows.IsStarred(Milk), "the star is set");
        Assert.Equal(Strings.Get("StarRemove"), w.NoteStar.TipOf());
        Assert.True(w.AllChip.IsChecked);
        Ui.Click(w.StarredChip);
        Assert.Equal([Milk], s.Listed());
        Assert.False(w.AllChip.IsChecked);
        NoteRows.Durations[Milk] = TimeSpan.FromSeconds(119);
        Ui.Click(w.LongChip);
        Assert.Empty(s.Listed());
        Ui.Click(w.AllChip);
        Assert.Equal([Milk, Dentist], s.Listed());
        Assert.Equal((true, false, false, false), (w.AllChip.IsChecked, w.StarredChip.IsChecked, w.LongChip.IsChecked, w.UnreadChip.IsChecked));
        Ui.Click(w.AllChip);                 // on already: it cannot be switched off
        Assert.True(w.AllChip.IsChecked);
        // The bin stands left of the star, so a second click on the star never meets it.
        Assert.True(Grid.GetColumn(s.Bin(Dentist)) < Grid.GetColumn(s.Star(Dentist)));
    });

    [Fact] public void The_menu_of_the_open_note_deletes_it() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Look = "modern"; s.Settings.ConfirmDelete = false;
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Settle();
        Ui.Click(w.NoteMore);
        var menu = Assert.IsType<ContextMenu>(w.OpenNoteMenu);
        Assert.Equal(["Rename", "Retranscribe", "NoteInfo", "Delete"], menu.Items.Cast<MenuItem>().Select(i => (string)i.Tag!));
        menu.Items.Cast<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        await Ui.Until(() => s.Listed().Length == 1, "the note is gone from the list");
        Assert.Equal([Milk], s.Listed());
    });

    [Fact] public void Deleting_asks_first_and_remembers_Dont_ask_again() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        // "No" keeps the note.
        var no = Ui.Expect<ConfirmWindow>(d => Ui.Click(Ui.All<Button>(d).First(b => b.IsCancel)));
        Ui.Click(s.Bin(Dentist), mustBeVisible: false);
        await no.Done();
        Assert.Equal(4, s.Files().Length);
        // "Yes" with the box ticked removes it and does not ask again.
        var yes = Ui.Expect<ConfirmWindow>(d =>
        {
            Ui.All<CheckBox>(d).Single().IsChecked = true;
            Ui.Click(Ui.All<Button>(d).First(b => b.IsDefault));
        });
        Ui.Click(s.Bin(Dentist), mustBeVisible: false);
        await yes.Done();
        await Ui.Until(() => s.Files().Length == 2, "the first note is removed");
        Assert.Equal([Milk], s.Listed());
        Assert.False(s.Saved().ConfirmDelete);
        w.NotesList.SelectedItem = Milk;
        Ui.Click(s.Bin(Milk), mustBeVisible: false);   // a question here would hold the test until it times out
        await Ui.Until(() => s.Files().Length == 0, "the second note is removed without a question");
    });

    [Fact] public void The_title_box_renames_the_note_with_Save_changes_or_Enter() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist.");
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.Wave.Peaks != null, "the waveform is measured");
        Assert.False(w.TitleSaveBtn.IsEffectivelyVisible);
        w.TitleBox.Text = "  Dentist on Monday ";
        Assert.True(w.TitleSaveBtn.IsEffectivelyVisible);
        Assert.Equal([Dentist + ".txt", Dentist + ".wav"], s.Files());   // typing alone renames nothing
        Ui.Click(w.TitleSaveBtn);
        const string renamed = "2026-12-03 0505 - Dentist on Monday";
        await Ui.Until(() => s.Files().SequenceEqual([renamed + ".txt", renamed + ".wav"]), "the files carry the new title");
        Assert.Equal([renamed], s.Listed());
        Assert.Equal(renamed, w.NotesList.SelectedItem);
        Assert.Equal("Dentist on Monday", w.TitleBox.Text);
        Assert.Equal("Call the dentist.", w.TranscriptBox.Text);
        Assert.False(w.TitleSaveBtn.IsEffectivelyVisible);
        // Esc takes back what was typed.
        w.TitleBox.Text = "Half typed";
        Ui.Press(w.TitleBox, Key.Escape);
        Assert.Equal("Dentist on Monday", w.TitleBox.Text);
        Assert.False(w.TitleSaveBtn.IsEffectivelyVisible);
        Assert.Equal([renamed + ".txt", renamed + ".wav"], s.Files());
        // Enter saves the title like the button.
        w.TitleBox.Text = "Dentist on Tuesday";
        Ui.Press(w.TitleBox, Key.Enter);
        const string again = "2026-12-03 0505 - Dentist on Tuesday";
        await Ui.Until(() => s.Files().SequenceEqual([again + ".txt", again + ".wav"]), "Enter renames as well");
        Assert.Equal(again, w.NotesList.SelectedItem);
    });

    // ---- Playback ----

    [Fact] public void Play_pause_skip_and_speed() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.TotalText.Text == "0:12", "the length of the recording is shown");
        Assert.Equal("0:00", w.PosText.Text);
        // A computer that cannot play sound (the build server) says so in a message; the window stays usable.
        var said = false;
        var refused = Ui.Expect<JotterMessage>(d => { said = true; Ui.Click(Ui.ButtonWith(d, Strings.Get("Ok"))); });
        Ui.Click(w.PlayBtn);
        await Ui.Until(() => said || w.PosText.Text != "0:00", "it plays, or says why not");
        if (said) await refused.Done();
        if (refused.Came())
        {
            Assert.True(Environment.GetEnvironmentVariable("JOTTER_UITEST_SOUND") != "1", "This computer is expected to play sound, but Play failed");
            Assert.Equal(Strings.Get("Play"), w.PlayBtn.TipOf());
        }
        else
        {
            Assert.Equal(Strings.Get("Pause"), w.PlayBtn.TipOf());
            await Ui.Until(() => w.PosText.Text != "0:00", "the time runs while playing", 10);
            Ui.Click(w.PlayBtn);   // pause keeps the place
            Assert.Equal(Strings.Get("Play"), w.PlayBtn.TipOf());
            Assert.NotEqual("0:00", w.PosText.Text);
        }
        // Skipping and the speed also work while nothing plays.
        var before = Seconds(w.PosText.Text);
        Ui.Click(w.ForwardBtn);
        Assert.Equal(before + 5, Seconds(w.PosText.Text));
        Ui.Click(w.BackBtn);
        Assert.Equal(before, Seconds(w.PosText.Text));
        Assert.Equal("1×", w.SpeedBtn.Content);
        Ui.Click(w.SpeedBtn);
        Assert.Equal(1.25.ToString("0.##", CultureInfo.CurrentUICulture) + "×", w.SpeedBtn.Content);
        // Another note starts at its beginning.
        Ui.Click(w.ForwardBtn);
        w.NotesList.SelectedItem = Milk;
        Assert.Equal("0:00", w.PosText.Text);
        Assert.Equal(Strings.Get("Play"), w.PlayBtn.TipOf());
    });

    // ---- Runs ----

    [Fact] public void A_new_recording_is_transcribed_named_and_shown() => app.Run(async () =>
    {
        using var s = new Session(app);
        var recording = Path.Combine(s.Folder, "Recording 7.wav");
        Wav.Write(recording, 3);
        File.SetLastWriteTime(recording, new DateTime(2026, 12, 3, 5, 5, 0));
        s.Settings.AutoTranscribe = true;
        s.Platform.Helper = () => Session.Hears("Call the dentist tomorrow morning.");
        var w = await s.Start();
        await Ui.Until(() => s.Files().Length == 2 && !w.ProgressStrip.IsEffectivelyVisible
            && w.StatusText.Text == Strings.Get("Processing") + " " + Strings.Get("Ready"), "the recording is transcribed and the run is over", 60);
        var name = Assert.Single(s.Listed());
        Assert.Matches(new Regex(@"^\d{4}-\d\d-\d\d \d{4} - Call the dentist"), name);
        Assert.Equal([name + ".txt", name + ".wav"], s.Files());
        Assert.Equal("Call the dentist tomorrow morning.", s.Text(name));
        Assert.Equal(1, s.Platform.HelperStarts);
        Assert.True(w.AutoSwitch.IsChecked);
        // The info window says what made the transcript.
        w.NotesList.SelectedItem = name;
        var rows = "";
        var info = Ui.Expect<NoteInfoWindow>(d => { rows = string.Join(" | ", Ui.Texts(d)); d.Close(); });
        Ui.Click(w.InfoBtn);
        await info.Done();
        Assert.Contains(name + ".wav", rows);
        Assert.Contains(Strings.Get("InfoLocal"), rows);
    }, 120);

    [Fact] public void The_transcript_in_the_making_grows_in_place_of_the_old_one() => app.Run(async () =>
    {
        using var s = new Session(app);
        const string old = "The old transcript („transkript“?) of this note.";
        s.Note(Dentist, old);
        HostCallbacks? calls = null;
        var all = new TaskCompletionSource<HostMessage>();
        s.Platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => all.Task, c => { calls = c; return Task.CompletedTask; });
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Settle();
        Ui.Click(w.RetranscribeBtn);
        await Ui.Until(() => calls != null, "the recording is transcribed again");
        Assert.Equal(1, w.TranscriptBox.Opacity);
        Assert.False(w.DraftBox.IsEffectivelyVisible);

        const string begin = "Heute beim Zahnarzt anrufen und den Termin verschieben, weil die Vormittage voll sind.";
        calls!.TextHeard(begin, true);
        await Ui.Until(() => w.DraftBox.Text == begin, "the first piece is shown");
        Assert.True(w.DraftBox.IsEffectivelyVisible && w.DraftBox.IsReadOnly && w.DraftNote.IsEffectivelyVisible);
        Assert.Equal((0, 0), (w.TranscriptBox.Opacity, w.Marks.Opacity));   // it keeps its place: see IMainView.ShowDraft
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var (theme, language) in new[] { ("light", "en"), ("dark", "de") })
        {
            Theme.Apply(theme); Strings.Language = language;
            ((IMainView)w).ApplyLanguage();
            await Ui.Settle();
            Ui.Shot(w, Path.Combine(shots, $"draft-{theme}-{language}.png"));
        }

        // More text leaves the place being read, and what is selected there, alone.
        var text = begin;
        void More(int pieces) { for (var i = 0; i < pieces; i++) { var piece = $"Satz {text.Length} mit einigen Worten, damit es eine lange Aufnahme wird."; text += " " + piece; calls.TextHeard(piece, false); } }
        More(80);
        await Ui.Until(() => w.DraftBox.Text == text, "the pieces are shown");
        await Ui.Settle();
        Assert.Equal(0, Ui.Scroller(w.DraftBox).Offset.Y);   // the reader is at the top: the text does not run away
        Ui.Scroller(w.DraftBox).Offset = new Vector(0, 200);
        (w.DraftBox.SelectionStart, w.DraftBox.SelectionEnd) = (300, 320);
        await Ui.Settle();
        Assert.Equal(200, Ui.Scroller(w.DraftBox).Offset.Y, 1.0);
        More(20);
        await Ui.Until(() => w.DraftBox.Text == text, "more pieces are shown");
        await Ui.Settle();
        Assert.Equal(200, Ui.Scroller(w.DraftBox).Offset.Y, 1.0);
        Assert.Equal((300, 20), (w.DraftBox.SelectionStart, w.DraftBox.SelectionEnd - w.DraftBox.SelectionStart));
        Assert.Equal(old, w.TranscriptBox.Text);
        Assert.Equal(old, s.Text(Dentist));

        // The finished transcript takes over at the same place.
        all.SetResult(new HostMessage { Op = "result", Text = text, Model = nameof(SpeechModel.Small) });
        await Ui.Until(() => w.TranscriptBox.Opacity == 1 && w.TranscriptBox.Text == text, "the finished transcript is in its box", 30);
        await Ui.Settle();
        Assert.Equal(200, Ui.Scroller(w.TranscriptBox).Offset.Y, 1.0);
        Assert.Equal("", w.DraftBox.Text);
        Assert.False(w.DraftBox.IsEffectivelyVisible || w.DraftNote.IsEffectivelyVisible);
        Assert.Equal(text, s.Text((string)w.NotesList.SelectedItem));
    }, 120);

    [Theory, InlineData("classic"), InlineData("modern")]
    public void A_ring_turns_at_the_note_in_hand_where_the_clock_of_a_waiting_one_is(string look) => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Look = look; Theme.Apply("dark", look);
        const string first = "2026-12-05 0900", second = "2026-12-05 0910";
        s.Note(Dentist); s.Note(first, transcript: null); s.Note(second, transcript: null);
        s.Settings.AutoTranscribe = true;
        var texts = new List<TaskCompletionSource<HostMessage>>();
        s.Platform.Helper = () => new HostedModelTests.FakeHost((_, _, _) => { texts.Add(new()); return texts[^1].Task; });
        var w = await s.Start();
        await Ui.Until(() => texts.Count == 1, "the first recording is being transcribed", 30);
        await Ui.Settle();
        var (now, next) = NoteRows.Is(first, NoteStatus.Working) ? (first, second) : (second, first);

        Control Entry(string name) => Ui.Part(s.Row(name), "B")!;   // without the heading of the day
        WorkingRing Ring(string name) => Ui.All<WorkingRing>(s.Row(name)).Single();
        Point Place(string name)
        {
            var mark = (Control)Ring(name).GetVisualParent()!;
            Assert.Equal((16.0, 16.0), (mark.Bounds.Width, mark.Bounds.Height));
            return mark.TranslatePoint(new Point(), Entry(name))!.Value;
        }
        Assert.True(Ring(now).IsEffectivelyVisible);
        Assert.False(Ring(next).IsEffectivelyVisible || Ring(Dentist).IsEffectivelyVisible);
        Assert.Equal(Motion.Enabled, Ring(now).Turns);
        Assert.False(Ring(next).Turns);
        Assert.Equal(Place(next), Place(now));
        Assert.Equal(Entry(next).Bounds.Height, Entry(now).Bounds.Height);

        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var theme in new[] { "light", "dark" })
        {
            Theme.Apply(theme, look);
            await Ui.Settle();
            Ui.Shot(w, Path.Combine(shots, $"working-{look}-{theme}.png"));
        }

        // Drawing the list again leaves the same ring in place.
        var (ring, height) = (Ring(now), Entry(now).Bounds.Height);
        ((IMainView)w).RefreshRows();
        await Ui.Settle();
        Assert.Same(ring, Ring(now));
        Assert.True(ring.IsEffectivelyVisible && ring.Turns == Motion.Enabled);

        texts[0].SetResult(new HostMessage { Op = "result", Text = "Buy milk on the way home.", Model = nameof(SpeechModel.Small) });
        await Ui.Until(() => texts.Count == 2, "the second recording is being transcribed", 30);
        await Ui.Settle();
        Assert.True(Ring(next).IsEffectivelyVisible);
        Assert.Equal(height, Entry(next).Bounds.Height);
        texts[1].SetResult(new HostMessage { Op = "result", Text = "Water the garden tonight.", Model = nameof(SpeechModel.Small) });
        await Ui.Until(() => NoteRows.Statuses.Count == 0, "both are done", 30);
        await Ui.Settle();
        Assert.DoesNotContain(Ui.All<WorkingRing>(w.NotesList), r => r.IsEffectivelyVisible || r.Turns);
    }, 120);

    [Fact] public void Cancel_stops_a_run_and_leaves_the_recording_as_it_was() => app.Run(async () =>
    {
        using var s = new Session(app);
        Wav.Write(Path.Combine(s.Folder, "Recording 7.wav"), 3);
        s.Settings.AutoTranscribe = true;
        s.Platform.Helper = Session.NeverAnswers;
        var w = await s.Start();
        await Ui.Until(() => w.ProgressStrip.IsEffectivelyVisible && w.CancelBtn.IsEffectivelyVisible && w.CancelBtn.IsEffectivelyEnabled, "the run transcribes and can be cancelled", 60);
        Assert.False(string.IsNullOrEmpty(w.PhaseText.Text));
        // The text follows the theme when it is switched meanwhile: it used to keep the colour of the old one, light on light.
        foreach (var theme in new[] { "light", "dark" })
        {
            Theme.Apply(theme);
            Assert.Same(Looks.Brush("Text"), w.PhaseText.Foreground);
        }
        Ui.Click(w.CancelBtn);
        Assert.False(w.CancelBtn.IsEffectivelyEnabled);
        Assert.Equal(Strings.Get("Cancelling"), w.PhaseText.Text);
        await Ui.Until(() => !w.ProgressStrip.IsEffectivelyVisible, "the strip closes after Cancel", 30);
        Assert.Equal(["Recording 7.wav"], s.Files());
        Assert.Equal(["Recording 7"], s.Listed());
    }, 120);

    [Fact] public void Switching_Auto_transcribe_off_stops_a_run_and_the_status_says_off() => app.Run(async () =>
    {
        using var s = new Session(app);
        Wav.Write(Path.Combine(s.Folder, "Recording 7.wav"), 3);
        s.Settings.AutoTranscribe = true;
        s.Platform.Helper = Session.NeverAnswers;
        var w = await s.Start();
        await Ui.Until(() => w.ProgressStrip.IsEffectivelyVisible && w.CancelBtn.IsEffectivelyVisible, "the run transcribes", 60);
        Ui.Click(w.AutoSwitch);
        Assert.False(w.AutoSwitch.IsChecked);
        await Ui.Until(() => !w.ProgressStrip.IsEffectivelyVisible, "the run stops", 30);
        Assert.Equal(Strings.Get("Processing") + " " + Strings.Get("ProcessingOff"), w.StatusText.Text);
        Assert.False(s.Saved().AutoTranscribe);
        Assert.Equal(["Recording 7.wav"], s.Files());
    }, 120);

    // ---- Tray and closing ----

    [Fact] public void Closing_hides_in_the_tray_and_Exit_in_its_menu_closes() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.CloseAction = "tray";
        var w = await s.Start();
        var tray = s.Platform.Tray;
        Assert.NotNull(tray);
        var closed = false;
        w.Closed += (_, _) => closed = true;
        w.Close();
        Assert.False(closed);
        Assert.False(w.IsVisible);
        Assert.Equal([Strings.Get("TrayHint")], tray.Hints);
        // The menu of the tray icon switches Auto-transcribe ...
        tray.Menu.Single(i => i.Text == Strings.Get("AutoTranscribe")).Click();
        Assert.True(w.AutoSwitch.IsChecked);
        Assert.True(tray.Menu.Single(i => i.Text == Strings.Get("AutoTranscribe")).Checked);
        // ... a second start of Jotter brings the window back ...
        w.ShowFromTray();
        Assert.True(w.IsVisible);
        // ... and "Exit" closes for good.
        tray.Menu[^1].Click();
        await Ui.Until(() => closed, "the window closes");
        Assert.True(tray.Disposed);
    });

    [Fact] public void The_tray_fade_turns_back_softly_when_the_work_ends()
    {
        Assert.Equal(0.7, StatusTray.TurnBack(0.3), 6);    // on the way to gold: back from the same shade
        Assert.Equal(0.1, StatusTray.TurnBack(0.1), 6);    // just begun: the round is shown whole
        Assert.Equal(0.8, StatusTray.TurnBack(0.8), 6);    // already on the way back: goes on
        // The shade is the same before and after the turn, so nothing jumps.
        static double Shade(double phase) => 0.5 - 0.5 * Math.Cos(2 * Math.PI * phase);
        for (var p = 0.0; p < 1; p += 0.01) Assert.Equal(Shade(p), Shade(StatusTray.TurnBack(p)), 6);
    }

    [Fact] public void Closing_ends_the_app_when_the_tray_is_not_chosen() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentis.");
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        w.TranscriptBox.Text = "Call the dentist.";
        w.TitleBox.Text = "Dentist on Monday";
        var closed = false;
        w.Closed += (_, _) => closed = true;
        // Closing asks before the edits are lost; "Keep editing" leaves the window open.
        var asked = "";
        var keep = Ui.Expect<JotterMessage>(d => { asked = string.Join(" ", Ui.Texts(d)); Ui.Click(Ui.ButtonWith(d, Strings.Get("KeepEditing"))); });
        w.Close();
        await keep.Done();
        Assert.Contains(Strings.Get("DiscardEdits"), asked);
        Assert.False(closed);
        Assert.True(w.IsVisible);
        Assert.Equal("Call the dentist.", w.TranscriptBox.Text);
        var discard = Ui.Expect<JotterMessage>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("DiscardChanges"))));
        await Ui.Settle();
        w.Close();
        await discard.Done();
        await Ui.Until(() => closed, "the window closes");
        Assert.Equal("Call the dentis.", s.Text(Dentist));
        Assert.Equal([Dentist + ".txt", Dentist + ".wav"], s.Files());
        Assert.True(s.Platform.Tray!.Disposed);
    });

    // ---- Settings ----

    [Fact] public void The_settings_change_theme_and_language_and_Cancel_changes_nothing() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        var pages = 0;
        var opened = Ui.Expect<SettingsSheet>(d =>
        {
            Assert.True(w.Scrim.IsEffectivelyVisible);   // the rest of the window is dimmed meanwhile
            for (pages = 0; pages < d.Nav.Items.Count; pages++) { d.ShowPage(pages); d.UpdateLayout(); }   // every page can be drawn
            ThemeTile(d, "light").IsChecked = true;
            Ui.Choose(Ui.Field<ComboBox>(d, "UiBox"), "de");
            Ui.Field<CheckBox>(d, "ConfirmDeleteBox").IsChecked = false;
            var stronger = Ui.Field<CheckBox>(d, "StrongerBox");
            Assert.True(stronger is { IsChecked: false, IsEffectivelyEnabled: true });   // "Retranscribe with a stronger model": off unless the user switches it on
            stronger.IsChecked = true;
            Assert.False(Ui.Field<CheckBox>(Ui.Field<ApiPage>(d, "api"), "longOnly").IsChecked);   // so is "Use Cloud for long recordings only"
            Ui.Click(d.OkBtn);
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        Assert.Equal(9, pages);
        Assert.True(s.Saved().RetranscribeStronger);
        Assert.False(w.Scrim.IsEffectivelyVisible);
        Assert.False(Theme.IsDark);
        Assert.Equal("de", Strings.Language);
        Assert.Equal("Verarbeitung: aus", w.StatusText.Text);
        Assert.Equal(Strings.Get("Retranscribe"), w.RetranscribeText.Text);
        var saved = s.Saved();
        Assert.Equal(("light", "de", false), (saved.Theme, saved.UiLanguage, saved.ConfirmDelete));
        Assert.Equal(s.Folder, saved.Folder);

        var again = Ui.Expect<SettingsSheet>(d =>
        {
            Assert.Contains("Einstellungen", Ui.Texts(d));
            ThemeTile(d, "dark").IsChecked = true;
            Ui.Click(d.CancelBtn);
        });
        Ui.Click(w.SettingsBtn);
        await again.Done();
        Assert.False(Theme.IsDark);
        Assert.Equal("light", s.Saved().Theme);
    });

    static RadioButton ThemeTile(SettingsSheet d, string theme) => Ui.All<RadioButton>(d).Single(r => r.GroupName == "Theme" && r.Name == theme);
    static ToggleButton ColorRow(SettingsSheet d, string name) => Ui.All<ToggleButton>(d).Single(b => b.Name == name);
    static Color Shown(string brush) => ((ISolidColorBrush)Application.Current!.FindResource(brush)!).Color;

    /// <summary>A theme in colors from the settings, the colors of "Custom" and the question before they are replaced.</summary>
    [Fact] public void A_theme_in_colors_and_own_colors_are_chosen_in_the_settings() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        Task Settings(Action<SettingsSheet> use) => SettingsAsync(d => { use(d); return Task.CompletedTask; });
        async Task SettingsAsync(Func<SettingsSheet, Task> use)
        {
            var opened = Ui.Expect<SettingsSheet>(async d => { d.UpdateLayout(); await use(d); });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
            await Ui.Settle();
        }
        await Settings(d =>
        {
            Assert.True(ThemeTile(d, "dark").IsChecked);
            Assert.Equal(AppTheme.All, Ui.All<RadioButton>(d).Where(r => r.GroupName == "Theme").Select(r => r.Name));
            ThemeTile(d, "sage").IsChecked = true;
            Ui.Click(d.OkBtn);
        });
        Assert.Equal("sage", s.Saved().Theme);
        Assert.False(Theme.IsDark);
        Assert.Equal(Look.Argb(0xFFD3DFCF), Shown("Bg"));
        Assert.Equal(Look.Argb(0xFF23665A), Shown("Primary"));
        Assert.Equal(Look.Argb(0xFF8A5614), Shown("Secondary"));

        // The button in the header: to the dark theme and back.
        Ui.Click(w.ThemeBtn);
        Assert.Equal("dark", s.Saved().Theme);
        Ui.Click(w.ThemeBtn);
        Assert.Equal("sage", s.Saved().Theme);

        // "Custom" starts with the colors of the theme that was on, without a question; one of them is typed.
        await Settings(d =>
        {
            Assert.False(ColorRow(d, "PrimaryColor").IsEffectivelyVisible);
            ThemeTile(d, "custom").IsChecked = true;
            d.UpdateLayout();
            var (primary, background) = (ColorRow(d, "PrimaryColor"), ColorRow(d, "BackgroundColor"));
            Assert.True(primary.IsEffectivelyVisible);
            primary.IsChecked = true;
            background.IsChecked = true;
            Assert.False(primary.IsChecked);   // one picker at a time
            d.UpdateLayout();
            var picker = Ui.All<ColorPicker>(d).Single(p => p.IsEffectivelyVisible);
            Assert.Equal("#D3DFCF", picker.Code.Text);
            picker.Code.Text = "#1c2a4";   // not a color yet
            picker.Code.Text = "#1c2a44";
            Ui.Click(Ui.All<Button>(Ui.All<ColorPicker>(d).First()).Single(b => AutomationProperties.GetName(b) == "#D9A441"), mustBeVisible: false);
            Ui.Click(d.OkBtn);
        });
        var saved = s.Saved();
        Assert.Equal(("custom", "#D9A441", "#8A5614", "#1C2A44"), (saved.Theme, saved.PrimaryColor, saved.SecondaryColor, saved.BackgroundColor));
        Assert.True(Theme.IsDark);
        Assert.Equal(Look.Argb(0xFF1C2A44), Shown("Bg"));

        // Another theme keeps them; on the way back they are only replaced when that is the answer.
        foreach (var (answer, theme, page) in new[] { ("Cancel", "aurora", "#1C2A44"), ("ReplaceColorsNo", "custom", "#1C2A44"), ("ReplaceColorsYes", "custom", "#0E1E20") })
        {
            await Settings(d => { ThemeTile(d, "aurora").IsChecked = true; Ui.Click(d.OkBtn); });
            Assert.Equal("#1C2A44", s.Saved().BackgroundColor);
            Expected<ConfirmWindow>? question = null;
            await SettingsAsync(async d =>
            {
                question = Ui.Expect<ConfirmWindow>(q => Ui.Click(Ui.ButtonWith(q, Strings.Get(answer))));
                ThemeTile(d, "custom").IsChecked = true;
                await question.Done();
                Ui.Click(d.OkBtn);
            });
            Assert.Equal((theme, page), (s.Saved().Theme, s.Saved().BackgroundColor));
        }
    });

    [Fact] public void Delete_old_recordings_shows_its_period_asks_and_moves_them_to_the_trash() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        Ui.Click(s.Star(Milk), mustBeVisible: false);          // starred: stays, however old
        await Ui.Until(() => NoteRows.IsStarred(Milk), "the star is set");
        var opened = Ui.Expect<SettingsSheet>(async d =>
        {
            d.ShowPage(1); d.UpdateLayout();
            var box = Ui.Field<CheckBox>(d, "DeleteOldBox");
            var panel = Ui.Field<StackPanel>(d, "deleteOldPanel");
            Assert.False(box.IsChecked);                       // off unless the user switches it on
            Assert.Equal(0, panel.MaxHeight);
            Assert.False(panel.IsEffectivelyEnabled);
            Ui.Click(box);
            Assert.True(panel.IsEffectivelyEnabled);
            await Ui.Until(() => panel.MaxHeight > 30, "the period and the note have room");
            Assert.Contains(Strings.Get("DeleteOldNote"), Ui.Texts(d));
            Ui.Field<TextBox>(d, "DeleteOldValueBox").Text = "1";
            Ui.Choose(Ui.Field<ComboBox>(d, "DeleteOldUnitBox"), "days");
            Ui.Click(d.OkBtn);
        });
        var asked = "";
        var question = Ui.Expect<ConfirmWindow>(d =>
        {
            asked = string.Join(" ", Ui.Texts(d));
            Assert.Empty(Ui.All<CheckBox>(d));                 // nothing to remember here
            Ui.Click(Ui.All<Button>(d).First(b => b.IsDefault));
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        await question.Done();
        Assert.Contains(Strings.Get("DeleteOldAskLocal"), asked);
        await Ui.Until(() => s.Files().Length == 2, "the old note is removed");
        Assert.Contains(Dentist + ".wav", app.Trash.Removed);
        await Ui.Until(() => s.Listed().SequenceEqual([Milk]), "the list shows what is left");   // the list follows the files a moment later
        var saved = s.Saved();
        Assert.Equal((true, 1, "days"), (saved.DeleteOld, saved.DeleteOldValue, saved.DeleteOldUnit));
    });

    [Fact] public void A_stored_key_is_never_shown_and_a_new_one_is_saved_protected() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Api.For("groq").Key = "gsk-old-key";
        var w = await s.Start();
        var opened = Ui.Expect<SettingsSheet>(d =>
        {
            var keys = Ui.All<SecretBox>(d).ToList();
            var stored = Assert.Single(keys, k => k.Password.Length > 0);
            Assert.Equal(ApiForm.KeyPlaceholder, stored.Password);
            stored.Password = "gsk-new-key";
            Ui.Click(d.OkBtn);
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        Assert.Equal("gsk-new-key", s.Saved().Api.For("groq").Key);
        Assert.DoesNotContain("gsk-new-key", File.ReadAllText(Path.Combine(s.Data, "settings.json")));
    });

    /// <summary>A field of the settings with the keyboard has one gold frame; the text of a dropdown one can type into has none of its own.</summary>
    [Fact] public void A_field_with_the_keyboard_has_one_frame() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Api.TranscribeProvider = "groq";
        var w = await s.Start();
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var (look, theme) in new[] { ("classic", "dark"), ("classic", "light"), ("modern", "dark"), ("modern", "light") })
        {
            ((IMainView)w).ApplyTheme(theme, look);
            var kinds = new HashSet<string>();
            var opened = Ui.Expect<SettingsSheet>(d =>
            {
                for (var page = 0; page < d.Nav.Items.Count; page++)
                {
                    d.ShowPage(page); d.UpdateLayout();
                    var fields = Ui.All<Control>(d).Where(c => c is TextBox or SecretBox or ComboBox && c.TemplatedParent is not ComboBox && c.IsEffectivelyVisible && c.IsEffectivelyEnabled).ToList();
                    foreach (var field in fields)
                    {
                        field.Focus(NavigationMethod.Tab);
                        d.UpdateLayout();
                        Assert.True(field.IsKeyboardFocusWithin, $"{field} did not get the keyboard");
                        var gold = Ui.All<Border>(field).Where(b => b.IsEffectivelyVisible && b.BorderThickness.Left > 0 && ReferenceEquals(b.BorderBrush, Looks.Brush("PrimaryText"))).ToList();
                        Assert.True(gold.Count == 1, $"{gold.Count} frames around {field} ({look}, {theme}, page {page})");
                        Assert.Equal(field.Bounds.Width, gold[0].Bounds.Width, 1);
                        var editable = field is ComboBox { IsEditable: true };
                        if (editable && kinds.Add("editable")) Ui.Shot(w, Path.Combine(shots, $"focused-field-{look}-{theme}.png"));
                        kinds.Add(editable ? "editable" : field.GetType().Name);
                    }
                }
            });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
            Assert.Equal(new[] { "ComboBox", "SecretBox", "TextBox", "editable" }, kinds.Order(StringComparer.Ordinal));
        }
    });

    [Fact] public void Only_long_recordings_online_is_a_part_of_the_online_transcription() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Api.For("groq").Key = "gsk-key";
        s.Settings.Api.TranscribeProvider = "groq";
        var w = await s.Start();
        var consent = "";
        var opened = Ui.Expect<SettingsSheet>(async d =>
        {
            var page = Ui.Field<ApiPage>(d, "api");
            CheckBox Box(string name) => Ui.Field<CheckBox>(page, name);
            var stronger = Ui.Field<CheckBox>(d, "StrongerBox");
            d.ShowPage(4); d.UpdateLayout();
            Assert.Equal(new[] { Box("tEnabled"), Box("longOnly"), Box("xEnabled") }, Ui.All<CheckBox>(d).Where(c => c.IsEffectivelyVisible));
            Assert.False(Box("longOnly").IsEffectivelyEnabled);   // everything is transcribed on this PC
            Ui.Click(Box("tEnabled"));
            Assert.True(Box("longOnly").IsEffectivelyEnabled);
            Assert.False(stronger.IsEffectivelyEnabled);
            var note = Strings.Get("ApiLongOnly", "Groq");
            Assert.DoesNotContain(note, Ui.Texts(d));
            Ui.Click(Box("longOnly"));
            d.UpdateLayout();
            Assert.Contains(note, Ui.Texts(d));
            Assert.True(stronger.IsEffectivelyEnabled);   // the local model still does the short ones
            Ui.Click(Box("tEnabled"));
            Assert.True(Box("longOnly") is { IsEffectivelyEnabled: false, IsChecked: true });   // greyed out, but kept
            Ui.Click(Box("tEnabled"));
            d.ShowPage(3); d.UpdateLayout();
            Assert.Contains(Strings.Get("ApiLongOnlyHint", "Groq"), Ui.Texts(d));
            var localAi = Ui.Field<CheckBox>(d, "LlmBox");
            Assert.Equal(new[] { stronger, localAi, Ui.Field<CheckBox>(d, "UpdateBox") }, Ui.All<CheckBox>(d).Where(c => c.IsEffectivelyVisible));
            Assert.True(localAi.IsEffectivelyEnabled);
            localAi.IsChecked = true;
            void Switch(string name) { d.ShowPage(4); d.UpdateLayout(); Ui.Click(Box(name)); d.ShowPage(3); d.UpdateLayout(); }
            Switch("xEnabled");   // titles and corrections from the provider: greyed out with the reason, but kept
            Assert.True(localAi is { IsEffectivelyEnabled: false, IsChecked: true });
            Assert.Contains(Strings.Get("LocalAiStandsIn", "Groq"), Ui.Texts(d));
            Switch("xEnabled");
            Assert.True(localAi is { IsEffectivelyEnabled: true, IsChecked: true });
            Assert.DoesNotContain(Strings.Get("LocalAiStandsIn", "Groq"), Ui.Texts(d));
            var asked = Ui.Expect<JotterMessage>(x => { consent = string.Join(" ", Ui.Texts(x)); Ui.Click(Ui.ButtonWith(x, Strings.Get("Yes"))); });
            Ui.Click(d.OkBtn);
            await asked.Done();
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        Assert.Contains(Strings.Get("ApiConfirm"), consent);
        Assert.True(s.Saved().Api is { LongOnly: true, TranscribeEnabled: true });
    });

    [Fact] public void The_Drive_dialog_and_the_model_list_open_from_the_settings() => app.Run(async () =>
    {
        using var s = new Session(app);
        var w = await s.Start();
        var opened = Ui.Expect<SettingsSheet>(async d =>
        {
            var driveTexts = new List<string>();
            var drive = Ui.Expect<DriveSettingsWindow>(x => { driveTexts = Ui.Texts(x).ToList(); Ui.Click(Ui.All<Button>(x).First(b => b.IsCancel), mustBeVisible: false); });
            Ui.Click(Ui.ButtonWith(d, Strings.Get("DriveButton")), mustBeVisible: false);
            await drive.Done();
            Assert.Contains(Strings.Get("DriveSignIn"), driveTexts);   // not signed in: the dialog offers the sign-in

            var models = Ui.Expect<ModelsWindow>(x => Ui.Click(Ui.ButtonWith(x, Strings.Get("ModelClose"))));
            Ui.Click(Ui.ButtonWith(d, Strings.Get("ModelsButton")), mustBeVisible: false);
            await models.Done();

            var benchmark = Ui.Expect<BenchmarkWindow>(x => { Ui.Click(x.StartBtn); Assert.Contains(Strings.Get("BenchmarkNothing"), Ui.Texts(x)); Ui.Click(x.CloseBtn); });
            Ui.Click(Ui.ButtonWith(d, Strings.Get("BenchmarkButton")), mustBeVisible: false);
            await benchmark.Done();
            Ui.Click(d.CancelBtn);
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        Assert.False(File.Exists(Path.Combine(s.Data, "settings.json")));   // nothing was changed, nothing is written
    });

    [Fact] public void The_online_services_page_opens_the_help_for_API_keys() => app.Run(async () =>
    {
        using var s = new Session(app);
        var w = await s.Start();
        var texts = new List<string>();
        var opened = Ui.Expect<SettingsSheet>(async d =>
        {
            for (var i = 0; i < d.Nav.Items.Count; i++) { d.ShowPage(i); d.UpdateLayout(); }
            var link = Ui.All<Button>(d).Single(b => Ui.Texts(b).Contains(Strings.Get("KeyHelpTitle")));
            var help = Ui.Expect<ApiKeyHelpWindow>(x =>
            {
                x.UpdateLayout();
                Assert.Same(w, x.Owner);
                texts = Ui.Texts(x).ToList();
                Ui.Click(Ui.All<Button>(x).First(b => b.IsCancel));
            });
            Ui.Click(link, mustBeVisible: false);
            await help.Done();
            Ui.Click(d.CancelBtn);
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        Assert.Equal(["Groq", "Google Gemini", "OpenAI", "Anthropic", "AssemblyAI", "Deepgram"], texts.Where(t => ApiKeyHelp.Entries.Any(e => e.Name == t)));
        Assert.All(ApiKeyHelp.Entries, e => { Assert.Contains(e.Text, texts); Assert.Contains(e.Shown, texts); });
    });

    // ---- Google Drive settings ----

    static DriveSettings SignedInDrive() => new() { Enabled = true, RefreshTokenProtected = "token", TokenClientId = "my-client", FolderId = "folder", AccountHint = "jotter.user@gmail.com" };

    [Fact] public void The_Drive_dialog_sets_how_often_Jotter_looks_at_Drive() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        var dlg = new DriveSettingsWindow(SignedInDrive(), s.Folder);
        var answered = Ui.Expect<DriveSettingsWindow>(x =>
        {
            var open = Ui.Field<ComboBox>(x, "pollOpen"); var tray = Ui.Field<ComboBox>(x, "pollTray");
            Assert.Equal([1, 2, 5, 10, 0], open.Items.OfType<ComboBoxItem>().Select(i => (int)i.Tag!));
            Assert.Equal([2, 5, 15, 30, 60, 0], tray.Items.OfType<ComboBoxItem>().Select(i => (int)i.Tag!));
            Assert.Equal((2, 2), ((int)((ComboBoxItem)open.SelectedItem!).Tag!, (int)((ComboBoxItem)tray.SelectedItem!).Tag!));
            open.SelectedItem = open.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag! == 0);
            tray.SelectedItem = tray.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag! == 15);
            var docs = Ui.Field<CheckBox>(x, "docs");
            Assert.False(docs.IsChecked);   // off by default
            docs.IsChecked = true;
            Ui.Click(Ui.All<Button>(x).First(b => b.IsDefault), mustBeVisible: false);
        });
        Assert.True(await dlg.ShowAsync(s.W));
        await answered.Done();
        Assert.Equal((0, 15), (dlg.Result.PollOpenMinutes, dlg.Result.PollTrayMinutes));
        Assert.True(dlg.Result.Docs && dlg.Result.DocsAt > 0);
    });

    [Fact] public void Switching_off_the_Google_Docs_asks_what_happens_to_them() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        async Task<DriveSettings> SwitchOff(string answer)
        {
            var before = SignedInDrive();
            (before.Docs, before.DocsAt) = (true, 5);
            var dlg = new DriveSettingsWindow(before, s.Folder);
            var answered = Ui.Expect<DriveSettingsWindow>(async x =>
            {
                var question = Ui.Expect<ConfirmWindow>(q =>
                {
                    Assert.Equal([Strings.Get("DriveDocsKeep"), Strings.Get("Delete"), Strings.Get("Cancel")], Ui.All<Button>(q).Select(b => (string)b.Content!));
                    Assert.Equal(Strings.Get("DriveDocsKeep"), Ui.All<Button>(q).Single(b => b.IsDefault).Content);
                    Ui.Click(Ui.ButtonWith(q, Strings.Get(answer)));
                });
                Ui.Click(Ui.Field<CheckBox>(x, "docs"), mustBeVisible: false);
                await question.Done();
                Ui.Click(Ui.All<Button>(x).First(b => b.IsDefault), mustBeVisible: false);
            });
            Assert.True(await dlg.ShowAsync(s.W));
            await answered.Done();
            return dlg.Result;
        }
        var kept = await SwitchOff("DriveDocsKeep");
        Assert.True(!kept.Docs && !kept.DocsTrash && kept.DocsAt > 5);
        var deleted = await SwitchOff("Delete");
        Assert.True(!deleted.Docs && deleted.DocsTrash && deleted.DocsAt > 5);
        var cancelled = await SwitchOff("Cancel");
        Assert.True(cancelled.Docs && !cancelled.DocsTrash && cancelled.DocsAt == 5);
    });

    // ---- Recording ----

    [Fact] public void The_record_button_records_a_note_and_the_page_says_how_far_it_is() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        s.Settings.RecordBitRate = 160_000;
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Settle();
        Assert.False(w.RecordPage.IsEffectivelyVisible);
        Ui.Click(w.RecordBtn);
        await Ui.Until(() => w.RecordPage.Opacity == 1 && w.RecordBtn.Opacity == 0, "the recording page has faded in and the button is gone");
        s.Platform.Recorder.Speak(6);
        await Ui.Until(() => w.RecordTime.Text == "00:06", "the time runs");
        Assert.Equal(Strings.Get("Recording"), w.RecordState.Text);
        Ui.Click(w.RecordPauseBtn);
        Assert.Equal(Strings.Get("RecordingPaused"), w.RecordState.Text);
        Ui.Click(w.RecordPauseBtn);
        Assert.Equal([Dentist + ".txt", Dentist + ".wav"], s.Files());   // nothing in the audio folder while it runs
        Ui.Click(w.RecordStopBtn);
        await Ui.Until(() => s.Files().Length == 3 && !w.RecordPage.IsEffectivelyVisible && w.RecordBtn.Opacity == 1, "the recording is saved and the page has faded out", 30);
        var file = Path.Combine(s.Folder, s.Files().Single(f => f.EndsWith(".m4a")));
        Assert.Equal(Path.GetFileNameWithoutExtension(file), w.NotesList.SelectedItem);
        var sound = Ffmpeg.Read(file);
        Assert.InRange(sound.Length.TotalSeconds, 5.9, 6.3);
        Assert.Equal((44_100, 1), (sound.SampleRate, sound.Channels));
        Assert.InRange(LinuxAudioTools.BitRateOf(file)!.Value, 115_000, 165_000);   // FFmpeg takes less than it may for a sound this simple
        Assert.Empty(Directory.GetFiles(Path.Combine(s.Data, "recording")));
    });

    /// <summary>
    /// The settings on "Tuning" edit a recording before it is transcribed, also one that was recorded right here: that note is
    /// open at once, and whatever the page reads of it must not keep the edited file from taking its place.
    /// </summary>
    [Fact] public void A_recording_made_here_is_processed_before_it_is_transcribed() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.AutoTranscribe = s.Settings.NormalizeAudio = s.Settings.TrimSilence = s.Settings.DeclickAudio = true;
        AudioEditHistory.Edit? whenHeard = null;
        var seconds = 0.0;
        s.Platform.Helper = () => new HostedModelTests.FakeHost((_, wav, _) =>
        {
            whenHeard = LinuxAudioTools.History.Read(Directory.GetFiles(s.Folder, "*.m4a").Single());
            seconds = (wav.Length - 44) / 32000.0;
            return Task.FromResult(new HostMessage { Op = "result", Text = "Call the dentist tomorrow morning.", Model = nameof(SpeechModel.Small) });
        });
        var w = await s.Start();
        Ui.Click(w.RecordBtn);
        await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
        var microphone = s.Platform.Recorder.Opened[^1];
        microphone.Hear(3, 0);
        for (var i = 0; i < 2000; i++) microphone.Hear(0.002, (short)(i % 200 > 150 ? 0 : i % 2 == 0 ? 1500 : -1500));   // a quiet 250 Hz tone with breaks
        microphone.Hear(3, 0);
        Ui.Click(w.RecordStopBtn);
        await Ui.Until(() => s.Files().Any(f => f.Contains("dentist") && f.EndsWith(".txt")) && !w.ProgressStrip.IsEffectivelyVisible, "the recording is transcribed", 60);
        Assert.True(whenHeard is { Normalized: true, Trimmed: true }, $"Transcribed before the audio was processed: {whenHeard}");
        Assert.InRange(seconds, 3.5, 6);   // the trimmed recording was heard, not the 10 seconds that were recorded
    }, 120);

    /// <summary>Length of a 16 kHz recording and the loudest moment of its first second and of the third to fifth.</summary>
    static (double Seconds, float Noise, float Speech) NoiseAndSpeech(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var data = bytes.AsSpan().IndexOf("data"u8) + 8;
        var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes.AsSpan(data));
        float noise = 0, speech = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var level = Math.Abs(samples[i] / 32768f);
            if (i < 16_000) noise = Math.Max(noise, level);
            else if (i is > 48_000 and < 80_000) speech = Math.Max(speech, level);
        }
        return (samples.Length / 16_000.0, noise, speech);
    }

    [Fact] public void Remove_noise_in_the_note_can_be_taken_back_and_combined() => app.Run(async () =>
    {
        using var s = new Session(app);
        const string name = "2026-12-26 0234 - Fan in the room";
        var path = Path.Combine(s.Folder, name + ".wav");
        Wav.Write(path, 11, 16_000, i => (short)(32767 * (i is > 32_000 and < 128_000 && i % 3200 < 2400 ? 0.05 : 0.002) * Math.Sin(i * 0.1)));
        var original = File.ReadAllBytes(path);
        s.Settings.BackupOriginals = true;
        s.Settings.BackupFolder = Path.Combine(s.Data, "originals");
        var w = await s.Start();
        w.NotesList.SelectedItem = name;
        Button? Offer(string key) => w.AudioActions.Children.OfType<Button>().FirstOrDefault(l => Ui.Texts(l).Contains(Strings.Get(key)));
        await Ui.Until(() => w.AudioActions.IsEffectivelyVisible && Offer("DenoiseNow") != null, "removing noise is offered");
        Ui.Click(Offer("DenoiseNow")!);
        await Ui.Until(() => w.RestoreAudio.IsEffectivelyVisible && w.AudioActions.IsEffectivelyEnabled, "the noise is removed");
        Assert.Null(Offer("DenoiseNow"));
        Assert.True(LinuxAudioTools.History.Read(path) is { Denoised: true, Normalized: false, Trimmed: false, Original: not null });
        var (seconds, noise, speech) = NoiseAndSpeech(path);
        Assert.InRange(seconds, 10.99, 11.01);
        Assert.True(noise < 0.0005 && speech > 0.045, $"noise {noise}, speech {speech}");

        Ui.Click(Offer("NormalizeNow")!);
        await Ui.Until(() => LinuxAudioTools.History.Read(path) is { Denoised: true, Normalized: true } && w.AudioActions.IsEffectivelyEnabled, "the volume is normalized as well");
        (_, noise, speech) = NoiseAndSpeech(path);
        Assert.True(speech > 0.1 && noise < speech * 0.04 / 5, $"noise {noise}, speech {speech}");

        Ui.Click(w.RestoreAudio);
        await Ui.Until(() => Offer("DenoiseNow") != null && w.AudioActions.IsEffectivelyEnabled, "the original is back");
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    /// <summary>The dots stand between entries on the same row only, however wide the window is.</summary>
    [Fact] public void No_row_above_the_title_begins_or_ends_with_a_dot() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.AudioActions.IsEffectivelyVisible, "the recording is measured", 30);
        AudioActionItem Done(string key) => new(Strings.Get(key), null);
        var (beside, below, wrapped) = (false, false, false);
        AudioActionItem[] few = [Done("Normalized"), Done("Trimmed")], all = [Done("Declicked"), new(Strings.Get("DenoiseNow"), () => { }), .. few];
        var date = w.MetaText.Text;
        foreach (var items in new[] { few, all })
        {
            // The room beside the date is that of the longest line, so on the narrow screen of a build machine only a short date leaves it.
            w.MetaText.Text = items == few ? "0:12" : date;
            w.ListColumn.Width = new GridLength(items == few ? 260 : 340);
            ((IMainView)w).ShowAudioActions(items, canRestore: true);
            for (var width = 1500; width >= w.MinWidth; width -= 20)
            {
                w.Width = width;   // no wider than the screen, whatever is asked for
                await Ui.Settle();
                Check(w.NoteLine); Check(w.AudioActions);
                if (w.NoteLine.RowCount == 1 && !beside) { beside = true; Assert.Single(w.NoteLine.Dots); Picture(w, "audio-line-beside"); }
                if (w.NoteLine.RowCount == 2 && w.AudioActions.RowCount == 1 && items == all && !below) { below = true; Assert.Empty(w.NoteLine.Dots); Picture(w, "audio-line-below"); }
                if (w.AudioActions.RowCount > 1 && !wrapped) { wrapped = true; Assert.Empty(w.NoteLine.Dots); Picture(w, "audio-line-wrapped"); }
            }
        }
        Assert.True(beside && below && wrapped, $"beside {beside}, below {below}, wrapped {wrapped}");

        static void Check(DotLine line)
        {
            Rect Place(Control e) => new(e.TranslatePoint(new Point(), line)!.Value, e.Bounds.Size);
            var all = line.Children.Cast<Control>().Where(c => c.IsEffectivelyVisible).ToList();
            var entries = all.Where(c => !DotLine.GetJoined(c)).Select(Place).ToList();
            var found = 0;
            for (var i = 1; i < entries.Count; i++)
            {
                var (a, b) = (entries[i - 1], entries[i]);
                if (b.Left < a.Right) { Assert.Equal(0, b.Left, 1.0); continue; }   // a new row
                found++;
                Assert.Contains(line.Dots, d => d.X >= a.Right - 1 && d.X < b.Left && d.Y < a.Bottom && d.Y > a.Top - 2);
            }
            Assert.Equal(found, line.Dots.Count);
            // The restore button never stands alone on a row.
            foreach (var button in all.Where(DotLine.GetJoined).Select(Place)) Assert.True(button.Left >= entries[^1].Right - 1 && button.Top < entries[^1].Bottom);
        }
    });

    /// <summary>From the first picture of a note on, everything above its transcript stands where it stays, whether the recording was measured before or not.</summary>
    [Fact] public void Nothing_above_the_transcript_moves_when_a_note_is_opened() => app.Run(async () =>
    {
        foreach (var look in new[] { "classic", "modern" })
        {
            using var s = new Session(app);
            s.Settings.Look = look;
            Theme.Apply("dark", look);
            // One with silence to trim (an offer more than the other), one without.
            var quiet = s.Note(Dentist);
            var loud = Milk;
            File.WriteAllText(Path.Combine(s.Folder, loud + ".txt"), "Some words.");
            Wav.WriteTone(Path.Combine(s.Folder, loud + ".wav"), 5, 16_000);
            LinuxAudioTools.History.Mark(Path.Combine(s.Folder, loud + ".wav"), normalized: true, declicked: true);
            var w = await s.Start();
            foreach (var width in new[] { 1000, 860 })
            {
                w.Width = width;
                await Ui.Settle();
                foreach (var (name, first) in new[] { (quiet, width == 1000), (loud, width == 1000), (quiet, false), (loud, false) })
                {
                    var places = new List<string>();
                    void Watch(object? sender, EventArgs e)
                    {
                        if (w.NotesList.SelectedItem as string != name || !w.TitleBox.IsEffectivelyVisible) return;
                        string Of(Control f) { var p = f.TranslatePoint(new Point(), w)!.Value; return $"{p.X:0},{p.Y:0}"; }
                        var line = look == "modern" ? (Panel)w.AudioChips : w.AudioActions;
                        // The entries count from the moment they are seen.
                        var entries = line.IsEffectivelyVisible && !DotLine.GetUnseen(w.AudioPlace) ? line.Children.Where(Ui.Seen).Select(Of).ToArray() : [];
                        var place = $"date {Of(w.MetaText)} title {Of(w.TitleBox)} text {Of(w.TranscriptBox)} line {string.Join(" ", entries)}";
                        if (places.Count == 0 || places[^1] != place) places.Add(place);
                    }
                    w.NotesList.SelectedItem = name;
                    w.UpdateLayout();
                    Watch(null, EventArgs.Empty);
                    // Measured before: the whole line is there at once.
                    if (!first) Assert.True(look == "modern" ? w.AudioChips.Children.Count > 0 : w.AudioActions.IsEffectivelyVisible && !DotLine.GetUnseen(w.AudioPlace), $"{look} {name}: the line is not there at once");
                    w.LayoutUpdated += Watch;
                    await Ui.Until(() => look == "modern" ? w.AudioChips.Children.Count > 0 : w.AudioActions.IsEffectivelyVisible && !DotLine.GetUnseen(w.AudioPlace), "the recording is measured", 30);
                    await Task.Delay(150);   // the check of the whole file, which runs in the background
                    w.UpdateLayout();
                    w.LayoutUpdated -= Watch;
                    Watch(null, EventArgs.Empty);
                    // The line may come once, in one piece; the date, the title and the text never move.
                    Assert.Single(places.Select(p => p[..p.IndexOf(" line")]).Distinct());
                    Assert.True(places.Select(p => p[(p.IndexOf(" line") + 5)..].Trim()).Where(l => l.Length > 0).Distinct().Count() == 1, $"{look} {name}: " + string.Join(" | ", places));
                    if (look == "classic") Picture(w, $"audio-line-{width}-{(name == quiet ? "offers" : "done")}");
                }
            }
        }
    });

    [Fact] public void The_bin_of_the_recording_page_asks_first() => app.Run(async () =>
    {
        using var s = new Session(app);
        var w = await s.Start();
        Ui.Click(w.RecordBtn);
        await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
        s.Platform.Recorder.Speak(2);
        var asked = "";
        var question = Ui.Expect<ConfirmWindow>(d => { asked = string.Join(" ", Ui.Texts(d)); Ui.Click(Ui.ButtonWith(d, Strings.Get("DiscardChanges"))); });
        Ui.Click(w.RecordDiscardBtn);
        await question.Done();
        Assert.Contains(Strings.Get("DiscardRecording"), asked);
        await Ui.Until(() => !w.RecordPage.IsEffectivelyVisible, "the page is gone");
        Assert.Empty(s.Files());
    });

    [Fact] public void The_sound_quality_sets_both_values_and_becomes_custom_when_one_is_changed() => app.Run(async () =>
    {
        using var s = new Session(app);
        var w = await s.Start();
        var opened = Ui.Expect<SettingsSheet>(d =>
        {
            d.ShowPage(2); d.UpdateLayout();
            ComboBox quality = Ui.Field<ComboBox>(d, "QualityBox"), rate = Ui.Field<ComboBox>(d, "SampleRateBox"), bits = Ui.Field<ComboBox>(d, "BitRateBox");
            string Picked(ComboBox box) => (string)((ComboBoxItem)box.SelectedItem!).Tag!;
            Assert.Equal(("medium", "44100", "128000"), (Picked(quality), Picked(rate), Picked(bits)));
            Ui.Choose(quality, "high");
            Assert.Equal(("48000", "160000"), (Picked(rate), Picked(bits)));
            Ui.Choose(bits, "192000");
            Assert.Equal("custom", Picked(quality));
            Assert.Contains(SettingsForm.SizeNote(192_000), Ui.Texts(d));
            Ui.Click(d.OkBtn);
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        Assert.Equal((48_000, 192_000), (s.Saved().RecordSampleRate, s.Saved().RecordBitRate));
    });

    [Fact] public void The_list_runs_on_below_the_record_button_and_its_last_entry_scrolls_past_it() => app.Run(async () =>
    {
        using var s = new Session(app);
        var names = Enumerable.Range(1, 28).Select(day => s.Note($"2026-11-{day:00} 0900 - Note {day}", audio: false)).ToArray();
        var w = await s.Start();
        var list = w.NotesList;
        var scroller = Ui.All<ScrollViewer>(list).First();
        double Bottom(Control e, double height) => e.TranslatePoint(new Point(0, height), w)!.Value.Y;
        var button = w.RecordBtn.TranslatePoint(new Point(0, 0), w)!.Value;
        // At the top: entries are drawn, and can be clicked, down to the status bar on both sides of the button.
        Assert.InRange(Bottom(list, list.Bounds.Height) - Bottom(scroller, scroller.Viewport.Height), 0, 2);   // the list has a hairline of its own
        Assert.True(Bottom(list, list.Bounds.Height) >= button.Y + w.RecordBtn.Bounds.Height + 17, "the list reaches below the button");
        bool OnRow(Point p)
        {
            return (w.InputHitTest(p) as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null;
        }
        var beside = Enumerable.Range(0, 12).Select(i => new Point(button.X - 30, button.Y + i * 5)).ToArray();
        Assert.Contains(beside, OnRow);
        if (Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            Ui.Shot(w, Path.Combine(shots, "main-list-top.png"));
        }
        // At the end: the last entry stands above the button, also after the one that was last is gone.
        async Task LastIsClear(string last)
        {
            scroller.ScrollToEnd();
            await Ui.Until(() => { scroller.ScrollToEnd(); list.UpdateLayout(); return scroller.Offset.Y >= (scroller.Extent.Height - scroller.Viewport.Height) - 1; }, "the list is at its end");
            await Ui.Settle();
            Assert.Equal(last, list.Items[^1]);
            var row = s.Row(last);
            Assert.True(Bottom(row, row.Bounds.Height) <= button.Y, $"\"{last}\" ends at {Bottom(row, row.Bounds.Height)}, the button begins at {button.Y}");
            Assert.Single(Ui.All<ListBoxItem>(list), r => r.Margin.Bottom > 0);
        }
        await LastIsClear(names[0]);
        if (Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } end) Ui.Shot(w, Path.Combine(end, "main-list-end.png"));
        ((IMainView)w).SetNotes(names.Skip(1).Reverse().ToList());
        await Ui.Until(() => list.Items.Count == 27, "the entry is gone");
        await LastIsClear(names[1]);
    });

    [Fact] public void Without_a_microphone_there_is_no_record_button_and_no_room_for_it() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Platform.Recorder.Connected = false;
        var names = Enumerable.Range(1, 28).Select(day => s.Note($"2026-11-{day:00} 0900 - Note {day}", audio: false)).ToArray();
        var w = await s.Start();
        await Ui.Until(() => !w.RecordBtn.IsEffectivelyVisible, "the button is not there");
        var scroller = Ui.All<ScrollViewer>(w.NotesList).First();
        async Task<double> RoomAtTheEnd()
        {
            await Ui.Until(() => { scroller.ScrollToEnd(); w.NotesList.UpdateLayout(); return scroller.Offset.Y >= (scroller.Extent.Height - scroller.Viewport.Height) - 1; }, "the list is at its end");
            await Ui.Settle();
            return s.Row(names[0]).Margin.Bottom;
        }
        Assert.Equal(0, await RoomAtTheEnd());
        if (Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            Ui.Shot(w, Path.Combine(shots, "main-no-microphone.png"));
        }

        s.Platform.Recorder.Connected = true;
        await Ui.Until(() => w.RecordBtn.IsEffectivelyVisible, "the button comes with the microphone");
        Assert.Equal(NoteListBox.RecordRoom, await RoomAtTheEnd());

        // Unplugged while it records: the page keeps its buttons, and the recording is saved.
        Ui.Click(w.RecordBtn);
        await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
        s.Platform.Recorder.Speak(2);
        s.Platform.Recorder.Connected = false;
        await Ui.Until(() => !w.RecordBtn.IsEffectivelyVisible, "the button is gone");
        Assert.True(w.RecordPage.IsEffectivelyVisible && w.RecordStopBtn.IsEffectivelyVisible && w.RecordStopBtn.IsEffectivelyEnabled);
        Ui.Click(w.RecordStopBtn);
        await Ui.Until(() => s.Files().Length == 29 && !w.RecordPage.IsEffectivelyVisible, "the recording is saved and the page is gone", 30);
        Assert.False(w.RecordBtn.IsEffectivelyVisible);
    });

    /// <summary>The waveform draws frames only while the bars run, and never while it cannot be seen.</summary>
    [Fact] public void The_recording_waveform_rests_in_a_pause_and_out_of_sight() => app.Run(async () =>
    {
        var meter = new LevelMeter { Width = 400, Height = 64 };
        var window = new Window { Content = meter, Width = 500, Height = 200, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        try
        {
            await Ui.Until(() => meter.IsVisible, "the waveform is shown");
            meter.Show([0.1f, 0.2f, 0.1f], 3, animate: true);
            Assert.True(meter.Moving);
            await Ui.Until(() => !meter.Moving, "the bars have run in and stand still");
            meter.Show([0.1f, 0.2f, 0.1f], 3, animate: true);   // the same again: a pause
            Assert.False(meter.Moving);
            meter.Show([0.1f, 0.2f, 0.1f, 0.3f], 4, animate: true);
            Assert.True(meter.Moving);
            meter.IsVisible = false;
            await Ui.Until(() => !meter.Moving, "a hidden waveform stands still");
            meter.Show([0.1f, 0.2f, 0.1f, 0.3f, 0.3f], 5, animate: true);
            Assert.False(meter.Moving);
        }
        finally { window.Close(); }
    });

    /// <summary>The benchmark window while it measures and after it, with made-up times of a 4 GB card; kept as pictures too.</summary>
    [Fact] public void The_benchmark_window_shows_times_and_what_cannot_be_measured() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        var models = Directory.CreateDirectory(Path.Combine(s.Data, "models")).FullName;
        foreach (var t in new[] { SpeechModel.Tiny, SpeechModel.Small, SpeechModel.LargeV3Turbo, SpeechModel.ParakeetV3 })
            using (var f = File.Create(Path.Combine(models, WhisperTranscriber.FileName(t)))) f.SetLength(WhisperTranscriber.MinBytes(t));
        foreach (var (theme, look, language) in new[] { ("dark", "classic", "de"), ("light", "modern", "en") })
        {
            Theme.Apply(theme, look); Strings.Language = language;
            var go = new TaskCompletionSource();
            RunBenchmark run = async (all, _, report, ct) =>
            {
                Assert.Equal(["tiny", "small", "large-v3-turbo", "parakeet-v3"], all.Select(m => m.Id));
                void Say(string id, WhisperDevice d, BenchmarkResult r) => report(WhisperModels.Get(id), d, r);
                Say("tiny", WhisperDevice.Gpu, new(BenchmarkState.Done, 0.4, 1.1, 390));
                Say("small", WhisperDevice.Gpu, new(BenchmarkState.Running));
                await go.Task;
                Say("small", WhisperDevice.Gpu, new(BenchmarkState.Done, 1.3, 3.2, 980));
                Say("large-v3-turbo", WhisperDevice.Gpu, new(BenchmarkState.Done, 2.9, 9.7, 2150));
                Say("parakeet-v3", WhisperDevice.Gpu, new(BenchmarkState.NoRoom));
                Say("tiny", WhisperDevice.Cpu, new(BenchmarkState.Done, 2.1, 0.3));
                Say("small", WhisperDevice.Cpu, new(BenchmarkState.Done, 18.4, 0.9));
                Say("large-v3-turbo", WhisperDevice.Cpu, new(BenchmarkState.Slow, 0, 4.2));
                Say("parakeet-v3", WhisperDevice.Cpu, new(BenchmarkState.Done, 4.2, 1.6));
                return true;
            };
            var w = new BenchmarkWindow(new BenchmarkForm(models, new GpuInfo("NVIDIA GeForce GTX 970", 4096), "auto", run), models, () => (new HashSet<string> { "large-v3-turbo" }, false));
            w.Show();
            await Ui.Until(() => w.IsLoaded, "the window is shown");
            Assert.Equal(3, Ui.All<Button>(w).Count(b => Equals(b.Content, Strings.Get("BenchmarkDownload"))));   // base, medium and Large v3 are not here
            Ui.Click(w.StartBtn);
            await Ui.Settle();
            Assert.Contains(Strings.Get("BenchmarkRunning"), Ui.Texts(w));
            Assert.Equal(Strings.Get("Cancel"), w.StartBtn.Content);
            Picture(w, $"benchmark-running-{look}-{theme}-{language}");
            go.SetResult();
            await Ui.Until(() => Equals(w.StartBtn.Content, Strings.Get("BenchmarkStart")), "it has ended");
            await Ui.Settle();
            var texts = Ui.Texts(w).ToList();
            Assert.Contains(Strings.Get("BenchmarkTooBig"), texts);
            Assert.Contains(Strings.Get("BenchmarkNoRoom"), texts);
            Assert.Contains(language == "de" ? "6,2 s" : "6.2 s", texts);
            Picture(w, $"benchmark-done-{look}-{theme}-{language}");
            w.Close();
        }
    });

    [Fact] public void Closing_the_benchmark_window_ends_its_run_first() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        var models = Directory.CreateDirectory(Path.Combine(s.Data, "models")).FullName;
        using (var f = File.Create(Path.Combine(models, WhisperTranscriber.FileName(SpeechModel.Tiny)))) f.SetLength(WhisperTranscriber.MinBytes(SpeechModel.Tiny));
        var (stopped, end, closed) = (false, new TaskCompletionSource<bool>(), false);
        var w = new BenchmarkWindow(new BenchmarkForm(models, null, "auto", (_, _, _, ct) => { ct.Register(() => stopped = true); return end.Task; }), models, () => (new HashSet<string>(), false));
        w.Closed += (_, _) => closed = true;
        w.Show();
        await Ui.Until(() => w.IsLoaded, "the window is shown");
        Ui.Click(w.StartBtn);
        w.Close();
        Assert.True(stopped);
        Assert.False(closed);
        Assert.Equal(Strings.Get("Cancelling"), w.StartBtn.Content);
        end.SetResult(true);
        await Ui.Until(() => closed, "it closes when the run has ended");
    });

    /// <summary>The notice about an empty Google account asks only with a question, and "Not now" is a no.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public void The_notice_about_missing_Gemini_credit_answers(bool ask, bool click, bool expected) => app.Run(async () =>
    {
        using var s = new Session(app);
        var w = await s.Start();
        var question = ask ? Strings.Get("GeminiCreditAsk", Strings.Get("FallbackTaskTranscription")) : null;
        var opened = Ui.Expect<GeminiCreditWindow>(d =>
        {
            d.UpdateLayout();
            Assert.Same(w, d.Owner);
            var texts = Ui.Texts(d).ToList();
            Assert.Contains(Strings.Get("GeminiCreditWhy"), texts);
            Assert.Contains(Strings.Get("GeminiCreditStep3"), texts);
            Assert.Equal(ask, question != null && texts.Contains(question));
            Assert.Equal(ask ? 2 : 1, Ui.All<Button>(d).Count(b => b.MinWidth > 0));
            Ui.Click(Ui.All<Button>(d).First(b => click ? b.IsDefault : b.IsCancel));
        });
        Assert.Equal(expected, await ((IMainView)w).ShowGeminiCreditAsync(question));
        await opened.Done();
    });
}
