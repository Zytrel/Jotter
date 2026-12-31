using Jotter.Core;

namespace Jotter.Desktop;

// The list of notes: what is in the folder, what the search and the filters ("Unread", the star) leave of it, and the marks of the entries.
public sealed partial class MainPresenter
{
    /// <summary>Redraws the list entries (gold "new" dots, tooltip language) without touching the selection.</summary>
    void RefreshDots()
    {
        NoteRows.IsUnread = unread.IsUnread;
        NoteRows.IsStarred = IsStarred;
        RefreshRows();
        UpdateListHeader();
    }
    bool refreshingDots;

    /// <summary>Starred notes: protected from deleting; shared through Drive.</summary>
    readonly Stars stars;

    bool IsStarred(string name)
    {
        try { return stars.IsStarred(name); }
        catch (Exception ex) { Log.Error("Reading the stars failed", ex); return false; }   // deleting reads them again and fails there
    }

    public async Task ToggleStarAsync(string name)
    {
        try { stars.Set(name, !stars.IsStarred(name)); }
        catch (Exception ex)
        {
            Log.Error("Saving the star failed for " + name, ex);
            await view.AskAsync(ex.Message);
            return;
        }
        RefreshRows();
        if (view.StarredOnly) ApplyFilter();   // the note may have to leave the list (or come back)
        SyncStarSoon();
    }

    string? Selected => view.SelectedNote;

    bool HasAudio(string name) => NoteFiles.FindAudio(folder, name) != null;

    string AudioPath(string name) => NoteFiles.FindAudio(folder, name) ?? throw new FileNotFoundException("No recording for " + name);

    // The list shows the notes that pass the search box and the filters; allNames is everything in the folder.
    List<string> allNames = new();
    Dictionary<string, string> audioPaths = new(FileNames.Comparer);
    string listedFolder = "";
    readonly Dictionary<string, (DateTime Written, string Text)> searchTexts = new();   // transcripts read for the search, by note name
    List<string>? listed;   // the notes the list shows

