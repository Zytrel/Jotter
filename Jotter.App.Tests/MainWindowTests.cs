using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Jotter.Local;
using Jotter.Tests;
using AutomationProperties = System.Windows.Automation.AutomationProperties;

namespace Jotter.App.Tests;

/// <summary>
/// The main window as a person uses it: the real window is opened on a folder of test notes and clicked, typed into and
/// closed. What Jotter does behind the window has its own tests without a window (MainPresenterTests); these make sure the
/// window, its controls and its dialogs are really connected to it.
/// </summary>
[Collection(WpfCollection.Name)]
public class MainWindowTests(WpfApp app)
{
    const string Dentist = "2026-12-03 0505 - Dentist call";
    const string Milk = "2026-12-04 1830 - Buy milk";

    static int Seconds(string time) { var parts = time.Split(':'); return int.Parse(parts[0]) * 60 + int.Parse(parts[1]); }

    // ---- One run at a time ----

    /// <summary>The same as in MainPresenterTests, with the real tray icon: Windows delivers a click on it even while the start of a run waits.</summary>
    [Fact] public void Opening_the_window_while_a_run_starts_does_not_start_a_second_one() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note("2026-12-05 0712 - Length read at the start");
        s.Settings.AutoTranscribe = true; s.Settings.StartInTray = true; s.Settings.CloseAction = "tray";
        s.Settings.Drive = new DriveSettings { Enabled = true, RefreshTokenProtected = "x", ClientId = "client", TokenClientId = "client", FolderId = "folder" };
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var view = new FakeView();
        var platform = new FakePlatform(s.Data);
        var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        var p = view.Presenter = new MainPresenter(view, platform, new WpfUiThread(ui), s.Settings, s.Data,
            (_, history) => new DriveClient(_ => gate.Task, new HttpClient(new Offline())) { AudioHistory = history });
        p.Init();
        using var tray = new NotifyIconTray();
        tray.Activated += p.ShowFromTray;
        var trayWindow = TrayWindow(tray);
        var openedMeanwhile = false;
        platform.Player.Reading = () =>
        {
            platform.Player.Reading = null;
            Thread.Sleep(300);   // the run starts and waits for this
            SendNotifyMessage(trayWindow, 0x0400 + 1024, 0, 0x0202);   // what the taskbar sends for a left click
            Thread.Sleep(700);
            openedMeanwhile = view.IsVisible;
        };
        var start = p.LoadedAsync();
        Assert.True(openedMeanwhile, "The click did not arrive while the start of the run waited: this test shows nothing any more");
        Assert.Equal(1, view.DriveSyncs);
        gate.SetResult("token");
        await start;
        Assert.DoesNotContain(view.Strip, x => x.StartsWith("problem"));
        p.Closed();
    });

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendNotifyMessageW")]
    static extern bool SendNotifyMessage(nint window, uint message, nint wParam, nint lParam);

    /// <summary>The hidden window of the tray icon, which the taskbar tells about clicks. Windows Forms keeps it to itself.</summary>
    static nint TrayWindow(NotifyIconTray tray)
    {
        var icon = Ui.Field<System.Windows.Forms.NotifyIcon>(tray, "icon");
        return Ui.Field<System.Windows.Forms.NativeWindow>(icon, "_window").Handle;
    }

    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound) { Content = new StringContent("{}") });
    }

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
        Assert.Equal(Visibility.Visible, w.EmptyPage.Visibility);
        Assert.Equal(Visibility.Collapsed, w.NotePage.Visibility);
        Assert.Equal(Visibility.Collapsed, w.ProgressStrip.Visibility);
        Assert.Equal(Visibility.Collapsed, w.DriveCloudHost.Visibility);   // no Google Drive: no cloud
        Assert.Equal(Visibility.Collapsed, w.Scrim.Visibility);
        // The rows are drawn with their titles, and the three lights say what they stand for.
        Assert.Contains(Ui.Texts(s.Row(Milk)), t => t.Contains("Buy milk"));
        Assert.Contains(Ui.Texts(s.Row(Dentist)), t => t.Contains("Dentist call"));
        Assert.All(new[] { w.CpuLight, w.GpuLight, w.CloudLight }, light => Assert.False(string.IsNullOrEmpty(light.ToolTip as string)));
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
        Assert.Equal(Visibility.Visible, w.NotePage.Visibility);
        Assert.Equal(Visibility.Collapsed, w.EmptyPage.Visibility);
        Assert.Equal("Dentist call", w.TitleBox.Text);
        Assert.Equal("Call the dentist tomorrow.", w.TranscriptBox.Text);
        Assert.False(w.TranscriptBox.IsReadOnly);
        Assert.StartsWith("2026-12-03  ·  05:05", w.MetaText.Text);
        Assert.True(w.PlayBtn.IsEnabled && w.BackBtn.IsEnabled && w.ForwardBtn.IsEnabled && w.SpeedBtn.IsEnabled);
        Assert.True(w.DeleteBtn.IsEnabled && w.InfoBtn.IsEnabled && w.RetranscribeBtn.IsEnabled);
        await Ui.Until(() => w.TotalText.Text == "0:12", "the length of the recording is shown");
        Assert.EndsWith("0:12", w.MetaText.Text);
        await Ui.Until(() => w.Wave.Peaks != null, "the waveform is measured");

        // A transcript without its recording can be read, not played.
        w.NotesList.SelectedItem = Milk;
        Assert.Equal("Only the text is left.", w.TranscriptBox.Text);
        Assert.Equal(Strings.Get("TranscriptOnly"), w.MetaText.Text);
        Assert.False(w.PlayBtn.IsEnabled || w.BackBtn.IsEnabled || w.SpeedBtn.IsEnabled);
        Assert.True(w.RetranscribeBtn.IsEnabled);
    });

    [Fact] public void Save_changes_saves_an_edited_transcript_and_another_note_asks_first() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentis."); s.Note(Milk, "Buy milk.");
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        Assert.Equal(Visibility.Collapsed, w.TranscriptSaveBtn.Visibility);   // showing a transcript is no edit
        w.TranscriptBox.Text = "Call the dentist.";
        Assert.Equal(Visibility.Visible, w.TranscriptSaveBtn.Visibility);
        Assert.Equal(Strings.Get("SaveChanges"), w.TranscriptSaveBtn.Content);
        Assert.Equal(Visibility.Collapsed, w.TitleSaveBtn.Visibility);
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
        Assert.Equal(Visibility.Collapsed, w.TranscriptSaveBtn.Visibility);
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
        Assert.Equal(Visibility.Collapsed, w.TranscriptSaveBtn.Visibility);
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
            Shot(w, (FrameworkElement)w.Marks.Parent, Path.Combine(shots, $"transcript-marks-{theme}.png"));
        }

        // Beside a passage nothing happens, and neither when the mouse was dragged.
        w.Marks.Press(new Point(2, 2), true); w.Marks.Release(new Point(2, 2));
        w.Marks.Press(first, true); w.Marks.Release(new Point(first.X + 30, first.Y));
        Assert.Equal(text, w.TranscriptBox.Text);
        Assert.Equal(Visibility.Collapsed, w.TranscriptSaveBtn.Visibility);

        w.Marks.Press(first, true); w.Marks.Release(first);
        Assert.Equal(text.Replace(" („Montagsrunte“?)", ""), w.TranscriptBox.Text);
        Assert.Equal(Visibility.Visible, w.TranscriptSaveBtn.Visibility);   // an edit like typing: saved by the button only
        Assert.Equal(text, s.Text(Dentist));
        Assert.Equal(-1, w.Marks.Hovered);

        // The other passage was not corrected: the heard word stays. Undo brings the mark back.
        await Ui.Until(() => w.Marks.Passages.Count == 1 && w.Marks.PointOf(0) != null, "the lines follow the text");
        var second = w.Marks.PointOf(0)!.Value;
        w.Marks.Press(second, true); w.Marks.Release(second);
        Assert.EndsWith("mit Frau Kowalke sprechen.", w.TranscriptBox.Text);
        Assert.Null(w.Marks.PointOf(0));
        Assert.True(w.TranscriptBox.Undo());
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
            var text = box.Text;
            for (var i = 0; i < w.Marks.Passages.Count; i++)
            {
                var p = w.Marks.Passages[i];
                var (first, last) = (box.GetRectFromCharacterIndex(p.Start), box.GetRectFromCharacterIndex(p.End - 1, true));
                if (first.IsEmpty || last.IsEmpty || last.Bottom < 0) continue;
                if (first.Top > box.ActualHeight) break;
                var (from, to) = (first, first);
                void Add() { if (!to.IsEmpty && to.X > from.X) lines.Add((i, new Rect(from.X, from.Y, to.X - from.X, from.Height))); }
                for (var c = p.Start; c < p.End; c++)
                {
                    if (char.IsWhiteSpace(text[c])) continue;
                    var left = box.GetRectFromCharacterIndex(c);
                    if (left.IsEmpty) continue;
                    if (Math.Abs(left.Top - from.Top) > 1) { Add(); from = left; }
                    to = box.GetRectFromCharacterIndex(c, true);
                }
                Add();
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
            catch (TimeoutException) { Assert.Fail($"Window {width} wide, box {box.ActualWidth:0}: drawn {Show(w.Marks.Lines)}; by letter {Show(ByLetter())}"); }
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
        Assert.Equal(Visibility.Collapsed, w.NoResults.Visibility);   // a quick read shows nothing in between
        await Ui.Until(() => w.NoResults.Visibility == Visibility.Visible, "\"Working\" shows after a moment");
        Assert.Equal(Strings.Get("ListReading"), w.NoResults.Text);
        ((IMainView)w).ShowListHeader(0, true, false);
        Assert.Equal((Visibility.Visible, Strings.Get("NoNotesFound")), (w.NoResults.Visibility, w.NoResults.Text));
        ((IMainView)w).ShowListHeader(0, false, false);
        Assert.Equal(Visibility.Collapsed, w.NoResults.Visibility);
    });

    [Fact] public void The_search_box_filters_the_list() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Ask about the appointment."); s.Note(Milk, "And bread.");
        var w = await s.Start();
        Assert.Equal(Visibility.Visible, w.SearchHint.Visibility);
        w.SearchBox.Text = "BREAD";
        Assert.Equal(Visibility.Collapsed, w.SearchHint.Visibility);
        await Ui.Until(() => s.Listed().SequenceEqual([Milk]), "the list shows what the search finds");
        w.SearchBox.Text = "nothing like it";
        await Ui.Until(() => w.NoResults.Visibility == Visibility.Visible, "\"nothing found\" shows");
        Assert.Empty(s.Listed());
        Ui.Click(w.SearchClearBtn);
        Assert.Equal("", w.SearchBox.Text);
        await Ui.Until(() => s.Listed().SequenceEqual([Milk, Dentist]), "the whole list is back");
        Assert.Equal(Visibility.Collapsed, w.NoResults.Visibility);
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
        Assert.NotEqual(Visibility.Visible, star.Visibility);   // no star, no mouse over the entry
        Ui.Click(star, mustBeVisible: false);
        await Ui.Until(() => NoteRows.IsStarred(Dentist), "the star is set");
        await Ui.Until(() => star.Visibility == Visibility.Visible, "the star shows");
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
        Assert.Equal(Strings.Get("StarredOnly"), w.StarFilter.ToolTip);
        Assert.True(w.UnreadFilter.TranslatePoint(new Point(), w).X < w.StarFilter.TranslatePoint(new Point(), w).X);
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
        Assert.Equal(Strings.Get("FilterLongTip"), w.LongFilter.ToolTip);
        double Left(UIElement e) => e.TranslatePoint(new Point(), w).X;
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
                    var parts = new FrameworkElement[] { w.ListHeader, w.CountText, w.UnreadFilter, w.StarFilter, w.LongFilter, w.AddAudioBtn }.Where(e => e.IsVisible).ToList();
                    for (var i = 0; i < parts.Count; i++)
                    {
                        var left = parts[i].TranslatePoint(new Point(), w.ListHead).X;
                        var end = i + 1 < parts.Count ? parts[i + 1].TranslatePoint(new Point(), w.ListHead).X : w.ListHead.ActualWidth;
                        Assert.True(left >= 0 && left + parts[i].ActualWidth <= end + 0.5, $"{parts[i].Name} at {width}, {unread} unread, {language}");
                    }
                    // Neither text is cut: each has the width it asks for without a limit.
                    foreach (var text in new[] { w.ListHeader, w.UnreadText }.Where(t => t.IsVisible))
                    {
                        var free = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                        free.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        Assert.True(text.ActualWidth >= free.DesiredSize.Width - 0.5, $"\"{text.Text}\" at {width}, {language}");
                    }
                    Assert.Equal(width > 260, w.ListHeader.IsVisible);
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
        Assert.Contains(Dentist + ".wav", app.Trash.Removed);   // into the recycle bin, not deleted for good
        Assert.Empty(s.Listed());
        Assert.Equal(Visibility.Visible, w.EmptyPage.Visibility);
    });

    [Fact] public void The_bin_of_a_list_entry_deletes_that_note_and_leaves_the_open_one() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        var bin = s.Bin(Milk);
        // Without the mouse over the entry it is not drawn, but it keeps its room: the title must not move when it shows up.
        Assert.Equal(Visibility.Hidden, bin.Visibility);
        Assert.Equal(Strings.Get("Delete"), bin.ToolTip);
        Assert.True(RowBin.GetRoomOpen(bin));
        // The star comes first, the bin after it.
        Assert.True(s.Star(Milk).TranslatePoint(new Point(), w).X < bin.TranslatePoint(new Point(), w).X);
        var asked = "";
        var question = Ui.Expect<ConfirmWindow>(d => { asked = string.Join(" ", Ui.Texts(d)); Ui.Click(Ui.All<Button>(d).First(b => b.IsDefault)); });
        Ui.Click(bin, mustBeVisible: false);
        await question.Done();
        Assert.Contains(Milk, asked);
        await Ui.Until(() => s.Files().Length == 2, "the note of that entry is removed");
        Assert.Contains(Milk + ".wav", app.Trash.Removed);
        Assert.Equal([Dentist], s.Listed());
        Assert.Equal(Dentist, w.NotesList.SelectedItem);
        Assert.Equal(Visibility.Collapsed, w.EmptyPage.Visibility);

        // A star keeps the bin away, and a click that still arrives is answered with a hint.
        Ui.Click(s.Star(Dentist), mustBeVisible: false);
        await Ui.Until(() => NoteRows.IsStarred(Dentist), "the star is set");
        // Its room closes too, so the star sits at the right edge of the entry.
        await Ui.Until(() => !RowBin.GetRoomOpen(s.Bin(Dentist)), "the room of the bin closes");
        Assert.Equal(Visibility.Hidden, s.Bin(Dentist).Visibility);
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
        string[] Headings() => w.NotesList.Items.Groups!.Cast<System.Windows.Data.CollectionViewGroup>().Select(g => (string)g.Name).ToArray();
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
        double Top(string name) => s.Row(name).TranslatePoint(new Point(), w.NotesList).Y;
        var (offset, above, own) = (scroller.VerticalOffset, Top(notes[19]), Top(notes[20]));
        Assert.True(offset > 0);
        var before = (s.Row(notes[19]), s.Row(notes[18]));
        Ui.Click(w.DeleteBtn);
        await Ui.Until(() => s.Listed().Length == 39, "the open note is gone from the list");
        await Ui.Settle();
        Assert.Same(before.Item1, s.Row(notes[19]));
        Assert.Same(before.Item2, s.Row(notes[18]));
        Assert.Equal(offset, scroller.VerticalOffset, 1.0);
        Assert.Equal(above, Top(notes[19]), 1.0);
        Assert.Equal(own, Top(notes[21]), 1.0);
        Assert.Null(w.NotesList.SelectedItem);
        Assert.Equal(Visibility.Visible, w.EmptyPage.Visibility);

        // A new note goes in at its place, under a heading of its own again.
        var late = s.Note(today + " 0910 - Late");
        Ui.Click(w.DriveRefresh);
        await Ui.Until(() => s.Listed().Length == 40, "the new note is listed");
        Assert.Equal([late, .. notes.Where(n => n != notes[20])], s.Listed());
        Assert.Equal(2, Headings().Length);
        Assert.Equal(Strings.Get("GroupToday"), Headings()[0], ignoreCase: true);
        Assert.Same(before.Item1, s.Row(notes[19]));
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
        Assert.Equal(Visibility.Visible, w.MessageBar.Visibility);
        Assert.Equal(Strings.Get("NoteDeleted", "Dentist call"), w.BarText.Text);
        await Ui.Settle();
        Picture(w, "undo");
        // The bar stands above the record button, not over it.
        Assert.True(w.MessageBar.TranslatePoint(new Point(0, w.MessageBar.ActualHeight), w).Y <= w.RecordBtn.TranslatePoint(new Point(), w).Y);
        Ui.Click(w.BarUndo);
        await Ui.Until(() => s.Listed().Length == 2, "the note is back");
        Assert.Equal(Dentist, w.NotesList.SelectedItem);
        Assert.Equal("Call the dentist.", w.TranscriptBox.Text);
        Assert.Equal(Visibility.Collapsed, w.MessageBar.Visibility);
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
        var drop = Ui.Drop(w.TranscriptBox, new DataObject(DataFormats.FileDrop, new[] { outside }));
        Assert.True(drop.Handled);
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
            Ui.All<RadioButton>(d).Single(r => (TranscribeWay)r.Tag == TranscribeWay.Off).IsChecked = true;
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
        var text = w.TranscriptBox.Text;
        TextPassage Passage(int i) { var at = text.IndexOf(sentences[i], StringComparison.Ordinal); return new(at, at + sentences[i].Length); }
        view.ShowHeard(Passage(0));
        await Ui.Settle();
        Assert.NotEmpty(w.Heard.Lines);
        Picture(w, "heard");
        Assert.Equal(0, w.TranscriptBox.VerticalOffset);
        view.ShowHeard(Passage(59));   // out of sight: the text goes along
        await Ui.Until(() => w.TranscriptBox.VerticalOffset > 0, "the text scrolls to the passage");
        view.ShowHeard(null);
        Assert.Empty(w.Heard.Lines);
    });

    /// <summary>For a look without a Windows PC at hand: see "Keep the window pictures" in build.yml.</summary>
    void Picture(Window w, string name)
    {
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        Shot(w, (FrameworkElement)w.Content, Path.Combine(shots, name + ".png"));
    }

    static readonly string[] Themes = ["Dark", "Light", "Classic", "Modern", "ModernDark", "ModernLight"];

    [Fact] public void The_themes_and_looks_define_the_same_names() => app.Run(() =>
    {
        var keys = Themes.ToDictionary(n => n, n => new ResourceDictionary { Source = new Uri($"pack://application:,,,/Jotter.App;component/Themes/{n}.xaml") }.Keys.Cast<string>().Order().ToArray());
        Assert.Equal(keys["Dark"], keys["Light"]);
        Assert.Equal(keys["Classic"], keys["Modern"]);
        Assert.Equal(keys["ModernDark"], keys["ModernLight"]);
        Assert.Subset(keys["Dark"].ToHashSet(), keys["ModernDark"].ToHashSet());
        // What a theme in colors sets is there in the others too, and it leaves out no color they have.
        foreach (var modern in new[] { false, true })
        {
            var roles = ThemeRoles.Of(AppTheme.Colors(AppTheme.Ink, new AppColors())!, modern);
            string[] set = [.. roles.Solid.Keys, .. roles.Gradients.Keys, "FillRim"];
            Assert.Equal(["DiscRim", "DiscShadow", "Scrim"], keys["Dark"].Except(set));
            Assert.Empty(set.Except(keys["Dark"]));
        }
        return Task.CompletedTask;
    });

    /// <summary>The look is chosen in the settings; the window changes at once and back again.</summary>
    [Fact] public void The_look_Modern_is_chosen_in_the_settings_and_back() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist and ask for Friday."); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Settle();
        Assert.Equal(Visibility.Collapsed, w.Chips.Visibility);
        Assert.Equal(Visibility.Visible, w.DeleteBtn.Visibility);
        async Task Choose(string look)
        {
            var opened = Ui.Expect<SettingsWindow>(d =>
            {
                for (var i = 0; i < d.Nav.Items.Count; i++) { d.ShowPage(i); d.UpdateLayout(); }
                Ui.All<RadioButton>(d).Single(r => r.Uid == look).IsChecked = true;
                Ui.Click(d.OkBtn);
            });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
            await Ui.Settle();
            Assert.Equal(look, s.Saved().Look);
            Assert.Equal(Dentist, w.NotesList.SelectedItem);
        }
        await Choose("modern");
        Assert.True(Theme.IsModern);
        Assert.Equal(Visibility.Visible, w.Chips.Visibility);
        Assert.Equal(Visibility.Collapsed, w.DeleteBtn.Visibility);
        await Ui.Until(() => Ui.Texts(s.Row(Dentist)).Contains("Call the dentist and ask for Friday."), "the entry shows how the transcript begins");
        Assert.True(w.TitleRow.TranslatePoint(new Point(), w).Y < w.MetaRow.TranslatePoint(new Point(), w).Y, "the title stands over the date");
        await Choose("classic");
        Assert.False(Theme.IsModern);
        Assert.Equal(Visibility.Collapsed, w.Chips.Visibility);
        Assert.Equal(60, w.RecordBtn.ActualWidth);
        Assert.DoesNotContain("Call the dentist and ask for Friday.", Ui.Texts(s.Row(Dentist)));
        Assert.True(w.TitleRow.TranslatePoint(new Point(), w).Y > w.MetaRow.TranslatePoint(new Point(), w).Y);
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
        static bool Round(Button b) => b.Template.FindName("Disc", b) is System.Windows.Shapes.Ellipse { Fill: System.Windows.Media.LinearGradientBrush };
        foreach (var (look, theme) in new[] { ("classic", "dark"), ("modern", "dark"), ("modern", "light"), ("classic", "light") })
        {
            ((IMainView)w).ApplyTheme(theme, look);
            await Ui.Settle();
            Assert.True(Round(w.AddAudioBtn));
            // A little less high than the filters beside it, on their middle line.
            FrameworkElement filter = look == "classic" ? w.LongFilter : (FrameworkElement)w.AllChip.Template.FindName("B", w.AllChip);
            double Middle(FrameworkElement e) => e.TranslatePoint(new Point(0, e.ActualHeight / 2), w).Y;
            Assert.Equal(filter.ActualHeight - 2, w.AddAudioBtn.ActualHeight, 1);
            Assert.Equal(Middle(filter), Middle(w.AddAudioBtn), 1);
            foreach (var b in new[] { w.BackBtn, w.ForwardBtn }) Assert.Equal(look == "classic", Round(b));
            Picture(w, $"round-buttons-{look}-{theme}");
            Ui.Click(w.RecordBtn);
            await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
            s.Platform.Recorder.Speak(2);
            w.UpdateLayout();
            // The gold ones too: a disc in "Classic", a square with round corners in "Modern".
            foreach (var b in new[] { w.PlayBtn, w.RecordPauseBtn }) Assert.Equal(look == "classic", b.Template.FindName("E", b) is System.Windows.Shapes.Ellipse);
            foreach (var b in new[] { w.RecordDiscardBtn, w.RecordStopBtn })
            {
                Assert.Equal(look == "classic", Round(b));
                Assert.Equal((56, 56), (b.ActualWidth, b.ActualHeight));
            }
            Picture(w, $"round-buttons-{look}-{theme}-recording");
            var question = Ui.Expect<ConfirmWindow>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("DiscardChanges"))));
            Ui.Click(w.RecordDiscardBtn);
            await question.Done();
            await Ui.Until(() => w.RecordPage.Visibility == Visibility.Collapsed, "the page is gone");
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
        Assert.Equal(Strings.Get("StarRemove"), w.NoteStar.ToolTip);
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
        w.NoteMore.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var menu = Assert.IsType<ContextMenu>(w.OpenNoteMenu);
        Assert.Equal(["Rename", "Retranscribe", "NoteInfo", "Delete"], menu.Items.Cast<MenuItem>().Select(i => (string)i.Tag));
        menu.Items.Cast<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsOpen = false;
        await Ui.Until(() => s.Listed().Length == 1, "the note is gone from the list");
        Assert.Equal([Milk], s.Listed());
    });

    /// <summary>Pictures of the look "Modern": the window and every page of the settings.</summary>
    [Fact] public void The_look_Modern_is_drawn_in_both_themes() => app.Run(async () =>
    {
        foreach (var (theme, language) in new[] { ("dark", "de"), ("light", "en") })
        {
            using var s = new Session(app);
            (s.Settings.Look, s.Settings.Theme, s.Settings.UiLanguage) = ("modern", theme, language);
            Theme.Apply(theme); Strings.Language = language;
            var (today, yesterday) = (DateTime.Today.ToString("yyyy-MM-dd"), DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd"));
            var open = s.Note(today + " 0915 - Zahnarzt anrufen", "Heute Morgen beim Zahnarzt anrufen und den Termin von Freitag auf die nächste Woche verschieben. Am besten einen Termin am Nachmittag erfragen, weil die Vormittage wegen der Montagsrunde voll sind. Und diesmal die Versichertenkarte nicht vergessen.");
            s.Note(today + " 0752 - Idee für den Team-Newsletter", "Eine Rubrik mit kurzen Fragen an neue Kollegen, dazu ein Foto und ein Satz zum Hobby.");
            s.Note(yesterday + " 1840 - Packliste für die Reise", "Ladegerät, Regenjacke, Reisepass und die guten Schuhe.");
            s.Note(Dentist, "Jana hat mir einen Roman über eine Leuchtturmwärterin empfohlen."); s.Note(Milk, "Zuerst die Zahlen vom November, dann der Plan für das nächste Jahr.");
            var w = await s.Start();
            w.NotesList.SelectedItem = open;
            await Ui.Settle();
            Ui.Click(w.NoteStar);
            await Ui.Until(() => Ui.Texts(s.Row(open)).Any(t => t.StartsWith("Heute Morgen")), "the entries show how the transcripts begin");
            await Ui.Until(() => w.AudioChips.Children.Count > 0, "the recording is measured", 30);
            ((IMainView)w).ShowHeard(new TextPassage(0, w.TranscriptBox.Text.IndexOf(" Am besten")));
            await Ui.Settle();
            Picture(w, $"modern-{theme}");
            var opened = Ui.Expect<SettingsWindow>(d =>
            {
                for (var i = 0; i < d.Nav.Items.Count; i++) { d.ShowPage(i); d.UpdateLayout(); Picture(d, $"modern-{theme}-settings-{i}"); }
                d.ShowPage(4);
                foreach (var box in new[] { "tEnabled", "longOnly", "xEnabled" }) Ui.Click(Ui.Field<CheckBox>(Ui.Field<ApiPage>(d, "api"), box));
                d.UpdateLayout();
                Picture(d, $"modern-{theme}-settings-4-used");
                d.ShowPage(3); d.UpdateLayout();
                Picture(d, $"modern-{theme}-settings-3-used");
                Ui.Click(d.CancelBtn);
            });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
        }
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

    [Fact] public void A_recording_is_measured_from_a_copy_without_being_held_open() => app.Run(() =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist.");
        var path = Path.Combine(s.Folder, Dentist + ".wav");
        // The way the waveform is read during a run. 37 slices: a question nothing else asks, so no earlier answer is reused.
        var copied = AudioTools.Analyze(path, 37, () => false, findThumps: true, aside: true);
        Assert.NotNull(copied);
        Assert.Equal(37, copied.Peaks.Length);
        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "jotter-wave-*"));   // the copy is gone
        // The copy says the same as the recording itself.
        var direct = AudioTools.Analyze(path, 38, () => false, findThumps: true)!;
        Assert.Equal(direct.Gain, copied.Gain, 6);
        Assert.Equal(direct.Keep, copied.Keep);
        // A recording that is gone is an error for the caller, and leaves no copy behind.
        Assert.ThrowsAny<IOException>(() => AudioTools.Analyze(Path.Combine(s.Folder, "gone.wav"), 37, () => false, aside: true));
        Assert.Empty(Directory.GetFiles(Path.GetTempPath(), "jotter-wave-*"));
        return Task.CompletedTask;
    });

    /// <summary>
    /// A watch records 16 kHz mono (Data/watch-16k-mono.m4a: 2 s of silence, 2.5 s of quiet sound, 1.5 s of silence). Read through
    /// a file handle of our own, Windows takes such a recording for 32 kHz stereo until the first samples: everything was measured
    /// at a quarter of its length, and "Trim silence" found nothing to cut.
    /// The recording also starts as those of a watch do: nothing at all for 0.145 s, then the low pop of the microphone coming on,
    /// swinging out for half a second. In so quiet a recording it sounds as long as a short word: the silence up to the first
    /// word stayed until the click filter took the pop out.
    /// </summary>
    [Fact] public void A_16_kHz_recording_of_a_watch_is_measured_at_its_real_length_and_trimmed() => app.Run(() =>
    {
        using var s = new Session(app);
        var path = Path.Combine(s.Folder, "2026-12-26 0232.m4a");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Data", "watch-16k-mono.m4a"), path);
        using (var reader = RecordingReader.Open(path))
        {
            Assert.Equal((16_000, 1), (reader.WaveFormat.SampleRate, reader.WaveFormat.Channels));
            Assert.InRange(reader.TotalTime.TotalSeconds, 5.9, 6.2);
            long bytes = 0;
            var buffer = new byte[8192];
            for (int n; (n = reader.Read(buffer, 0, buffer.Length)) > 0;) bytes += n;
            Assert.InRange(bytes / 32_000.0, 5.9, 6.2);   // from the first sample on, although some were read to learn the format
            Assert.Equal((16_000, 1), (reader.WaveFormat.SampleRate, reader.WaveFormat.Channels));
            Assert.InRange(reader.TotalTime.TotalSeconds, 5.9, 6.2);
        }
        Assert.InRange(new NAudioPlayer().Duration(path).TotalSeconds, 5.9, 6.2);

        var measured = AudioTools.Analyze(path, 39, () => false, declick: true, findThumps: true)!;
        Assert.True(measured.Keep is { Start: > 1.3 and < 1.9, End: > 4.6 and < 5.2 }, $"The part to keep is {measured.Keep}");
        Assert.True(measured.Thumps > 0, "The pop of the microphone is found");
        var unfiltered = AudioTools.Analyze(path, 39, () => false)!;
        Assert.True(unfiltered.Keep is { Start: 0 }, $"Without the click filter the pop counts as a word: {unfiltered.Keep}");

        new AudioTools { Declick = true }.EditInPlace(path, normalize: true, trim: true);
        Assert.True(AudioTools.History.Read(path) is { Trimmed: true });
        using var edited = new NAudio.Wave.MediaFoundationReader(path);
        Assert.InRange(edited.TotalTime.TotalSeconds, 3, 3.7);
        return Task.CompletedTask;
    });

    [Fact] public void The_title_box_renames_the_note_with_Save_changes_or_Enter() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist, "Call the dentist.");
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.Wave.Peaks != null, "the waveform is measured");
        Assert.Equal(Visibility.Collapsed, w.TitleSaveBtn.Visibility);
        w.TitleBox.Text = "  Dentist on Monday ";
        Assert.Equal(Visibility.Visible, w.TitleSaveBtn.Visibility);
        Assert.Equal([Dentist + ".txt", Dentist + ".wav"], s.Files());   // typing alone renames nothing
        Ui.Click(w.TitleSaveBtn);
        const string renamed = "2026-12-03 0505 - Dentist on Monday";
        await Ui.Until(() => s.Files().SequenceEqual([renamed + ".txt", renamed + ".wav"]), "the files carry the new title");
        Assert.Equal([renamed], s.Listed());
        Assert.Equal(renamed, w.NotesList.SelectedItem);
        Assert.Equal("Dentist on Monday", w.TitleBox.Text);
        Assert.Equal("Call the dentist.", w.TranscriptBox.Text);
        Assert.Equal(Visibility.Collapsed, w.TitleSaveBtn.Visibility);
        // Esc takes back what was typed.
        w.TitleBox.Text = "Half typed";
        Ui.Press(w.TitleBox, Key.Escape);
        Assert.Equal("Dentist on Monday", w.TitleBox.Text);
        Assert.Equal(Visibility.Collapsed, w.TitleSaveBtn.Visibility);
        Assert.Equal([renamed + ".txt", renamed + ".wav"], s.Files());
        // Enter saves the title like the button.
        w.TitleBox.Text = "Dentist on Tuesday";
        Ui.Press(w.TitleBox, Key.Enter);
        const string again = "2026-12-03 0505 - Dentist on Tuesday";
        await Ui.Until(() => s.Files().SequenceEqual([again + ".txt", again + ".wav"]), "Enter renames as well");
        Assert.Equal(again, w.NotesList.SelectedItem);
    });

    // ---- Playback ----

    /// <summary>
    /// What goes to the sound card with "Skip silence during playback", without one: two words (a low and a high tone) with a long
    /// silence between them, as WAV and as Jotter's own AAC, where the decoder cannot jump to every sample.
    /// </summary>
    [Theory, InlineData(".wav", 1), InlineData(".m4a", 1), InlineData(".m4a", 2)]
    public void Skipped_silence_is_left_out_of_the_sound_and_no_word_is_cut(string type, double speed) => app.Run(() =>
    {
        using var s = new Session(app);
        var path = Path.Combine(s.Folder, "2026-12-26 0233" + type);
        const int rate = 44100;
        static double Tone(double t) => t is >= 1 and < 3 ? Math.Sin(2 * Math.PI * 200 * t) : t is >= 9 and < 11 ? Math.Sin(2 * Math.PI * 1000 * t) : 0;
        var samples = Enumerable.Range(0, rate * 12).Select(i => (float)(0.3 * Tone(i / (double)rate))).ToArray();
        var wav = Path.Combine(s.Folder, "sound.wav");
        using (var w = new NAudio.Wave.WaveFileWriter(wav, new NAudio.Wave.WaveFormat(rate, 16, 1))) w.WriteSamples(samples, 0, samples.Length);
        if (type == ".wav") File.Move(wav, path);
        NAudio.MediaFoundation.MediaFoundationApi.Startup();
        if (type != ".wav") using (var r = new NAudio.Wave.WaveFileReader(wav)) NAudio.Wave.MediaFoundationEncoder.EncodeToAac(r, path, 96000);

        var skips = AudioTools.Analyze(path, 41, () => false)!.Skips;
        var skip = Assert.Single(skips);   // the second of silence at the start and the one at the end are too short
        Assert.InRange(skip.Start, 3300, 3500); Assert.InRange(skip.End, 8650, 8800);

        using var reader = new NAudio.Wave.MediaFoundationReader(path);
        var sound = new NAudioPlayer.Sound(reader, speed);
        sound.Skipping.Skips = skips;
        var heard = new List<float>();
        var buffer = new float[13230];
        for (int n; (n = sound.Read(buffer, 0, buffer.Length)) > 0;) heard.AddRange(buffer[..n]);
        // How much of each tone is heard, by the zero crossings in pieces of 20 ms.
        double low = 0, high = 0;
        for (var i = 0; i + 882 <= heard.Count; i += 882)
        {
            var piece = heard.GetRange(i, 882);
            if (piece.Max() < 0.1) continue;
            var crossings = Enumerable.Range(1, 881).Count(k => piece[k - 1] < 0 != piece[k] < 0);
            if (crossings > 25) high += 0.02 * speed; else low += 0.02 * speed;
        }
        Assert.InRange(low, 1.9, 2.1);
        Assert.InRange(high, 1.9, 2.1);
        var left = 12 - skips.Sum(p => p.End - p.Start) / 1000.0;
        Assert.InRange(heard.Count / (double)rate * speed, left - 0.3, left + 0.3);
        Assert.InRange(sound.Skipping.PlaceAt(left * 1000), 11_500, 12_200);   // the end of the recording is heard at the end
        return Task.CompletedTask;
    });

    [Fact] public void Play_pause_skip_and_speed() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.TotalText.Text == "0:12", "the length of the recording is shown");
        Assert.Equal("0:00", w.PosText.Text);
        // A computer that cannot play sound (the build server) says so in a message; the window stays usable.
        var refused = Ui.Expect<JotterMessage>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("Ok"))));
        Ui.Click(w.PlayBtn);
        if (refused.Came())
        {
            Assert.True(Environment.GetEnvironmentVariable("JOTTER_UITEST_SOUND") != "1", "This computer is expected to play sound, but Play failed");
            Assert.Equal(Strings.Get("Play"), w.PlayBtn.ToolTip);
        }
        else
        {
            Assert.Equal(Strings.Get("Pause"), w.PlayBtn.ToolTip);
            await Ui.Until(() => w.PosText.Text != "0:00", "the time runs while playing", 10);
            Ui.Click(w.PlayBtn);   // pause keeps the place
            Assert.Equal(Strings.Get("Play"), w.PlayBtn.ToolTip);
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
        Assert.Equal(Strings.Get("Play"), w.PlayBtn.ToolTip);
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
        await Ui.Until(() => s.Files().Length == 2 && w.ProgressStrip.Visibility == Visibility.Collapsed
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
        Assert.True(w.TranscriptBox.IsVisible);
        Assert.Equal(Visibility.Collapsed, w.DraftBox.Visibility);

        const string begin = "Heute beim Zahnarzt anrufen und den Termin verschieben, weil die Vormittage voll sind.";
        calls!.TextHeard(begin, true);
        await Ui.Until(() => w.DraftBox.Text == begin, "the first piece is shown");
        Assert.True(w.DraftBox.IsVisible && w.DraftBox.IsReadOnly && w.DraftNote.IsVisible);
        Assert.False(w.TranscriptBox.IsVisible || w.Marks.IsVisible);
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var (theme, language) in new[] { ("light", "en"), ("dark", "de") })
        {
            Theme.Apply(theme); Strings.Language = language;
            ((IMainView)w).ApplyLanguage();
            await Ui.Settle();
            Shot(w, (FrameworkElement)w.Content, Path.Combine(shots, $"draft-{theme}-{language}.png"));
        }

        // More text leaves the place being read, and what is selected there, alone.
        var text = begin;
        void More(int pieces) { for (var i = 0; i < pieces; i++) { var piece = $"Satz {text.Length} mit einigen Worten, damit es eine lange Aufnahme wird."; text += " " + piece; calls.TextHeard(piece, false); } }
        More(80);
        await Ui.Until(() => w.DraftBox.Text == text, "the pieces are shown");
        await Ui.Settle();
        Assert.Equal(0, w.DraftBox.VerticalOffset);   // the reader is at the top: the text does not run away
        w.DraftBox.ScrollToVerticalOffset(200);
        w.DraftBox.Select(300, 20);
        await Ui.Settle();
        Assert.Equal(200, w.DraftBox.VerticalOffset, 1.0);
        More(20);
        await Ui.Until(() => w.DraftBox.Text == text, "more pieces are shown");
        await Ui.Settle();
        Assert.Equal(200, w.DraftBox.VerticalOffset, 1.0);
        Assert.Equal((300, 20), (w.DraftBox.SelectionStart, w.DraftBox.SelectionLength));
        Assert.Equal(old, w.TranscriptBox.Text);
        Assert.Equal(old, s.Text(Dentist));

        // The finished transcript takes over at the same place.
        all.SetResult(new HostMessage { Op = "result", Text = text, Model = nameof(SpeechModel.Small) });
        await Ui.Until(() => w.TranscriptBox.IsVisible && w.TranscriptBox.Text == text, "the finished transcript is in its box", 30);
        await Ui.Settle();
        Assert.Equal(200, w.TranscriptBox.VerticalOffset, 1.0);
        Assert.Equal("", w.DraftBox.Text);
        Assert.False(w.DraftBox.IsVisible || w.DraftNote.IsVisible);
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

        WorkingRing Ring(string name) => Ui.All<WorkingRing>(s.Row(name)).Single();
        Point Place(string name)
        {
            var mark = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(Ring(name));
            Assert.Equal((16.0, 16.0), (mark.ActualWidth, mark.ActualHeight));
            return mark.TranslatePoint(new Point(), s.Row(name));
        }
        Assert.True(Ring(now).IsVisible);
        Assert.False(Ring(next).IsVisible || Ring(Dentist).IsVisible);
        Assert.Equal(SystemParameters.ClientAreaAnimation, Ring(now).Turns);
        Assert.False(Ring(next).Turns);
        Assert.Equal(Place(next), Place(now));
        Assert.Equal(s.Row(next).ActualHeight, s.Row(now).ActualHeight);

        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var theme in new[] { "light", "dark" })
        {
            Theme.Apply(theme, look);
            await Ui.Settle();
            Shot(w, (FrameworkElement)w.Content, Path.Combine(shots, $"working-{look}-{theme}.png"));
        }

        // Drawing the list again leaves the same ring in place, and it turns on from where it was.
        var (ring, height) = (Ring(now), s.Row(now).ActualHeight);
        WorkingRing.AlwaysTurns = true;
        try
        {
            ((IMainView)w).RefreshRows();
            await Ui.Settle();
            Assert.Same(ring, Ring(now));
            Assert.True(ring.IsVisible && ring.Turns);
            var angle = ring.Angle;
            await Ui.Until(() => Math.Abs(ring.Angle - angle) > 20, "the ring turns");
            ((IMainView)w).RefreshRows();
            await Ui.Until(() => Math.Abs(ring.Angle % 360 - Environment.TickCount64 % 1200 / 1200.0 * 360) < 40, "the ring stands where the clock says");
        }
        finally { WorkingRing.AlwaysTurns = false; }

        texts[0].SetResult(new HostMessage { Op = "result", Text = "Buy milk on the way home.", Model = nameof(SpeechModel.Small) });
        await Ui.Until(() => texts.Count == 2, "the second recording is being transcribed", 30);
        await Ui.Settle();
        Assert.True(Ring(next).IsVisible);
        Assert.Equal(height, s.Row(next).ActualHeight);
        texts[1].SetResult(new HostMessage { Op = "result", Text = "Water the garden tonight.", Model = nameof(SpeechModel.Small) });
        await Ui.Until(() => NoteRows.Statuses.Count == 0, "both are done", 30);
        await Ui.Settle();
        Assert.DoesNotContain(Ui.All<WorkingRing>(w.NotesList), r => r.IsVisible || r.Turns);
    }, 120);

    [Fact] public void Cancel_stops_a_run_and_leaves_the_recording_as_it_was() => app.Run(async () =>
    {
        using var s = new Session(app);
        Wav.Write(Path.Combine(s.Folder, "Recording 7.wav"), 3);
        s.Settings.AutoTranscribe = true;
        s.Platform.Helper = Session.NeverAnswers;
        var w = await s.Start();
        await Ui.Until(() => w.ProgressStrip.Visibility == Visibility.Visible && w.CancelBtn.Visibility == Visibility.Visible && w.CancelBtn.IsEnabled, "the run transcribes and can be cancelled", 60);
        Assert.False(string.IsNullOrEmpty(w.PhaseText.Text));
        // The text follows the theme when it is switched meanwhile: it used to keep the colour of the old one, light on light.
        foreach (var theme in new[] { "light", "dark" })
        {
            Theme.Apply(theme);
            Assert.Same(w.FindResource("Text"), w.PhaseText.Foreground);
        }
        Ui.Click(w.CancelBtn);
        Assert.False(w.CancelBtn.IsEnabled);
        Assert.Equal(Strings.Get("Cancelling"), w.PhaseText.Text);
        await Ui.Until(() => w.ProgressStrip.Visibility == Visibility.Collapsed, "the strip closes after Cancel", 30);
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
        await Ui.Until(() => w.ProgressStrip.Visibility == Visibility.Visible && w.CancelBtn.Visibility == Visibility.Visible, "the run transcribes", 60);
        Ui.Click(w.AutoSwitch);
        Assert.False(w.AutoSwitch.IsChecked);
        await Ui.Until(() => w.ProgressStrip.Visibility == Visibility.Collapsed, "the run stops", 30);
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

    [Fact] public void The_real_tray_icon_turns_gold_while_working_with_and_without_the_dot() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        var tray = s.Platform.Tray!;
        // More than one round of the fade (2.4 s) without and then with the "new notes" dot: every gold icon is made and shown.
        tray.SetState(false, true, "Jotter - " + Strings.Get("TrayWorkingCount", 1, 2));
        await Task.Delay(3000);
        tray.SetState(true, true, Strings.Get("TrayNewNotes") + ", " + Strings.Get("TrayWorking"));
        await Task.Delay(3000);
        tray.SetState(false, false, "Jotter");
        await Task.Delay(3000);   // the fade runs to its end and stops
        Assert.True(tray.IsVisible);
        Assert.DoesNotContain("Tray activity icons could not be created", File.ReadAllText(Path.Combine(app.Root, "jotter.log")));
    }, 60);

    [Fact] public void The_tray_fade_turns_back_softly_when_the_work_ends()
    {
        Assert.Equal(0.7, NotifyIconTray.TurnBack(0.3), 6);    // on the way to gold: back from the same shade
        Assert.Equal(0.1, NotifyIconTray.TurnBack(0.1), 6);    // just begun: the round is shown whole
        Assert.Equal(0.8, NotifyIconTray.TurnBack(0.8), 6);    // already on the way back: goes on
        // The shade is the same before and after the turn, so nothing jumps.
        static double Shade(double phase) => 0.5 - 0.5 * Math.Cos(2 * Math.PI * phase);
        for (var p = 0.0; p < 1; p += 0.01) Assert.Equal(Shade(p), Shade(NotifyIconTray.TurnBack(p)), 6);
    }

    /// <summary>
    /// Every picture of the tray fade as the app makes it, in the order of the fade, drawn the way Windows draws an icon:
    /// one strip per taskbar colour and icon size, written to JOTTER_UITEST_SHOTS. Step 0 is the icon the tray shows at rest.
    /// </summary>
    [Fact] public void The_tray_fade_has_even_steps_and_its_pictures_are_written_for_a_look() => app.Run(() =>
    {
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var light in new[] { false, true })
            foreach (var px in new[] { 16, 20, 24, 32 })
                foreach (var dot in new[] { false, true })
                {
                    var size = new System.Drawing.Size(px, px);
                    using var plain = NotifyIconTray.LoadPlain(light, size);
                    using var strip = new System.Drawing.Bitmap(px * (NotifyIconTray.FadeSteps + 1), px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = System.Drawing.Graphics.FromImage(strip))
                    {
                        g.Clear(light ? System.Drawing.Color.FromArgb(243, 243, 243) : System.Drawing.Color.FromArgb(32, 32, 32));
                        for (var step = 0; step <= NotifyIconTray.FadeSteps; step++)
                        {
                            // As NotifyIconTray.ShowIcon picks them: at rest the plain icon (or the one with the dot), then the gold ones.
                            using var made = step == 0 && !dot ? null : NotifyIconTray.MakeIcon(plain, (double)step / NotifyIconTray.FadeSteps, dot, light, size);
                            var icon = made ?? plain;
                            g.DrawIcon(icon, new System.Drawing.Rectangle(step * px, 0, px, px));
                        }
                    }
                    strip.Save(Path.Combine(shots, $"tray-fade-{(light ? "light" : "dark")}-{px}{(dot ? "-dot" : "")}.png"), System.Drawing.Imaging.ImageFormat.Png);
                    // Every step is about as far from the one before as the others: the icon at rest once was much brighter than
                    // the first gold one (the made icons had darkened edges) and flashed up in the fade.
                    var jumps = Enumerable.Range(1, NotifyIconTray.FadeSteps).Select(step =>
                    {
                        var sum = 0;
                        for (var y = 0; y < px; y++)
                            for (var x = 0; x < px; x++)
                            {
                                var (a, b) = (strip.GetPixel((step - 1) * px + x, y), strip.GetPixel(step * px + x, y));
                                sum += Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
                            }
                        return sum;
                    }).ToArray();
                    Assert.True(jumps[0] > 0, "the fade changes the icon");
                    Assert.True(jumps[0] <= 2 * jumps.Skip(1).Max(), $"the first step of the fade ({jumps[0]}) is a jump next to the others ({jumps.Skip(1).Max()}), {(light ? "light" : "dark")} {px} px");
                }
        return Task.CompletedTask;
    });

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
        keep.AssertAnswered();
        Assert.Contains(Strings.Get("DiscardEdits"), asked);
        Assert.False(closed);
        Assert.True(w.IsVisible);
        Assert.Equal("Call the dentist.", w.TranscriptBox.Text);
        var discard = Ui.Expect<JotterMessage>(d => Ui.Click(Ui.ButtonWith(d, Strings.Get("DiscardChanges"))));
        w.Close();
        discard.AssertAnswered();
        Assert.True(closed);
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
        var opened = Ui.Expect<SettingsWindow>(d =>
        {
            Assert.Equal(Visibility.Visible, w.Scrim.Visibility);   // the rest of the window is dimmed meanwhile
            for (pages = 0; pages < d.Nav.Items.Count; pages++) { d.ShowPage(pages); d.UpdateLayout(); }   // every page can be drawn
            ThemeTile(d, "light").IsChecked = true;
            Ui.Choose(Ui.Field<ComboBox>(d, "UiBox"), "de");
            Ui.Field<CheckBox>(d, "ConfirmDeleteBox").IsChecked = false;
            var stronger = Ui.Field<CheckBox>(d, "StrongerBox");
            Assert.True(stronger is { IsChecked: false, IsEnabled: true });   // "Retranscribe with a stronger model": off unless the user switches it on
            stronger.IsChecked = true;
            Assert.False(Ui.Field<CheckBox>(Ui.Field<ApiPage>(d, "api"), "longOnly").IsChecked);   // so is "Use Cloud for long recordings only"
            Ui.Click(d.OkBtn);
        });
        Ui.Click(w.SettingsBtn);
        await opened.Done();
        Assert.Equal(9, pages);
        Assert.True(s.Saved().RetranscribeStronger);
        Assert.Equal(Visibility.Collapsed, w.Scrim.Visibility);
        Assert.False(Theme.IsDark);
        Assert.Equal("de", Strings.Language);
        Assert.Equal("Verarbeitung: aus", w.StatusText.Text);
        Assert.Equal(Strings.Get("Retranscribe"), w.RetranscribeText.Text);
        var saved = s.Saved();
        Assert.Equal(("light", "de", false), (saved.Theme, saved.UiLanguage, saved.ConfirmDelete));
        Assert.Equal(s.Folder, saved.Folder);

        var again = Ui.Expect<SettingsWindow>(d =>
        {
            Assert.Equal("Einstellungen", d.Title);
            ThemeTile(d, "dark").IsChecked = true;
            Ui.Click(d.CancelBtn);
        });
        Ui.Click(w.SettingsBtn);
        await again.Done();
        Assert.False(Theme.IsDark);
        Assert.Equal("light", s.Saved().Theme);
    });

    static RadioButton ThemeTile(SettingsWindow d, string theme) => Ui.All<RadioButton>(d).Single(r => r.GroupName == "Theme" && r.Uid == theme);
    static ToggleButton ColorRow(SettingsWindow d, string name) => Ui.All<ToggleButton>(d).Single(b => b.Uid == name);
    static System.Windows.Media.Color Shown(string brush) => ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource(brush)).Color;

    /// <summary>A theme in colors from the settings, the colors of "Custom" and the question before they are replaced.</summary>
    [Fact] public void A_theme_in_colors_and_own_colors_are_chosen_in_the_settings() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        async Task Settings(Action<SettingsWindow> use)
        {
            var opened = Ui.Expect<SettingsWindow>(d => { d.UpdateLayout(); use(d); });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
            await Ui.Settle();
        }
        await Settings(d =>
        {
            Assert.True(ThemeTile(d, "dark").IsChecked);
            Assert.Equal(AppTheme.All, Ui.All<RadioButton>(d).Where(r => r.GroupName == "Theme").Select(r => r.Uid));
            ThemeTile(d, "sage").IsChecked = true;
            Ui.Click(d.OkBtn);
        });
        Assert.Equal("sage", s.Saved().Theme);
        Assert.False(Theme.IsDark);
        Assert.Equal(Theme.Argb(0xFFD3DFCF), Shown("Bg"));
        Assert.Equal(Theme.Argb(0xFF23665A), Shown("Primary"));
        Assert.Equal(Theme.Argb(0xFF8A5614), Shown("Secondary"));

        // The button in the header: to the dark theme and back.
        Ui.Click(w.ThemeBtn);
        Assert.Equal("dark", s.Saved().Theme);
        Ui.Click(w.ThemeBtn);
        Assert.Equal("sage", s.Saved().Theme);

        // "Custom" starts with the colors of the theme that was on, without a question; one of them is typed.
        await Settings(d =>
        {
            Assert.False(ColorRow(d, "PrimaryColor").IsVisible);
            ThemeTile(d, "custom").IsChecked = true;
            d.UpdateLayout();
            var (primary, background) = (ColorRow(d, "PrimaryColor"), ColorRow(d, "BackgroundColor"));
            Assert.True(primary.IsVisible);
            primary.IsChecked = true;
            background.IsChecked = true;
            Assert.False(primary.IsChecked);   // one picker at a time
            d.UpdateLayout();
            var picker = Ui.All<ColorPicker>(d).Single(p => p.IsVisible);
            Assert.Equal("#D3DFCF", picker.Code.Text);
            picker.Code.Text = "#1c2a4";   // not a color yet
            picker.Code.Text = "#1c2a44";
            Ui.Click(Ui.All<Button>(Ui.All<ColorPicker>(d).First()).Single(b => b.Uid == "#D9A441"), mustBeVisible: false);
            Ui.Click(d.OkBtn);
        });
        var saved = s.Saved();
        Assert.Equal(("custom", "#D9A441", "#8A5614", "#1C2A44"), (saved.Theme, saved.PrimaryColor, saved.SecondaryColor, saved.BackgroundColor));
        Assert.True(Theme.IsDark);
        Assert.Equal(Theme.Argb(0xFF1C2A44), Shown("Bg"));

        // Another theme keeps them; on the way back they are only replaced when that is the answer.
        foreach (var (answer, theme, page) in new[] { ("Cancel", "aurora", "#1C2A44"), ("ReplaceColorsNo", "custom", "#1C2A44"), ("ReplaceColorsYes", "custom", "#0E1E20") })
        {
            await Settings(d => { ThemeTile(d, "aurora").IsChecked = true; Ui.Click(d.OkBtn); });
            Assert.Equal("#1C2A44", s.Saved().BackgroundColor);
            Expected<ConfirmWindow>? question = null;
            await Settings(d =>
            {
                question = Ui.Expect<ConfirmWindow>(q => Ui.Click(Ui.ButtonWith(q, Strings.Get(answer))));
                ThemeTile(d, "custom").IsChecked = true;
                Ui.Click(d.OkBtn);
            });
            await question!.Done();
            Assert.Equal((theme, page), (s.Saved().Theme, s.Saved().BackgroundColor));
        }
    });

    /// <summary>Pictures of the themes in colors: the window and the choice in the settings, in both looks.</summary>
    [Fact] public void The_themes_in_colors_are_drawn_in_both_looks() => app.Run(async () =>
    {
        foreach (var (look, language) in new[] { ("classic", "en"), ("modern", "de") })
        {
            using var s = new Session(app);
            (s.Settings.Look, s.Settings.Theme, s.Settings.UiLanguage) = (look, "ink", language);
            s.Settings.Colors = AppColors.Stored("#4E1C28", "#D9A441", "#F1E6CF");
            Theme.Apply("ink", look, s.Settings.Colors); Strings.Language = language;
            var (today, yesterday) = (DateTime.Today.ToString("yyyy-MM-dd"), DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd"));
            var open = s.Note(today + " 0915 - Ideen für den Garten", "Im Frühjahr will ich das Hochbeet neu aufbauen, diesmal mit Lärchenholz. Vorne kommen die Kräuter hin, dahinter Tomaten und Zucchini.\n\nAn der Südseite könnte noch eine Bank stehen, dann hat man abends die Sonne.");
            s.Note(today + " 0752 - Einkauf fürs Wochenende", "Brot, Käse, Tomaten und etwas für den Grill.");
            s.Note(yesterday + " 1840 - Telefonat mit der Werkstatt", "Der Wagen ist am Donnerstag fertig.");
            s.Note(Dentist, "Call the dentist and ask for Friday."); s.Note(Milk, "Oat milk, two cartons.");
            var w = await s.Start();
            w.NotesList.SelectedItem = open;
            await Ui.Settle();
            Ui.Click(s.Star(yesterday + " 1840 - Telefonat mit der Werkstatt"), mustBeVisible: false);
            await Ui.Until(() => w.Wave.Peaks != null, "the recording is measured", 30);
            w.Wave.Peaks = Enumerable.Range(0, 400).Select(i => (float)(0.1 + 0.8 * Math.Pow(Math.Sin(i * Math.PI / 17), 2) * (0.6 + 0.4 * Math.Sin(i * 1.7)))).ToArray();
            w.Wave.Progress = 0.4;
            ((IMainView)w).ShowHeard(new TextPassage(0, w.TranscriptBox.Text.IndexOf(" Vorne")));
            await Task.Delay(800);   // the waveform has grown
            foreach (var theme in AppTheme.All.Skip(3))
            {
                ((IMainView)w).ApplyTheme(theme, look, s.Settings.Colors);
                await Ui.Settle();
                Picture(w, $"theme-{look}-{theme}");
                var opened = Ui.Expect<SettingsWindow>(d =>
                {
                    ThemeTile(d, theme).IsChecked = true;
                    d.UpdateLayout();
                    Picture(d, $"theme-{look}-{theme}-settings");
                    if (theme == AppTheme.Custom)
                    {
                        ColorRow(d, "PrimaryColor").IsChecked = true;
                        d.Height = 1010; d.UpdateLayout();
                        Picture(d, $"theme-{look}-{theme}-picker");
                    }
                    Ui.Click(d.CancelBtn);
                });
                s.Settings.Theme = theme;
                Ui.Click(w.SettingsBtn);
                await opened.Done();
            }
        }
    }, 120);

    [Fact] public void Delete_old_recordings_shows_its_period_asks_and_moves_them_to_the_recycle_bin() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist); s.Note(Milk);
        var w = await s.Start();
        Ui.Click(s.Star(Milk), mustBeVisible: false);          // starred: stays, however old
        await Ui.Until(() => NoteRows.IsStarred(Milk), "the star is set");
        var opened = Ui.Expect<SettingsWindow>(d =>
        {
            d.ShowPage(1); d.UpdateLayout();
            var box = Ui.Field<CheckBox>(d, "DeleteOldBox");
            var panel = Ui.Field<StackPanel>(d, "deleteOldPanel");
            Assert.False(box.IsChecked);                       // off unless the user switches it on
            Assert.Equal(0, panel.MaxHeight);
            Assert.False(panel.IsEnabled);
            Ui.Click(box);
            Assert.True(panel.IsEnabled);
            Assert.True(panel.MaxHeight > 30, "the period and the note have room");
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
        var opened = Ui.Expect<SettingsWindow>(d =>
        {
            var keys = Ui.All<PasswordBox>(d).ToList();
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
            var opened = Ui.Expect<SettingsWindow>(d =>
            {
                for (var page = 0; page < d.Nav.Items.Count; page++)
                {
                    d.ShowPage(page); d.UpdateLayout();
                    var fields = Ui.All<Control>(d).Where(c => c is TextBox or PasswordBox or ComboBox && c.TemplatedParent is not ComboBox && c.IsVisible && c.IsEnabled).ToList();
                    foreach (var field in fields)
                    {
                        Keyboard.Focus(field);
                        d.UpdateLayout();
                        Assert.True(field.IsKeyboardFocusWithin, $"{field} did not get the keyboard");
                        Assert.Null(field.FocusVisualStyle);
                        var gold = Ui.All<Border>(field).Where(b => b.IsVisible && b.BorderThickness.Left > 0 && ReferenceEquals(b.BorderBrush, d.FindResource("PrimaryText"))).ToList();
                        Assert.True(gold.Count == 1, $"{gold.Count} frames around {field} ({look}, {theme}, page {page})");
                        Assert.Equal(field.ActualWidth, gold[0].ActualWidth, 1);
                        var editable = field is ComboBox { IsEditable: true };
                        if (editable && kinds.Add("editable")) Shot(d, (FrameworkElement)d.Content, Path.Combine(shots, $"focused-field-{look}-{theme}.png"));
                        kinds.Add(editable ? "editable" : field.GetType().Name);
                    }
                }
            });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
            Assert.Equal(new[] { "ComboBox", "PasswordBox", "TextBox", "editable" }, kinds.Order(StringComparer.Ordinal));
        }
    });

    [Fact] public void Only_long_recordings_online_is_a_part_of_the_online_transcription() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.Api.For("groq").Key = "gsk-key";
        s.Settings.Api.TranscribeProvider = "groq";
        var w = await s.Start();
        var consent = "";
        var opened = Ui.Expect<SettingsWindow>(d =>
        {
            var page = Ui.Field<ApiPage>(d, "api");
            CheckBox Box(string name) => Ui.Field<CheckBox>(page, name);
            var stronger = Ui.Field<CheckBox>(d, "StrongerBox");
            d.ShowPage(4); d.UpdateLayout();
            Assert.Equal(new[] { Box("tEnabled"), Box("longOnly"), Box("xEnabled") }, Ui.All<CheckBox>(d).Where(c => c.IsVisible));
            Assert.False(Box("longOnly").IsEnabled);   // everything is transcribed on this PC
            Ui.Click(Box("tEnabled"));
            Assert.True(Box("longOnly").IsEnabled);
            Assert.False(stronger.IsEnabled);
            var note = Strings.Get("ApiLongOnly", "Groq");
            Assert.DoesNotContain(note, Ui.Texts(d));
            Ui.Click(Box("longOnly"));
            d.UpdateLayout();
            Assert.Contains(note, Ui.Texts(d));
            Assert.True(stronger.IsEnabled);   // the local model still does the short ones
            Ui.Click(Box("tEnabled"));
            Assert.True(Box("longOnly") is { IsEnabled: false, IsChecked: true });   // greyed out, but kept
            Ui.Click(Box("tEnabled"));
            d.ShowPage(3); d.UpdateLayout();
            Assert.Contains(Strings.Get("ApiLongOnlyHint", "Groq"), Ui.Texts(d));
            var localAi = Ui.Field<CheckBox>(d, "LlmBox");
            Assert.Equal(new[] { stronger, localAi, Ui.Field<CheckBox>(d, "UpdateBox") }, Ui.All<CheckBox>(d).Where(c => c.IsVisible));
            Assert.True(localAi.IsEnabled);
            localAi.IsChecked = true;
            void Switch(string name) { d.ShowPage(4); d.UpdateLayout(); Ui.Click(Box(name)); d.ShowPage(3); d.UpdateLayout(); }
            Switch("xEnabled");   // titles and corrections from the provider: greyed out with the reason, but kept
            Assert.True(localAi is { IsEnabled: false, IsChecked: true });
            Assert.Contains(Strings.Get("LocalAiStandsIn", "Groq"), Ui.Texts(d));
            Switch("xEnabled");
            Assert.True(localAi is { IsEnabled: true, IsChecked: true });
            Assert.DoesNotContain(Strings.Get("LocalAiStandsIn", "Groq"), Ui.Texts(d));
            var asked = Ui.Expect<JotterMessage>(x => { consent = string.Join(" ", Ui.Texts(x)); Ui.Click(Ui.ButtonWith(x, Strings.Get("Yes"))); });
            Ui.Click(d.OkBtn);
            asked.AssertAnswered();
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
        var opened = Ui.Expect<SettingsWindow>(d =>
        {
            var driveTexts = new List<string>();
            var drive = Ui.Expect<DriveSettingsWindow>(x => { driveTexts = Ui.Texts(x).ToList(); Ui.Click(Ui.All<Button>(x).First(b => b.IsCancel), mustBeVisible: false); });
            Ui.Click(Ui.ButtonWith(d, Strings.Get("DriveButton")), mustBeVisible: false);
            drive.AssertAnswered();
            Assert.Contains(Strings.Get("DriveSignIn"), driveTexts);   // not signed in: the dialog offers the sign-in

            var models = Ui.Expect<ModelsWindow>(x => Ui.Click(x.CloseBtn));
            Ui.Click(Ui.ButtonWith(d, Strings.Get("ModelsButton")), mustBeVisible: false);
            models.AssertAnswered();

            var benchmark = Ui.Expect<BenchmarkWindow>(x => { Ui.Click(x.StartBtn); Assert.Contains(Strings.Get("BenchmarkNothing"), Ui.Texts(x)); Ui.Click(x.CloseBtn); });
            Ui.Click(Ui.ButtonWith(d, Strings.Get("BenchmarkButton")), mustBeVisible: false);
            benchmark.AssertAnswered();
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
        var opened = Ui.Expect<SettingsWindow>(d =>
        {
            for (var i = 0; i < d.Nav.Items.Count; i++) { d.ShowPage(i); d.UpdateLayout(); }
            var link = Ui.All<System.Windows.Documents.Hyperlink>(d).Single(l => l.Inlines.OfType<System.Windows.Documents.Run>().Any(r => r.Text == Strings.Get("KeyHelpTitle")));
            var help = Ui.Expect<ApiKeyHelpWindow>(x =>
            {
                x.UpdateLayout();
                Assert.Same(d, x.Owner);
                texts = [.. Ui.Texts(x), .. Ui.All<System.Windows.Documents.Hyperlink>(x).SelectMany(l => l.Inlines.OfType<System.Windows.Documents.Run>()).Select(r => r.Text)];
                Ui.Click(Ui.All<Button>(x).First(b => b.IsCancel));
            });
            link.DoClick();
            help.AssertAnswered();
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
            Assert.Equal([1, 2, 5, 10, 0], open.Items.OfType<ComboBoxItem>().Select(i => (int)i.Tag));
            Assert.Equal([2, 5, 15, 30, 60, 0], tray.Items.OfType<ComboBoxItem>().Select(i => (int)i.Tag));
            Assert.Equal((2, 2), ((int)((ComboBoxItem)open.SelectedItem).Tag, (int)((ComboBoxItem)tray.SelectedItem).Tag));
            open.SelectedItem = open.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == 0);
            tray.SelectedItem = tray.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == 15);
            var docs = Ui.Field<CheckBox>(x, "docs");
            Assert.False(docs.IsChecked);   // off by default
            docs.IsChecked = true;
            Ui.Click(Ui.All<Button>(x).First(b => b.IsDefault), mustBeVisible: false);
        });
        Assert.True(dlg.ShowDialog());
        answered.AssertAnswered();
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
            var answered = Ui.Expect<DriveSettingsWindow>(x =>
            {
                var question = Ui.Expect<ConfirmWindow>(q =>
                {
                    Assert.Equal([Strings.Get("DriveDocsKeep"), Strings.Get("Delete"), Strings.Get("Cancel")], Ui.All<Button>(q).Select(b => (string)b.Content));
                    Assert.Equal(Strings.Get("DriveDocsKeep"), Ui.All<Button>(q).Single(b => b.IsDefault).Content);
                    Ui.Click(Ui.ButtonWith(q, Strings.Get(answer)));
                });
                Ui.Click(Ui.Field<CheckBox>(x, "docs"), mustBeVisible: false);
                question.AssertAnswered();
                Ui.Click(Ui.All<Button>(x).First(b => b.IsDefault), mustBeVisible: false);
            });
            Assert.True(dlg.ShowDialog());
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

    [Fact] public void Every_dialog_is_hidden_until_it_is_drawn() => app.Run(async () =>
    {
        // NoWhiteFlash makes the window's handle in the constructor, to cloak it before it can be shown at all. A window
        // without it has no handle before Show, and flashes white when it opens (the Drive dialog did).
        using var s = new Session(app);
        await s.Start();
        var data = Directory.CreateDirectory(Path.Combine(s.Data, "models")).FullName;
        Window[] dialogs =
        [
            new DriveSettingsWindow(SignedInDrive(), s.Folder),
            new ModelsWindow(data, () => (new HashSet<string>(), false)),
            new BenchmarkWindow(new BenchmarkForm(data, null, "auto", (_, _, _, _) => Task.FromResult(true)), data, () => (new HashSet<string>(), false)),
        ];
        foreach (var d in dialogs)
        {
            Assert.True(new System.Windows.Interop.WindowInteropHelper(d).Handle != IntPtr.Zero, d.GetType().Name + " is not protected against the white flash");
            d.Close();
        }
    });

    [Fact] public void A_window_comes_up_only_once_something_is_drawn_in_it() => app.Run(async () =>
    {
        // At a cold start the window was shown before WPF had put its first picture into it: white for about 100 ms.
        const int cloaked = 14;
        static bool Hidden(IntPtr h) { Assert.Equal(0, DwmGetWindowAttribute(h, cloaked, out var v, sizeof(int))); return v != 0; }
        Window Make(string text)
        {
            var w = new Window { Width = 400, Height = 300, ShowActivated = false, Background = System.Windows.Media.Brushes.Black, Foreground = System.Windows.Media.Brushes.White, Content = new TextBlock { Text = text } };
            NoWhiteFlash.Apply(w);
            return w;
        }
        Window full = Make("Jotter"), empty = Make("");
        try
        {
            var (h, e) = (new System.Windows.Interop.WindowInteropHelper(full).Handle, new System.Windows.Interop.WindowInteropHelper(empty).Handle);
            Assert.True(Hidden(h));
            full.Show(); empty.Show();
            await Ui.Until(() => !Hidden(h), "the drawn window", 4);   // sooner than the fallback after 5 s
            Assert.False(NoWhiteFlash.IsBlank(h));
            await Task.Delay(500);
            Assert.True(NoWhiteFlash.IsBlank(e));
            Assert.True(Hidden(e));
            await Ui.Until(() => !Hidden(e), "the fallback: no window stays hidden for good", 10);
        }
        finally { full.Close(); empty.Close(); }
    });

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    /// <summary>
    /// Pictures of the Drive dialog as it is drawn, for looking at (dark, light, German), written to JOTTER_UITEST_SHOTS
    /// (the CI keeps them as "window-screenshots") or below the folder of this test run.
    /// </summary>
    [Fact] public void The_Drive_dialog_is_drawn_in_both_themes() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var (theme, language) in new[] { ("dark", "en"), ("light", "en"), ("dark", "de"), ("light", "de") })
        {
            Theme.Apply(theme); Strings.Language = language;
            var dlg = new DriveSettingsWindow(SignedInDrive(), s.Folder);
            dlg.Show();
            await Ui.Until(() => dlg.IsLoaded, "the Drive dialog is shown");
            await Ui.Settle();
            var file = Path.Combine(shots, $"drive-settings-{theme}-{language}.png");
            Shot(dlg, (FrameworkElement)dlg.Content, file);
            Assert.True(new FileInfo(file).Length > 2000, "the picture of the dialog is empty");
            // The open list is a window of its own: drawn into a second picture.
            var tray = Ui.Field<ComboBox>(dlg, "pollTray");
            tray.IsDropDownOpen = true;
            await Ui.Settle();
            if (tray.Template.FindName("PART_Popup", tray) is Popup { Child: FrameworkElement list } && list.ActualHeight > 0)
                Shot(dlg, list, Path.Combine(shots, $"drive-settings-{theme}-{language}-tray-list.png"));
            tray.IsDropDownOpen = false;
            dlg.Close();
        }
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
        Assert.Equal(Visibility.Collapsed, w.RecordPage.Visibility);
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
        await Ui.Until(() => s.Files().Length == 3 && w.RecordPage.Visibility == Visibility.Collapsed && w.RecordBtn.Opacity == 1, "the recording is saved and the page has faded out", 30);
        var file = Path.Combine(s.Folder, s.Files().Single(f => f.EndsWith(".m4a")));
        Assert.Equal(Path.GetFileNameWithoutExtension(file), w.NotesList.SelectedItem);
        using (var reader = new NAudio.Wave.MediaFoundationReader(file))
        {
            Assert.InRange(reader.TotalTime.TotalSeconds, 5.9, 6.3);
            Assert.Equal((44_100, 1), (reader.WaveFormat.SampleRate, reader.WaveFormat.Channels));
        }
        Assert.Equal(160_000, RecordingFormat.NearestBitRate(AudioTools.BitRateOf(file)));
        Assert.Empty(Directory.GetFiles(Path.Combine(s.Data, "recording")));
    });

    /// <summary>
    /// The settings on "Tuning" edit a recording before it is transcribed, also one that was recorded right here: that note is
    /// open at once, and whatever the page reads of it must not keep the edited file from taking its place.
    /// </summary>
    [Theory, InlineData(false), InlineData(true)]
    public void A_recording_made_here_is_processed_before_it_is_transcribed(bool inUse) => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Settings.AutoTranscribe = s.Settings.NormalizeAudio = s.Settings.TrimSilence = s.Settings.DeclickAudio = true;
        AudioEditHistory.Edit? whenHeard = null;
        var seconds = 0.0;
        s.Platform.Helper = () => new HostedModelTests.FakeHost((_, wav, _) =>
        {
            whenHeard = AudioTools.History.Read(Directory.GetFiles(s.Folder, "*.m4a").Single());
            seconds = (wav.Length - 44) / 32000.0;
            return Task.FromResult(new HostMessage { Op = "result", Text = "Call the dentist tomorrow morning.", Model = nameof(SpeechModel.Small) });
        });
        var w = await s.Start();
        // Something reads the new recording while its processed version is ready to take its place, as on a real computer.
        using var over = new CancellationTokenSource();
        var reader = !inUse ? Task.CompletedTask : Task.Run(async () =>
        {
            while (Directory.GetFiles(s.Folder, "*.m4a").Length == 0) await Task.Delay(5, over.Token);
            using var open = new NAudio.Wave.MediaFoundationReader(Directory.GetFiles(s.Folder, "*.m4a").Single());
            open.Read(new byte[4096], 0, 4096);
            await Task.Delay(3000, over.Token);
        });
        Ui.Click(w.RecordBtn);
        await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
        var microphone = s.Platform.Recorder.Opened[^1];
        microphone.Hear(3, 0);
        for (var i = 0; i < 2000; i++) microphone.Hear(0.002, (short)(i % 200 > 150 ? 0 : i % 2 == 0 ? 1500 : -1500));   // a quiet 250 Hz tone with breaks
        microphone.Hear(3, 0);
        Ui.Click(w.RecordStopBtn);
        await Ui.Until(() => s.Files().Any(f => f.Contains("dentist") && f.EndsWith(".txt")) && w.ProgressStrip.Visibility == Visibility.Collapsed, "the recording is transcribed", 60);
        Assert.True(whenHeard is { Normalized: true, Trimmed: true }, $"Transcribed before the audio was processed: {whenHeard}");
        Assert.InRange(seconds, 3.5, 6);   // the trimmed recording was heard, not the 10 seconds that were recorded
        over.Cancel();
        try { await reader; } catch (OperationCanceledException) { }
    }, 120);

    [Fact] public void Trimming_that_was_off_at_first_is_added_when_the_note_is_transcribed_again() => app.Run(() =>
    {
        using var s = new Session(app);
        var path = Path.Combine(s.Folder, "2026-12-26 0232 - Quiet recording of a watch.wav");
        // Very quiet, as a watch records: 2 s of noise, 6 s of speech, 3 s of noise.
        using (var file = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(16_000, 16, 1)))
            for (var i = 0; i < 11 * 16_000; i++)
                file.WriteSample((float)((i is > 32_000 and < 128_000 && i % 3200 < 2400 ? 0.003 : 0.0001) * Math.Sin(i * 0.1)));
        double Seconds() { using var r = new NAudio.Wave.WaveFileReader(path); return r.TotalTime.TotalSeconds; }
        var backup = new OriginalBackup(Path.Combine(s.Data, "originals"));
        var tools = new AudioTools { Declick = true };

        tools.EditInPlace(path, normalize: true, trim: false, backup.Backup(path));
        Assert.True(AudioTools.History.Read(path) is { Normalized: true, Trimmed: false });
        Assert.InRange(Seconds(), 10.9, 11.1);

        Assert.True(tools.AddMissingEdits(path, true, true, () => throw new InvalidOperationException("the original is kept already")));
        var edit = AudioTools.History.Read(path)!;
        Assert.True(edit is { Normalized: true, Trimmed: true, Original: not null });
        Assert.InRange(Seconds(), 6.2, 7);   // the speech with its margins
        Assert.False(tools.AddMissingEdits(path, true, true, () => null));   // done: not encoded once more

        AudioTools.History.Restore(path, edit);
        Assert.False(tools.AddMissingEdits(path, true, true, () => null));   // the user wants the original
        Assert.InRange(Seconds(), 10.9, 11.1);

        var other = Path.Combine(s.Folder, "2026-12-26 0233 - No backup.wav");
        Wav.Write(other, 3);
        var bytes = File.ReadAllBytes(other);
        Assert.False(tools.AddMissingEdits(other, true, true, () => null));   // it could not be brought back
        Assert.Equal(bytes, File.ReadAllBytes(other));
        return Task.CompletedTask;
    });

    [Fact] public void Noise_removed_on_the_phone_does_not_come_back_with_an_edit() => app.Run(() =>
    {
        using var s = new Session(app);
        var path = Path.Combine(s.Folder, "2026-12-26 0234 - Fan in the room.wav");
        void Record(double noise)
        {
            using var file = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(16_000, 16, 1));
            for (var i = 0; i < 11 * 16_000; i++)
                file.WriteSample((float)((i is > 32_000 and < 128_000 && i % 3200 < 2400 ? 0.05 : noise) * Math.Sin(i * 0.1)));
        }
        Record(0.002);
        var tools = new AudioTools();
        tools.EditInPlace(path, normalize: false, trim: true, new OriginalBackup(Path.Combine(s.Data, "originals")).Backup(path));
        var origin = AudioTools.History.ExportMark(path)!.Value.Origin!;

        // The phone removed the noise from the same original, and Drive brought the result.
        Record(0);
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
        Assert.True(AudioTools.History.Import(path, "R:" + digest, origin));
        tools.EditInPlace(path, normalize: true, trim: false);
        Assert.True(AudioTools.History.Read(path) is { Normalized: true, Trimmed: false, Denoised: true, Original: not null });
        // Made anew from the original, without its noise: the noise was 28 dB below the speech and is at least 14 dB further down now.
        var (seconds, noise, speech) = NoiseAndSpeech(path);
        Assert.InRange(seconds, 10.9, 11.1);
        Assert.True(noise < speech * 0.04 / 5, $"noise {noise}, speech {speech}");
        return Task.CompletedTask;
    });

    /// <summary>Length of a 16 kHz recording and the loudest moment of its first second and of the third to fifth.</summary>
    static (double Seconds, float Noise, float Speech) NoiseAndSpeech(string path)
    {
        using var file = new NAudio.Wave.WaveFileReader(path);
        float noise = 0, speech = 0;
        for (var i = 0; file.ReadNextSampleFrame() is { } frame; i++)
        {
            if (i < 16_000) noise = Math.Max(noise, Math.Abs(frame[0]));
            else if (i is > 48_000 and < 80_000) speech = Math.Max(speech, Math.Abs(frame[0]));
        }
        return (file.TotalTime.TotalSeconds, noise, speech);
    }

    [Fact] public void Remove_noise_in_the_note_can_be_taken_back_and_combined() => app.Run(async () =>
    {
        using var s = new Session(app);
        const string name = "2026-12-26 0234 - Fan in the room";
        var path = Path.Combine(s.Folder, name + ".wav");
        using (var file = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(16_000, 16, 1)))
            for (var i = 0; i < 11 * 16_000; i++)
                file.WriteSample((float)((i is > 32_000 and < 128_000 && i % 3200 < 2400 ? 0.05 : 0.002) * Math.Sin(i * 0.1)));
        var original = File.ReadAllBytes(path);
        s.Settings.BackupOriginals = true;
        s.Settings.BackupFolder = Path.Combine(s.Data, "originals");
        var w = await s.Start();
        w.NotesList.SelectedItem = name;
        System.Windows.Documents.Hyperlink? Offer(string key) => w.AudioActions.Children.OfType<TextBlock>().SelectMany(t => t.Inlines).OfType<System.Windows.Documents.Hyperlink>()
            .FirstOrDefault(l => ((System.Windows.Documents.Run)l.Inlines.FirstInline).Text == Strings.Get(key));
        await Ui.Until(() => w.AudioActions.IsVisible && Offer("DenoiseNow") != null, "removing noise is offered");
        Offer("DenoiseNow")!.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
        await Ui.Until(() => w.RestoreAudio.IsVisible && w.AudioActions.IsEnabled, "the noise is removed");
        Assert.Null(Offer("DenoiseNow"));
        Assert.True(AudioTools.History.Read(path) is { Denoised: true, Normalized: false, Trimmed: false, Original: not null });
        var (seconds, noise, speech) = NoiseAndSpeech(path);
        Assert.InRange(seconds, 10.99, 11.01);
        Assert.True(noise < 0.0005 && speech > 0.045, $"noise {noise}, speech {speech}");

        Offer("NormalizeNow")!.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
        await Ui.Until(() => AudioTools.History.Read(path) is { Denoised: true, Normalized: true } && w.AudioActions.IsEnabled, "the volume is normalized as well");
        (_, noise, speech) = NoiseAndSpeech(path);
        Assert.True(speech > 0.1 && noise < speech * 0.04 / 5, $"noise {noise}, speech {speech}");

        Ui.Click(w.RestoreAudio);
        await Ui.Until(() => Offer("DenoiseNow") != null && w.AudioActions.IsEnabled, "the original is back");
        Assert.Equal(original, File.ReadAllBytes(path));
    });

    /// <summary>The dots stand between entries on the same row only, however wide the window is.</summary>
    [Fact] public void No_row_above_the_title_begins_or_ends_with_a_dot() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Note(Dentist);
        var w = await s.Start();
        w.NotesList.SelectedItem = Dentist;
        await Ui.Until(() => w.AudioActions.IsVisible, "the recording is measured", 30);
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
                w.UpdateLayout();
                Check(w.NoteLine); Check(w.AudioActions);
                if (w.NoteLine.RowCount == 1 && !beside) { beside = true; Assert.Single(w.NoteLine.Dots); Picture(w, "audio-line-beside"); }
                if (w.NoteLine.RowCount == 2 && w.AudioActions.RowCount == 1 && items == all && !below) { below = true; Assert.Empty(w.NoteLine.Dots); Picture(w, "audio-line-below"); }
                if (w.AudioActions.RowCount > 1 && !wrapped) { wrapped = true; Assert.Empty(w.NoteLine.Dots); Picture(w, "audio-line-wrapped"); }
            }
        }
        Assert.True(beside && below && wrapped, $"beside {beside}, below {below}, wrapped {wrapped}");

        static void Check(DotLine line)
        {
            Rect Place(FrameworkElement e) => new(e.TranslatePoint(new Point(), line), e.RenderSize);
            var all = line.Children.Cast<FrameworkElement>().Where(c => c.IsVisible).ToList();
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
            AudioTools.History.Mark(Path.Combine(s.Folder, loud + ".wav"), normalized: true, declicked: true);
            var w = await s.Start();
            foreach (var width in new[] { 1000, 860 })
            {
                w.Width = width;
                await Ui.Settle();
                foreach (var (name, first) in new[] { (quiet, width == 1000), (loud, width == 1000), (quiet, false), (loud, false) })
                {
                    var places = new List<string>();
                    void Look(object? sender, EventArgs e)
                    {
                        if (w.NotesList.SelectedItem as string != name || !w.TitleBox.IsVisible) return;
                        string Of(FrameworkElement f) { var p = f.TranslatePoint(new Point(), w); return $"{p.X:0},{p.Y:0}"; }
                        var line = look == "modern" ? (Panel)w.AudioChips : w.AudioActions;
                        // The entries count from the moment they are seen.
                        var entries = line.IsVisible ? line.Children.Cast<FrameworkElement>().Where(c => c.IsVisible).Select(Of).ToArray() : [];
                        var place = $"date {Of(w.MetaText)} title {Of(w.TitleBox)} text {Of(w.TranscriptBox)} line {string.Join(" ", entries)}";
                        if (places.Count == 0 || places[^1] != place) places.Add(place);
                    }
                    w.NotesList.SelectedItem = name;
                    w.UpdateLayout();
                    Look(null, EventArgs.Empty);
                    // Measured before: the whole line is there at once.
                    if (!first) Assert.True(look == "modern" ? w.AudioChips.Children.Count > 0 : w.AudioActions.IsVisible, $"{look} {name}: the line is not there at once");
                    w.LayoutUpdated += Look;
                    await Ui.Until(() => look == "modern" ? w.AudioChips.Children.Count > 0 : w.AudioActions.IsVisible, "the recording is measured", 30);
                    await Task.Delay(150);   // the check of the whole file, which runs in the background
                    w.UpdateLayout();
                    w.LayoutUpdated -= Look;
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
        await Ui.Until(() => w.RecordPage.Visibility == Visibility.Collapsed, "the page is gone");
        Assert.Empty(s.Files());
    });

    [Fact] public void The_sound_quality_sets_both_values_and_becomes_custom_when_one_is_changed() => app.Run(async () =>
    {
        using var s = new Session(app);
        var w = await s.Start();
        var opened = Ui.Expect<SettingsWindow>(d =>
        {
            d.ShowPage(2); d.UpdateLayout();
            ComboBox quality = Ui.Field<ComboBox>(d, "QualityBox"), rate = Ui.Field<ComboBox>(d, "SampleRateBox"), bits = Ui.Field<ComboBox>(d, "BitRateBox");
            string Picked(ComboBox box) => (string)((ComboBoxItem)box.SelectedItem).Tag;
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

    /// <summary>A stereo microphone from the recording through the real encoder to the edit: both channels stay, and keep their balance.</summary>
    [Fact] public void A_stereo_recording_stays_stereo_and_keeps_its_balance() => app.Run(async () =>
    {
        using var s = new Session(app);
        s.Platform.Recorder.Channels = 2;
        var w = await s.Start();
        async Task<string> Record(Func<int, int, short> sample)
        {
            var before = s.Files();
            Ui.Click(w.RecordBtn);
            await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
            s.Platform.Recorder.Opened[^1].Hear(5, sample);
            Ui.Click(w.RecordStopBtn);
            await Ui.Until(() => s.Files().Length == before.Length + 1 && w.RecordBtn.Opacity == 1, "the recording is saved", 30);
            return Path.Combine(s.Folder, s.Files().Except(before).Single());
        }
        static short Tone(int i, double hz, double level) => (short)(level * Math.Sin(2 * Math.PI * hz * i / 44_100));
        static (int Channels, double Left, double Right) Loudness(string file)
        {
            using var reader = new NAudio.Wave.MediaFoundationReader(file);
            var sound = NAudio.Wave.WaveExtensionMethods.ToSampleProvider(reader);
            var channels = sound.WaveFormat.Channels;
            double left = 0, right = 0; var buffer = new float[channels * 4096];
            for (int n; (n = sound.Read(buffer, 0, buffer.Length)) > 0;)
                for (var i = 0; i + channels <= n; i += channels) { left += buffer[i] * buffer[i]; right += buffer[i + channels - 1] * buffer[i + channels - 1]; }
            return (channels, Math.Sqrt(left), Math.Sqrt(right));
        }

        var stereo = await Record((i, c) => c == 0 ? Tone(i, 440, 1600) : Tone(i, 660, 800));
        var (channels, l, r) = Loudness(stereo);
        Assert.Equal(2, channels);
        Assert.InRange(l / r, 1.8, 2.2);
        Assert.Equal(2, WindowsAudioProperties.Read(stereo).Channels);
        new AudioTools().NormalizeInPlace(stereo);
        var (after, l2, r2) = Loudness(stereo);
        Assert.Equal(2, after);
        Assert.True(l2 > l * 1.2, "it became louder");
        Assert.InRange(l2 / r2, 1.8, 2.2);
        using (var wav = new AudioTools().DecodeTo16kWav(stereo)) Assert.InRange(wav.Length, 4.8 * 32000, 5.4 * 32000);   // mono for the transcription

        // Only the right one has sound: mono, not on one ear.
        var (one, only, _) = Loudness(await Record((i, c) => c == 0 ? (short)0 : Tone(i, 440, 1600)));
        Assert.Equal(1, one);
        Assert.True(only > 0);
    });

    /// <summary>Editing a recording (loudness) encodes it again: at the bitrate it had, not at a fixed one.</summary>
    [Fact] public void An_edited_recording_keeps_its_bitrate() => app.Run(() =>
    {
        var dir = Directory.CreateDirectory(Path.Combine(app.Root, "bitrate-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        foreach (var bitRate in new[] { 96_000, 160_000 })
        {
            string wav = Path.Combine(dir, bitRate + ".wav"), file = Path.Combine(dir, bitRate + ".m4a");
            Wav.WriteTone(wav, 8, 44_100);
            new WindowsRecorder().EncodeM4a(wav, file, bitRate);
            var before = File.ReadAllBytes(file);
            new AudioTools().NormalizeInPlace(file);
            Assert.NotEqual(before, File.ReadAllBytes(file));
            Assert.Equal(bitRate, RecordingFormat.NearestBitRate(AudioTools.BitRateOf(file)));
        }
        return Task.CompletedTask;
    });

    [Fact] public void The_list_runs_on_below_the_record_button_and_its_last_entry_scrolls_past_it() => app.Run(async () =>
    {
        using var s = new Session(app);
        var names = Enumerable.Range(1, 28).Select(day => s.Note($"2026-11-{day:00} 0900 - Note {day}", audio: false)).ToArray();
        var w = await s.Start();
        var list = w.NotesList;
        var scroller = Ui.All<ScrollViewer>(list).First();
        double Bottom(FrameworkElement e, double height) => e.TranslatePoint(new Point(0, height), w).Y;
        var button = w.RecordBtn.TranslatePoint(new Point(0, 0), w);
        // At the top: entries are drawn, and can be clicked, down to the status bar on both sides of the button.
        Assert.InRange(Bottom(list, list.ActualHeight) - Bottom(scroller, scroller.ViewportHeight), 0, 2);   // the list has a hairline of its own
        Assert.True(Bottom(list, list.ActualHeight) >= button.Y + w.RecordBtn.ActualHeight + 17, "the list reaches below the button");
        bool OnRow(Point p)
        {
            for (var d = w.InputHitTest(p) as DependencyObject; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d)) if (d is ListBoxItem) return true;
            return false;
        }
        var beside = Enumerable.Range(0, 12).Select(i => new Point(button.X - 30, button.Y + i * 5)).ToArray();
        Assert.Contains(beside, OnRow);
        if (Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            Shot(w, (FrameworkElement)w.Content, Path.Combine(shots, "main-list-top.png"));
        }
        // At the end: the last entry stands above the button, also after the one that was last is gone.
        async Task LastIsClear(string last)
        {
            scroller.ScrollToEnd();
            await Ui.Until(() => { scroller.ScrollToEnd(); list.UpdateLayout(); return scroller.VerticalOffset >= scroller.ScrollableHeight - 1; }, "the list is at its end");
            await Ui.Settle();
            Assert.Equal(last, list.Items[^1]);
            var row = s.Row(last);
            Assert.True(Bottom(row, row.ActualHeight) <= button.Y, $"\"{last}\" ends at {Bottom(row, row.ActualHeight)}, the button begins at {button.Y}");
            Assert.Single(Ui.All<ListBoxItem>(list), r => r.Margin.Bottom > 0);
        }
        await LastIsClear(names[0]);
        if (Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } end) Shot(w, (FrameworkElement)w.Content, Path.Combine(end, "main-list-end.png"));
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
        await Ui.Until(() => w.RecordBtn.Visibility == Visibility.Collapsed, "the button is not there");
        var scroller = Ui.All<ScrollViewer>(w.NotesList).First();
        async Task<double> RoomAtTheEnd()
        {
            await Ui.Until(() => { scroller.ScrollToEnd(); w.NotesList.UpdateLayout(); return scroller.VerticalOffset >= scroller.ScrollableHeight - 1; }, "the list is at its end");
            await Ui.Settle();
            return s.Row(names[0]).Margin.Bottom;
        }
        Assert.Equal(0, await RoomAtTheEnd());
        if (Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            Shot(w, (FrameworkElement)w.Content, Path.Combine(shots, "main-no-microphone.png"));
        }

        s.Platform.Recorder.Connected = true;
        await Ui.Until(() => w.RecordBtn.Visibility == Visibility.Visible, "the button comes with the microphone");
        Assert.Equal(LastRowRoom.Height, await RoomAtTheEnd());

        // Unplugged while it records: the page keeps its buttons, and the recording is saved.
        Ui.Click(w.RecordBtn);
        await Ui.Until(() => w.RecordPage.Opacity == 1, "the recording page has faded in");
        s.Platform.Recorder.Speak(2);
        s.Platform.Recorder.Connected = false;
        await Ui.Until(() => w.RecordBtn.Visibility == Visibility.Collapsed, "the button is gone");
        Assert.True(w.RecordPage.IsVisible && w.RecordStopBtn.IsVisible && w.RecordStopBtn.IsEnabled);
        Ui.Click(w.RecordStopBtn);
        await Ui.Until(() => s.Files().Length == 29 && w.RecordPage.Visibility == Visibility.Collapsed, "the recording is saved and the page is gone", 30);
        Assert.False(w.RecordBtn.IsVisible);
    });

    /// <summary>The real sound system of this computer; a build server has no microphone, and that is an answer too.</summary>
    [Fact] public void Windows_says_whether_there_is_a_microphone_and_lets_Jotter_watch() => app.Run(() => Task.Run(() =>
    {
        var recorder = new WindowsRecorder();
        using (recorder.WatchMicrophones(() => { }))
            Assert.Equal(recorder.Microphones().All.Count > 0, recorder.HasMicrophone());
    }));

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
            meter.Visibility = Visibility.Hidden;
            Assert.False(meter.Moving);
            meter.Show([0.1f, 0.2f, 0.1f, 0.3f, 0.3f], 5, animate: true);
            Assert.False(meter.Moving);
        }
        finally { window.Close(); }
    });

    /// <summary>Pictures of the main window, the recording page and the pages "Files" and "Tuning", for looking at.</summary>
    [Fact] public void The_recording_page_is_drawn_in_both_themes() => app.Run(async () =>
    {
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var (theme, language) in new[] { ("dark", "en"), ("light", "de") })
        {
            using var s = new Session(app);
            s.Settings.Theme = theme; s.Settings.UiLanguage = language;
            Theme.Apply(theme); Strings.Language = language;
            s.Note(Dentist); s.Note(Milk);
            var w = await s.Start();
            w.NotesList.SelectedItem = Dentist;
            await Ui.Settle();
            Shot(w, (FrameworkElement)w.Content, Path.Combine(shots, $"main-{theme}-{language}.png"));
            Ui.Click(w.RecordBtn);
            await Ui.Until(() => w.RecordPage.Opacity == 1 && w.RecordBtn.Opacity == 0, "the recording page has faded in");
            s.Platform.Recorder.Speak(42);
            await Ui.Until(() => w.RecordTime.Text == "00:42", "the time runs");
            await Ui.Settle();
            Shot(w, (FrameworkElement)w.Content, Path.Combine(shots, $"recording-{theme}-{language}.png"));
            Ui.Click(w.RecordStopBtn);
            await Ui.Until(() => w.RecordPage.Visibility == Visibility.Collapsed, "the recording is saved", 30);
            var opened = Ui.Expect<SettingsWindow>(d =>
            {
                foreach (var (page, name) in new[] { (0, "general"), (1, "files"), (2, "tuning"), (3, "transcription"), (4, "online") })
                {
                    d.ShowPage(page); d.UpdateLayout();
                    Shot(d, (FrameworkElement)d.Content, Path.Combine(shots, $"settings-{name}-{theme}-{language}.png"));
                }
                foreach (var box in new[] { "tEnabled", "longOnly", "xEnabled" }) Ui.Click(Ui.Field<CheckBox>(Ui.Field<ApiPage>(d, "api"), box));
                d.UpdateLayout();
                Shot(d, (FrameworkElement)d.Content, Path.Combine(shots, $"settings-online-used-{theme}-{language}.png"));
                Ui.Field<CheckBox>(d, "LlmBox").IsChecked = true;
                Ui.Choose(Ui.Field<ComboBox>(Ui.Field<ApiPage>(d, "api"), "fallback"), "always");
                d.ShowPage(3); d.UpdateLayout();
                Shot(d, (FrameworkElement)d.Content, Path.Combine(shots, $"settings-transcription-used-{theme}-{language}.png"));
                Ui.Click(d.CancelBtn);
            });
            Ui.Click(w.SettingsBtn);
            await opened.Done();
        }
    });

    /// <summary>Pictures of the help for API keys, kept like those of the Drive dialog.</summary>
    [Fact] public void The_help_for_API_keys_is_drawn_in_both_themes() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var (theme, language) in new[] { ("dark", "en"), ("light", "en"), ("dark", "de") })
        {
            Theme.Apply(theme); Strings.Language = language;
            var help = new ApiKeyHelpWindow();
            help.Show();
            await Ui.Until(() => help.IsLoaded, "the help is shown");
            await Ui.Settle();
            var file = Path.Combine(shots, $"api-key-help-{theme}-{language}.png");
            Shot(help, (FrameworkElement)help.Content, file);
            Assert.True(new FileInfo(file).Length > 2000, "the picture of the help is empty");
            help.Close();
        }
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
            Assert.Equal(ask ? 2 : 1, Ui.All<Button>(d).Count());
            Ui.Click(Ui.All<Button>(d).First(b => click ? b.IsDefault : b.IsCancel));
        });
        Assert.Equal(expected, await ((IMainView)w).ShowGeminiCreditAsync(question));
        opened.AssertAnswered();
    });

    /// <summary>Pictures of that notice, kept like those of the Drive dialog.</summary>
    [Fact] public void The_notice_about_missing_Gemini_credit_is_drawn_in_both_themes() => app.Run(async () =>
    {
        using var s = new Session(app);
        await s.Start();
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        foreach (var (theme, language, ask) in new[] { ("dark", "de", true), ("light", "en", true), ("dark", "en", false) })
        {
            Theme.Apply(theme); Strings.Language = language;
            var notice = new GeminiCreditWindow(ask ? Strings.Get("GeminiCreditAsk", Strings.Get("FallbackTaskTranscription")) : null);
            notice.Show();
            await Ui.Until(() => notice.IsLoaded, "the notice is shown");
            await Ui.Settle();
            var file = Path.Combine(shots, $"gemini-credit-{theme}-{language}.png");
            Shot(notice, (FrameworkElement)notice.Content, file);
            Assert.True(new FileInfo(file).Length > 2000, "the picture of the notice is empty");
            notice.Close();
        }
    });

    /// <summary>Draws a part of a window into a PNG at twice its size, on the window's background.</summary>
    static void Shot(Window window, FrameworkElement part, string file)
    {
        part.UpdateLayout();
        var margin = part.Margin;
        var size = new Size(part.ActualWidth + margin.Left + margin.Right, part.ActualHeight + margin.Top + margin.Bottom);
        var drawing = new System.Windows.Media.DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(window.Background, null, new Rect(size));
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(part) { Stretch = System.Windows.Media.Stretch.None }, null, new Rect(margin.Left, margin.Top, part.ActualWidth, part.ActualHeight));
        }
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(size.Width * 2), (int)Math.Ceiling(size.Height * 2), 192, 192, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        png.Save(stream);
    }
}