    /// <param name="readLengths">false while new recordings may still be being written: their length is read with the next look at the folder.</param>
    void RefreshList(bool readLengths = true)
    {
        var sel = Selected;
        if (!AudioFolder.IsUsable(folder))
        {
            recordingCount = null; allNames = new(); audioPaths = new(FileNames.Comparer);
            if (listed is { Count: > 0 }) SetNotes(new List<string>());
            UpdateListHeader();
            return;
        }
        var before = listedFolder == folder ? allNames : null;
        if (listedFolder != folder)
        {
            if (listedFolder.Length != 0) ReleaseAudioProbes();
            listedFolder = folder;
            audioPaths = new(FileNames.Comparer);
            NoteRows.Durations.Clear(); NoteRows.Openings.Clear(); searchTexts.Clear();
        }
        // (the unread state is synced below, once the names are known)
        var files = NoteProcessor.ListFiles(folder);
        var known = NoteFiles.Names(files);
        allNames = WithoutPending(known, before);   // a note that can still be brought back is not listed
        ReadOpenings();
        // Keep the paths from this listing. Looking up each length separately would search the directory once per recording.
        var audio = new Dictionary<string, string>(FileNames.Comparer);
        int count = 0;
        foreach (var path in files.Where(NoteFiles.IsAudio))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (pendingDelete is { } gone && name == gone.Name) continue;
            audio.TryAdd(name, path);
            count++;
        }
        if (audioPaths.Keys.Any(n => !audio.ContainsKey(n))) ForgetMeasuredSoon();   // deleted, here or by a sync, or renamed
        if (readLengths) audioPaths = audio;
        recordingCount = count;
        // The open note has another name now (a run gave it its title, a sync brought the name from another device): the page
        // goes with it. It used to lose its note: without edits it closed, and edits that were typed could not be saved any more.
        if ((shownNote ?? sel) is { } open && before != null && NoteNaming.RenamedTo(open, before, allNames) is { } renamed)
        {
            FollowRename(open, renamed);
            if (sel == open || sel == null) sel = renamed;
        }
        var marksBefore = listed?.Distinct().ToDictionary(n => n, Marks);   // "Note.m4a" beside "Note.wav" is listed twice
        var dotsChanged = unread.Sync(folder, known);
        if (sel != null && IsVisible && unread.MarkRead(sel)) { dotsChanged = true; SyncReadSoon(); }   // the note on screen is not "new" any more
        UpdateBadge();   // new notes while hidden in the tray, or the last of them is gone
        toHandle = ScanPlan.Build(files, noSpeech).Statuses(failedFiles);
        if (TakeStatuses()) dotsChanged = true;   // the rows are redrawn
        var names = Filtered(allNames, keep: sel);
        if (listed is { } current && current.SequenceEqual(names))
        {
            if (dotsChanged && names.Any(n => marksBefore![n] != Marks(n))) RefreshDots();   // not for a note that only left the folder
            if (sel != null) PickUpTranscript(sel);
            UpdateHeader();
            UpdateListHeader();
            if (readLengths) StartDurationScan();
            return;
        }
        NoteRows.IsUnread = unread.IsUnread;
        NoteRows.IsStarred = IsStarred;
        SetNotes(names);
        // The entries that stayed are not drawn anew: only when a mark of one of them changed.
        if (marksBefore != null && names.Any(n => marksBefore.TryGetValue(n, out var marks) && marks != Marks(n))) RefreshRows();
        if (sel != null && names.Contains(sel))
        {
            if (Selected != sel) view.SelectedNote = sel;
            else if (shownNote != sel || HasAudio(sel) == shownOrphan) SelectionChanged();   // the page is empty (another folder), or the recording came or went
            else
            {
                PickUpTranscript(sel);
                if (!shownOrphan) LoadPeaks(sel);   // deleting another note stops a waveform that is still being read
            }
        }
        UpdateHeader();
        UpdateListHeader();
        if (readLengths) StartDurationScan();
    }

    (bool Unread, NoteStatus? Status) Marks(string name) => (unread.IsUnread(name), NoteRows.Statuses.TryGetValue(name, out var s) ? s : null);

    // ---- The marks for "being worked on" and "waits" ----
    IReadOnlyDictionary<string, NoteStatus> toHandle = new Dictionary<string, NoteStatus>();   // what the last look at the folder found waiting or failed
    string? workingOn;   // the note a run has in hand
    readonly HashSet<string> workNext = new(FileNames.Comparer);   // finished notes that the run does again after it: the folder does not tell that they wait

    /// <summary>The run turns to this note.</summary>
    void WorkOn(string path)
    {
        workingOn = Path.GetFileNameWithoutExtension(path);
        workNext.Remove(workingOn);
        ShowWork();
    }

    /// <summary>These finished notes are done again, one after the other.</summary>
    void WorkNext(IEnumerable<string> paths)
    {
        workNext.UnionWith(paths.Select(p => Path.GetFileNameWithoutExtension(p)));
        ShowWork();
    }

    void EndWork()
    {
        workingOn = null;
        workNext.Clear();
        ShowWork();
    }

    void ShowWork() { if (TakeStatuses()) RefreshRows(); }

    /// <summary>Puts the marks together; false when none changed.</summary>
    bool TakeStatuses()
    {
        var now = new Dictionary<string, NoteStatus>(toHandle, FileNames.Comparer);
        foreach (var name in workNext) now.TryAdd(name, NoteStatus.Waiting);
        if (workingOn != null) now[workingOn] = NoteStatus.Working;
        if (now.Count == NoteRows.Statuses.Count && !now.Except(NoteRows.Statuses).Any()) return false;
        NoteRows.Statuses = now;
        return true;
    }

    /// <summary>
    /// Shows a transcript that was written meanwhile for the open note. Nothing else of the page is touched: choosing the note
    /// again would stop playback and reload the transcript (the caret jumps) after every processed file.
    /// </summary>
    void PickUpTranscript(string name)
    {
        if (shownNote != name || transcriptDirty || ReadTranscript(name) is not { } text) return;
        if (text != view.TranscriptText) SetTranscript(name, text);
        else { words = null; FollowNewText(); }   // the same text can have got its times
        if (unreadableNote == name) { unreadableNote = null; view.TranscriptReadOnly = false; }   // it can be read now
    }

    /// <summary>The open note was renamed by something else: its boxes belong to the new name, and what is typed in them stays.</summary>
    void FollowRename(string old, string name)
    {
        var titleTyped = titleNote == old && TitleDirty;
        if (shownNote == old) shownNote = name;
        if (titleNote == old)
        {
            titleNote = name;
            if (!titleTyped) view.TitleText = TitleFor(name);   // a title that was typed stays an edit of the note
        }
        if (unreadableNote == old) unreadableNote = name;
        if (editedNotes.Remove(old)) editedNotes.Add(name);   // keep asking before Re-transcribe replaces hand edits
        // Only the title is being edited: the transcript that came with the new name (the run just wrote it) is shown.
        if (shownNote == name && !transcriptDirty && ReadTranscript(name) is { } text && text != view.TranscriptText) SetTranscript(name, text);
        UpdateSaveButtons();
        Log.Info($"The open note was renamed: {old} is now {name}");
    }

    /// <summary>Shows these notes, grouped by day (today, yesterday, earlier).</summary>
    void SetNotes(List<string> names)
    {
        listed = names;
        // The window may clear the selection here. With edits that were not saved the page stays as it is meanwhile:
        // a look at the folder must neither ask about them nor take them away (RefreshList selects the note again).
        var keepPage = EditsPending;
        if (keepPage) refreshingDots = true;
        try { view.SetNotes(names); }
        finally { if (keepPage) refreshingDots = false; }
    }

    /// <summary>
    /// The notes that match the search text (in the title or in the transcript) and, with a filter on, are unread, starred or long
    /// (with several on: all of it). The note that is open stays listed even when it was just read or lost its star, so
    /// it does not vanish under the cursor.
    /// </summary>
    List<string> Filtered(List<string> names, string? keep)
    {
        // Every word must be found (in the title or the transcript); case and accents do not matter (see NoteSearch). The
        // redesign had replaced this with one plain substring, so "kleingeld automat" or "munze" found nothing.
        var terms = NoteSearch.Terms(view.SearchText);
        var unreadOnly = view.UnreadOnly;
        var starredOnly = view.StarredOnly;
        var longOnly = view.LongOnly;
        if (terms.Length == 0 && !unreadOnly && !starredOnly && !longOnly) return names;
        return names.Where(n => (n == keep || (!unreadOnly || unread.IsUnread(n)) && (!starredOnly || IsStarred(n)) && (!longOnly || NoteRows.IsLong(n))) && NoteSearch.Matches(n, () => TranscriptOf(n), terms)).ToList();
    }

    /// <summary>The transcript of a note for the search: the text box for the shown note (it may hold unsaved edits), otherwise the .txt, read again only when it changed.</summary>
    string TranscriptOf(string name)
    {
        if (name == shownNote) return view.TranscriptText;
        try
        {
            var txt = new FileInfo(Path.Combine(folder, name + ".txt"));
            if (!txt.Exists) return "";
            if (searchTexts.TryGetValue(name, out var cached) && cached.Written == txt.LastWriteTimeUtc) return cached.Text;
            var text = File.ReadAllText(txt.FullName);
            searchTexts[name] = (txt.LastWriteTimeUtc, text);
            return text;
        }
        catch { return ""; }
    }

    /// <summary>Applies the search box and the filters to the notes that are already known (no new look at the folder).</summary>
    /// <param name="keepOpen">false when the user switches a filter: it then shows the matching notes only, also when the open note is not one of them.</param>
    public void ApplyFilter(bool keepOpen = true)
    {
        var sel = Selected;
        var names = Filtered(allNames, keep: keepOpen ? sel : null);
        if (listed is not { } current || !current.SequenceEqual(names))
        {
            SetNotes(names);
            if (sel != null && names.Contains(sel)) view.SelectedNote = sel;
        }
        UpdateListHeader();
    }

    /// <summary>"Unread 3" on the filter, and the "nothing found" text when a search or the filter leaves the list empty.</summary>
    void UpdateListHeader()
    {
        var filtering = view.SearchText.Trim().Length > 0 || view.UnreadOnly || view.StarredOnly || view.LongOnly;
        var none = filtering && (listed?.Count ?? 0) == 0;
        // Which recordings are long is only known once the length of each has been read.
        var reading = none && view.LongOnly && audioPaths.Keys.Any(n => !NoteRows.Durations.ContainsKey(n));
        view.ShowListHeader(allNames.Count(unread.IsUnread), none && !reading, reading);
    }

    // ---- Lengths for the list and the waveform of the open note: read in the background ----
    // Both open recordings for a moment. Renaming, deleting and processing must never find a file held open by them, so
    // ReleaseAudioProbes stops both and waits until the files are closed.
    CancellationTokenSource probes = new();
    Task? durationTask, peaksTask;
    string? peaksNote;

    void ReleaseAudioProbes()
    {
        probes.Cancel();
        try { Task.WaitAll(new[] { durationTask, peaksTask }.Where(t => t != null).Cast<Task>().ToArray(), 3000); } catch { /* the tasks report nothing */ }
        durationTask = peaksTask = null; peaksNote = null;
        probes = new CancellationTokenSource();
    }

    /// <summary>Reads the length of the recordings that have none yet, for the second line of the list entries.</summary>
    void StartDurationScan()
    {
        if (scanning || driveSyncing || durationTask != null || listedFolder != folder) return;
        // LongOnly cannot include a recording until its duration is known, even if it is still untitled.
        var paths = audioPaths;
        var todo = paths.Where(pair => !NoteRows.Durations.ContainsKey(pair.Key)).ToList();
        if (todo.Count == 0) return;
        var token = probes.Token;
        durationTask = Task.Run(() =>
        {
            int done = 0;
            foreach (var (n, path) in todo)
            {
                if (token.IsCancellationRequested) return;
                TimeSpan length;
                try { length = platform.AudioPlayer.Duration(path); }
                catch { length = TimeSpan.Zero; }
                if (token.IsCancellationRequested) return;
                NoteRows.Durations[n] = length;
                if (++done % 40 == 0) ui.Post(RefreshRows);
            }
            ui.Post(() =>
            {
                if (token.IsCancellationRequested) return;
                durationTask = null;
                RefreshRows();
                if (view.LongOnly) ApplyFilter();
                if (paths != audioPaths) StartDurationScan();
            });
        });
    }

    Task? openingsTask;
    bool openingsAgain;   // the folder changed while they were being read

    /// <summary>Reads how the transcripts begin, for the entries of the look "Modern". Only files that changed are opened.</summary>
    void ReadOpenings()
    {
        if (settings.Look != "modern") return;
        if (openingsTask is { IsCompleted: false }) { openingsAgain = true; return; }
        openingsAgain = false;
        var (dir, names) = (folder, allNames);
        openingsTask = Task.Run(() =>
        {
            var changed = false;
            foreach (var n in names)
            {
                try
                {
                    var txt = new FileInfo(Path.Combine(dir, n + ".txt"));
                    if (!txt.Exists) { changed |= NoteRows.Openings.TryRemove(n, out _); continue; }
                    if (NoteRows.Openings.TryGetValue(n, out var known) && known.Written == txt.LastWriteTimeUtc) continue;
                    // Held open for a moment only, and never in the way of a rename, a delete or a new transcript.
                    using var reader = new StreamReader(new FileStream(txt.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                    var start = new char[600];
                    var text = NoteRows.OpeningOf(new string(start, 0, reader.ReadBlock(start)));
                    NoteRows.Openings[n] = (txt.LastWriteTimeUtc, text);
                    changed |= known.Text != text;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // read with the next look at the folder
            }
            ui.Post(() =>
            {
                if (dir != folder) NoteRows.Openings.Clear();   // the same names in another folder are other notes
                if (changed) RefreshRows();
                if (openingsAgain || dir != folder) { openingsTask = null; ReadOpenings(); }
            });
        });
    }

    /// <summary>Redraws the list entries without counting as a new selection.</summary>
    void RefreshRows()
    {
        refreshingDots = true;
        try { view.RefreshRows(); } finally { refreshingDots = false; }
    }
}
