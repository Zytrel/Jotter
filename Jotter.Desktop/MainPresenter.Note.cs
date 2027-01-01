using Jotter.Core;

namespace Jotter.Desktop;

// The open note: its transcript and title (both can be edited), its recording (waveform, edits, info) and deleting it.
public sealed partial class MainPresenter
{
    // Transcript and title editing, as in the Android app: an edit is written only by its "Save changes" button (Ctrl+S; Enter in the title).
    // Leaving the note with edits that were not saved asks first (another note, closing, Re-transcribe, Delete, the settings).
    string? shownNote;        // note whose transcript is in the box
    bool transcriptDirty, settingTranscript;
    string savedTranscript = "";   // the text in its file
    readonly HashSet<string> editedNotes = new();   // edited by hand in this session: Re-transcribe asks first

    void SetTranscript(string? note, string text)
    {
        savedTranscript = text; words = null;
        settingTranscript = true; view.TranscriptText = text; settingTranscript = false;
        shownNote = note; transcriptDirty = false;
        UpdateSaveButtons();
    }

    string? unreadableNote;   // the open note, while its transcript could not be read (see SelectionChanged)

    /// <summary>
    /// The transcript of a note; "" when it has none. Null when the file is there but cannot be read right now (another program
    /// holds it): choosing a note or a look at the folder must not end Jotter for that.
    /// </summary>
    string? ReadTranscript(string name)
    {
        var txt = Path.Combine(folder, name + ".txt");
        try { return File.Exists(txt) ? File.ReadAllText(txt) : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Reading the transcript failed for " + name, ex); return null; }
    }

    /// <summary>The user changed the text of the transcript.</summary>
    public void TranscriptChanged() { FollowNewText(); if (!settingTranscript && shownNote != null) { transcriptDirty = true; UpdateSaveButtons(); } }

    /// <summary>The user changed the text of the title box.</summary>
    public void TitleChanged() => UpdateSaveButtons();

    /// <summary>The title box holds another title than the note has. An emptied box does not count: a note cannot lose its title.</summary>
    bool TitleDirty => titleNote != null && view.TitleText.Trim() is { Length: > 0 } typed && typed != TitleFor(titleNote);

    /// <summary>Title or transcript hold edits that were not saved.</summary>
    bool EditsPending => transcriptDirty || TitleDirty;

    /// <summary>Each "Save changes" button is there only while its box holds an edit that was not saved.</summary>
    void UpdateSaveButtons()
    {
        view.TranscriptSaveVisible = transcriptDirty;
        view.TitleSaveVisible = TitleDirty;
    }

    /// <summary>Ctrl+S: what the two "Save changes" buttons do. The transcript first, so that one sync takes both to Drive.</summary>
    public async Task SaveEditsAsync()
    {
        if (!TitleDirty) { SaveTranscriptEdit(); return; }
        if (!SaveTranscript()) await TellNotSavedAsync();
        await CommitRenameAsync();   // ends with the sync
    }

    /// <summary>
    /// "Save changes" under the transcript: saves the edit, and Drive follows right away as after a new title. It used to wait
    /// for the next look at Drive by the clock, which never comes with "Manual only".
    /// </summary>
    public bool SaveTranscriptEdit()
    {
        if (!transcriptDirty) return true;
        if (!SaveTranscript()) { _ = TellNotSavedAsync(); return false; }
        _ = SyncNowAsync();
        return true;
    }

    /// <summary>The status line alone is overwritten by the next step of a run, so a failed save is said in a message too.</summary>
    Task TellNotSavedAsync() => view.AskAsync(Strings.Get("TranscriptNotSaved"));

    /// <summary>
    /// Before the open note is left or replaced: asks whether edits that were not saved may go. True when there are none
    /// or the user gave them up (the boxes then show the saved state again); false to stay and keep editing.
    /// </summary>
    async Task<bool> LeaveEditsAsync()
    {
        if (!EditsPending) return true;
        var question = transcriptDirty && TitleDirty ? "DiscardEdits" : transcriptDirty ? "DiscardTranscript" : "DiscardTitle";
        if (!await view.ConfirmDiscardAsync(Strings.Get(question)))
        {
            if (transcriptDirty) view.FocusTranscript(); else view.FocusTitle();
            return false;
        }
        if (titleNote != null) view.TitleText = TitleFor(titleNote);
        if (transcriptDirty && shownNote != null) SetTranscript(shownNote, ReadTranscript(shownNote) ?? "");
        UpdateSaveButtons();
        return true;
    }

    /// <summary>What made each transcript (info window); shared through Drive.</summary>
    readonly TranscriptSources sources;
    /// <summary>What wrote each title (info window); shared through Drive as well.</summary>
    readonly TranscriptSources titleSources;
    /// <summary>Notes the local model transcribed while the online service was away; they are done again when it is back.</summary>
    readonly CloudRedoQueue redo;

    /// <summary>The key of a transcript file as it is now; null when there is none.</summary>
    static string? SourceKey(string txt)
    {
        try { return File.Exists(txt) ? TranscriptSource.Key(Path.GetFileNameWithoutExtension(txt), TranscriptSources.Md5Of(txt)) : null; }
        catch (IOException) { return null; }
    }

    /// <summary>Writes an edited transcript to its file, without a sync. False when that failed (the status line says why).</summary>
    public bool SaveTranscript()
    {
        if (!transcriptDirty || shownNote == null) return true;
        try
        {
            var txt = Path.Combine(folder, shownNote + ".txt");
            // Note deleted or renamed meanwhile: nothing to write to. A transcript-only note has no recording but its .txt exists.
            if (!File.Exists(txt) && !HasAudio(shownNote)) throw new FileNotFoundException(txt);
            var before = SourceKey(txt);
            AtomicFile.WriteAllText(txt, view.TranscriptText);
            wordTimes.Move(savedTranscript, view.TranscriptText);
            savedTranscript = view.TranscriptText;
            if (before != null && SourceKey(txt) is { } after) sources.Move(before, after);
            transcriptDirty = false;
            ReadOpenings();
            editedNotes.Add(shownNote);
            UpdateSaveButtons();
            Log.Info("Transcript edited and saved: " + shownNote);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Saving the edited transcript failed", ex);
            SetStatus(Strings.Get("TranscriptSaveFailed", ex.Message));
            return false;
        }
    }

    // Keep the visible analysis separate from the probe in flight. Sync can cancel a
    // probe without invalidating the controls for the recording already on screen.
    string? titleNote;
    string? analyzedNote;
    AudioAnalysis? analysis;
    AudioEditHistory.Edit? audioEdit;
    (long, DateTime)? analyzedVersion;

    void LoadPeaks(string? name)
    {
        if (name == peaksNote && name != null) return;
        peaksNote = null;
        if (name == null || analyzedNote != name)
        {
            analyzedNote = null;
            analysis = null;
            audioEdit = null;
            view.WavePeaks = null;
            view.WavePauses = [];
            view.HideAudioActions();
        }
        if (name == null) return;
        string path;
        try { path = AudioPath(name); } catch { return; }
        peaksNote = name;
        var token = probes.Token;
        var version = VersionOf(path);
        var declick = settings.DeclickAudio;   // the offers must match what an edit will do
        // Measured before: shown together with the note. Reading the whole file, below, only checks it. The line used to be gone
        // until then, and the date and the title moved with every note that was opened.
        if (analyzedNote != name)
        {
            if (lab.Known(path, 400, declick, findThumps: true) is { } known && PeekAudioEdit(path, out var before)) ShowAnalysis(name, known, before, version);
            else if (Loudness.CanNormalize(path)) view.ExpectAudioActions();
        }
        // A run renames and rewrites recordings and must never find one held open by us. So during a run the waveform is
        // measured from a copy. (It used to wait for the end of the run: no waveform for minutes while a local model worked.)
        var aside = scanning;
        peaksTask = Task.Run(() =>
        {
            try
            {
                var a = lab.Analyze(path, 400, () => token.IsCancellationRequested || peaksNote != name, declick, findThumps: true, aside: aside);
                if (a == null || token.IsCancellationRequested) return;
                var edit = ReadAudioEdit(path);
                ui.Post(() =>
                {
                    if (token.IsCancellationRequested || peaksNote != name || Selected != name) return;
                    ShowAnalysis(name, a, edit, version);
                });
            }
            catch (Exception ex)
            {
                // During a run the recording may just have been renamed or replaced: the end of the run reads it again.
                if (aside && ex is IOException or UnauthorizedAccessException) Log.Info($"Waveform of {name} not read during the run: {ex.Message}");
                else Log.Error("Reading the waveform failed for " + name, ex);
                ui.Post(() => { if (peaksNote == name && !token.IsCancellationRequested) peaksNote = null; });   // may be tried again
            }
        });
    }

    AudioEditHistory.Edit? ReadAudioEdit(string path)
    {
        try { return Loudness.CanNormalize(path) ? lab.History.Read(path) : null; }
        catch (Exception ex) { Log.Error("Reading audio history failed for " + path, ex); return null; }
    }

    bool PeekAudioEdit(string path, out AudioEditHistory.Edit? edit)
    {
        edit = null;
        return !Loudness.CanNormalize(path) || lab.History.TryPeek(path, out edit);
    }

    /// <param name="version">Which version of the audio was measured (<see cref="VersionOf"/>).</param>
    void ShowAnalysis(string name, AudioAnalysis a, AudioEditHistory.Edit? edit, (long, DateTime)? version)
    {
        var same = analyzedNote == name && analysis == a && audioEdit == edit;
        analyzedNote = name;
        view.WavePauses = total <= TimeSpan.Zero ? []
            : a.Pauses.Select(p => (p.Start / total.TotalMilliseconds, Math.Min(1, p.End / total.TotalMilliseconds))).ToList();
        view.WavePeaks = a.Peaks;
        analysis = a;
        audioEdit = edit;
        analyzedVersion = version;
        LeaveOutSilence();
        if (!same) RenderAudioActions();
    }

    void RenderAudioActions()
    {
        if (analysis is not { } a || analyzedNote is not { } name || name != Selected) return;
        if (NoteFiles.FindAudio(folder, name) is not { } path || !Loudness.CanNormalize(path))
        {
            view.HideAudioActions();
            return;
        }
        var items = new List<AudioActionItem>();
        void ActionText(string key, bool done, AudioAction action) =>
            items.Add(new(Strings.Get(key), done ? null : () => _ = EditAudioAsync(name, action)));
        if (audioEdit?.Declicked == true) ActionText("Declicked", true, AudioAction.Declick);
        else if (a.Thumps > 0) ActionText("DeclickNow", false, AudioAction.Declick);
        var denoised = audioEdit?.Denoised == true;
        ActionText(denoised ? "Denoised" : "DenoiseNow", denoised, AudioAction.Denoise);
        var normalized = IsNormalized(audioEdit, a);
        ActionText(normalized ? "Normalized" : "NormalizeNow", normalized, AudioAction.Normalize);
        if (audioEdit?.Trimmed == true) ActionText("Trimmed", true, AudioAction.Trim);
        else if (a.Keep != null) ActionText("TrimNow", false, AudioAction.Trim);
        view.ShowAudioActions(items, canRestore: audioEdit is { Original: not null, Any: true });
    }

    /// <summary>Back to the recording as it was before the edits.</summary>
    public void RestoreAudio()
    {
        if (analyzedNote is { } name) _ = EditAudioAsync(name, AudioAction.Restore);
    }

    enum AudioAction { Declick, Denoise, Normalize, Trim, Restore }

    /// <summary>Once Jotter keeps a receipt for the file (after an edit or a restore), only the receipt counts:
    /// a trim changes the loudness the analysis measures, and a restored original must offer both actions.
    /// Without one, a recording already at the target loudness counts as normalized.</summary>
    static bool IsNormalized(AudioEditHistory.Edit? edit, AudioAnalysis a) =>
        edit?.Normalized ?? a.Gain == 1;

    async Task EditAudioAsync(string name, AudioAction action)
    {
        if (!await ReadyForActionAsync()) return;
        if (name != Selected || NoteFiles.FindAudio(folder, name) is not { } path) return;
        var edit = audioEdit;
        if (action == AudioAction.Restore && edit?.Original == null) return;
        var a = analysis;
        if (action != AudioAction.Restore && (a == null || analyzedNote != name)) return;
        // After waiting for a sync: only what the line still offers.
        if (action == AudioAction.Normalize && IsNormalized(edit, a!) ||
            action == AudioAction.Trim && (edit?.Trimmed == true || a!.Keep == null) ||
            action == AudioAction.Denoise && edit?.Denoised == true ||
            action == AudioAction.Declick && (edit?.Declicked == true || a!.Thumps == 0)) return;
        // With the switch on, Normalize and Trim turn the thumps down first; De-click does only that.
        var declick = action == AudioAction.Declick || action != AudioAction.Restore && settings.DeclickAudio && edit?.Declicked != true;
        // Already at the target loudness and no thumps to turn down: nothing to encode, the click only records the state.
        var markOnly = action == AudioAction.Normalize && a!.Gain == 1 && (!declick || a.Thumps == 0);
        // Each action changes only its own state: a trim keeps "normalized" even when it shifts the loudness.
        var markNormalized = action == AudioAction.Normalize || action == AudioAction.Trim && IsNormalized(edit, a!);
        var dir = folder;
        var declickSetting = settings.DeclickAudio;
        var backup = OriginalBackup.FromSettings(true, settings.BackupFolder, dir);
        // No receipt, or one that only records states: the audio is still as it was recorded and no copy of it is kept.
        var unsaved = edit == null || edit.Unsaved;
        if (action != AudioAction.Restore && !markOnly && unsaved && !settings.BackupOriginals &&
            await view.AskAsync(Strings.Get("EditBackup", backup?.Folder ?? ""), Ask.OkCancel) != Answer.Ok) return;
        if (scanning && !await ReadyForActionAsync() || name != Selected || dir != folder || audioEdit != edit) return;
        scanning = true;
        trayWork = action switch { AudioAction.Normalize => "TrayNormalize", AudioAction.Trim => "TrayTrim", AudioAction.Declick => "TrayDeclick", AudioAction.Denoise => "TrayDenoise", _ => "TrayRestore" };
        WorkOn(path);
        StopPlayback();
        view.AudioActionsEnabled = false;
        view.CanPlay = false;
        view.WaveWorking = true;   // the bars move like a wave until the edit is done
        StatusKey = "Working"; SetStatus("");   // the status line used to say "idle" during a clicked edit
        try
        {
            var updated = await Task.Run(() =>
            {
                if (action == AudioAction.Restore) lab.History.Restore(path, edit!);
                else
                {
                    if (lab.History.Read(path) != edit) throw new IOException(Strings.Get("AudioChanged"));
                    if (!markOnly)
                    {
                        var copy = unsaved ? backup?.Backup(path) : null;
                        platform.CreateAudioTools(declick, denoise: action == AudioAction.Denoise).EditInPlace(path, action == AudioAction.Normalize, action == AudioAction.Trim, copy);
                    }
                    // Also when the audio stayed the same (nothing to change): the action is done.
                    lab.History.Mark(path, normalized: markNormalized, declicked: declick, touch: markOnly, denoised: action == AudioAction.Denoise);
                }
                var version = VersionOf(path);
                return (Analysis: lab.Analyze(path, 400, () => false, declickSetting, findThumps: true)!, Edit: ReadAudioEdit(path), Version: version);
            });
            if (dir == folder)
            {
                NoteRows.Durations.TryRemove(name, out _);
                if (Selected == name)
                {
                    // Refresh audio only. Re-selecting the note would also replace the
                    // editable transcript and hide both actions during re-analysis.
                    UpdateAudioLength(name);
                    ShowAnalysis(name, updated.Analysis, updated.Edit, updated.Version);
                    RefreshRows();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Audio edit failed for " + path, ex);
            SetStatus(ex.Message);
            if (dir == folder && Selected == name) { view.WavePeaks = null; view.WavePauses = []; }
            return;
        }
        finally
        {
            view.AudioActionsEnabled = true;
            view.CanPlay = Selected is { } selected && HasAudio(selected);
            scanning = false;
            view.WaveWorking = false;
            StatusKey = "Ready"; UpdateHeader();   // an error text set in the catch above stays
        }
        if (dir == folder) await SyncNowAsync();
    }

    /// <summary>The info window of the open note. What is not known (no recording, unreadable stream) is left out.</summary>
    public async Task ShowInfoAsync()
    {
        if (Selected is not { } name) return;
        var dir = folder;
        view.CanInfo = false;
        try
        {
            var processing = ProcessingLine(name);
            var drive = settings.Drive.Usable ? settings.Drive.FolderId : null;
            var rows = await Task.Run(() => InfoRows(dir, name, processing, drive));
            if (Selected == name && dir == folder) await view.ShowNoteInfoAsync(rows);
        }
        catch (Exception ex)
        {
            Log.Error("Reading note info failed for " + name, ex);
            await view.AskAsync(ex.Message);
        }
        finally { view.CanInfo = Selected != null; }
    }

    /// <summary>Same rows in the same order as the Android app's info dialog.</summary>
    List<(string, string)> InfoRows(string dir, string name, string? processing, string? driveFolder)
    {
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        var audio = NoteFiles.FindAudio(dir, name);
        var file = new FileInfo(audio ?? Path.Combine(dir, name + ".txt"));
        AudioProperties? stream = null;
        TimeSpan duration = TimeSpan.Zero;
        if (audio != null)
        {
            try { duration = platform.AudioPlayer.Duration(audio); } catch (Exception ex) { Log.Error("Reading the length failed for " + audio, ex); }
            try { stream = lab.ReadProperties(audio); } catch (Exception ex) { Log.Error("Reading the audio format failed for " + audio, ex); }
        }

        var rows = new List<(string, string)>();
        void Add(string key, string? value) { if (value != null) rows.Add((Strings.Get(key), value)); }
        Add("InfoFileName", file.Name);
        if (audio != null)
        {
            Add("InfoFormat", NoteInfo.FormatName(file.Extension, stream?.Codec));
            var bitrate = stream?.BitsPerSecond ?? NoteInfo.AverageBitrate(file.Length, (long)duration.TotalMilliseconds);
            Add("InfoBitrate", bitrate is { } b ? NoteInfo.Bitrate(b) : null);
            Add("InfoSampleRate", stream?.SampleRate is { } hz ? NoteInfo.SampleRate(hz, culture) : null);
            Add("InfoChannels", stream?.Channels is { } n ? NoteInfo.Channels(n) : null);
            Add("InfoDuration", duration > TimeSpan.Zero ? AudioTime.Format(duration) : null);
        }
        Add("InfoSize", file.Exists ? NoteInfo.Size(file.Length, culture) : null);
        // The date fixed on Drive with the first upload, else the one in the name, else the time of the file.
        var sync = driveFolder == null ? null : new DriveSync(null!, driveFolder, dir);
        var recorded = sync?.RecordedDates()(name) ?? NoteNaming.RecordedAt(name) ?? (file.Exists ? file.LastWriteTime : null);
        Add("InfoRecorded", recorded?.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        var txt = Path.Combine(dir, name + ".txt");
        static string MadeBy(TranscriptSource by) => $"{Strings.Get(by.Cloud ? "InfoCloud" : by.Fallback ? "InfoFallback" : "InfoLocal")} · {by.Details}";
        Add("InfoTranscription", SourceKey(txt) is { } key && sources.Get(key).Source is { } heardBy ? MadeBy(heardBy) : null);
        Add("InfoTitle", titleSources.Get(TranscriptSource.TitleKey(name)).Source is { } titledBy ? MadeBy(titledBy) : null);
        Add("InfoProcessing", processing ?? HistoryLine(audio));
        if (sync != null)
        {
            var files = new[] { audio, File.Exists(txt) ? txt : null }.OfType<string>().ToList();
            Add("InfoSync", files.Select(sync.ProblemOf).FirstOrDefault(p => p != null) is { } problem
                ? $"{Strings.Get("InfoSyncFailed")} · {Strings.Get(problem == DriveSync.NameProblem ? "InfoSyncName" : "InfoSyncFile")}"
                : Strings.Get(files.All(sync.SyncedCheck()) ? "InfoSynced" : "InfoNotSynced"));
        }
        return rows;
    }

    /// <summary>What was done to the open note's audio, as its status line says it; null while it is not measured.</summary>
    string? ProcessingLine(string name) => analyzedNote == name && analysis is { } a
        ? DoneLine(audioEdit?.Declicked == true, audioEdit?.Denoised == true, IsNormalized(audioEdit, a), audioEdit?.Trimmed == true) : null;

    string? HistoryLine(string? audio) => audio != null && ReadAudioEdit(audio) is { } e ? DoneLine(e.Declicked, e.Denoised, e.Normalized, e.Trimmed) : null;

    static string? DoneLine(bool declicked, bool denoised, bool normalized, bool trimmed)
    {
        var done = new[] { declicked ? "Declicked" : null, denoised ? "Denoised" : null, normalized ? "Normalized" : null, trimmed ? "Trimmed" : null }.OfType<string>().Select(k => Strings.Get(k));
        var line = string.Join("  ·  ", done);
        return line.Length > 0 ? line : null;
    }

    void UpdateAudioLength(string name)
    {
        var parts = NoteNaming.Parts(name);
        var meta = new List<string>();
        if (parts is { } p) { meta.Add(p.Date); meta.Add($"{p.Time[..2]}:{p.Time[2..]}"); }
        total = TimeSpan.Zero;
        try
        {
            total = platform.AudioPlayer.Duration(AudioPath(name));
            var drawn = NoteRows.Durations.TryGetValue(name, out var known) && known == total;
            NoteRows.Durations[name] = total;
            if (!drawn) RefreshRows();   // its entry shows the length too
            meta.Add(AudioTime.Format(total));
        }
        catch { /* duration is optional */ }
        UpdateSeekUi();
        view.MetaText = string.Join("  ·  ", meta);
    }

    bool askingToLeave;
    bool shownOrphan;   // the open note is a transcript without a recording

    /// <summary>Another note was chosen in the list (or none): shows it, after asking about edits of the one before that were not saved.</summary>
    public void SelectionChanged()
    {
        if (refreshingDots) return;
        ShowSelection();
        ShowDraft();
    }

    void ShowSelection()
    {
        var name = Selected;
        // The same note again (the list was rebuilt, or it was renamed) keeps what is typed in its boxes.
        var keepEdits = name != null && name == shownNote && EditsPending;
        if (!keepEdits && EditsPending)
        {
            // Another note with edits that were not saved: stay on this one and ask. The question comes after this
            // click is over; a window opened inside it leaves the list selecting whatever the mouse moves over.
            refreshingDots = true;
            try { view.SelectedNote = shownNote; }
            finally { refreshingDots = false; }
            if (askingToLeave) return;
            askingToLeave = true;
            ui.Post(async () =>
            {
                bool leave;
                try { leave = await LeaveEditsAsync(); }
                finally { askingToLeave = false; }
                if (leave && (name == null || listed?.Contains(name) == true)) view.SelectedNote = name;
            });
            return;
        }
        if (name != null && IsVisible && unread.MarkRead(name)) { RefreshDots(); SyncReadSoon(); }   // opening a note clears its dot, here and on the other devices
        StopPlayback();   // position and length belong to the selected note
        var orphan = shownOrphan = name != null && !HasAudio(name);   // transcript without a recording: read-only, can only be deleted
        view.CanPlay = view.CanSkip = name != null && !orphan;
        view.CanRetranscribe = name != null;   // for transcript-only notes: title from the text
        CanDelete = view.CanInfo = name != null;
        view.TranscriptReadOnly = false;
        view.TitleReadOnly = false;
        view.NoteOpen = name != null;
        titleNote = name;
        if (name == null) { view.TitleText = view.MetaText = ""; SetTranscript(null, ""); unreadableNote = null; total = TimeSpan.Zero; LoadPeaks(null); UpdateSeekUi(); return; }
        if (!keepEdits)
        {
            var text = ReadTranscript(name);
            SetTranscript(name, text ?? "");
            unreadableNote = text == null ? name : null;
            // A transcript that cannot be read right now stays closed for typing: an edit would replace the text that is in the file.
            if (text == null) { view.TranscriptReadOnly = true; SetStatus(Strings.Get("TranscriptReadFailed")); }

            // "2026-12-03 0505 (2) - Title": show the title, then date · time · duration · normalized.
            view.TitleText = TitleFor(name);
            UpdateSaveButtons();
        }
        total = TimeSpan.Zero;
        if (orphan) { LoadPeaks(null); UpdateSeekUi(); view.MetaText = Strings.Get("TranscriptOnly"); return; }
        UpdateAudioLength(name);
        LoadPeaks(name);
        RenderAudioActions();
    }

    // ---- Renaming: the title above the transcript is a text box. Enter or leaving it renames the note, Esc cancels. ----

    /// <summary>What the title box shows for a note: its title, or the whole name when it has no date part (see NoteFiles.RenameTarget).</summary>
    static string TitleFor(string name) => NoteNaming.IsAlreadyNamed(name) ? NoteNaming.TitleOf(name) : name;

    /// <summary>Esc in the title: back to the name the note has.</summary>
    public void ResetTitle() { if (titleNote != null) view.TitleText = TitleFor(titleNote); UpdateSaveButtons(); }

    /// <summary>Leaving the title box saves nothing. Only an emptied title gets its text back.</summary>
    public void TitleLostFocus() { if (titleNote != null && view.TitleText.Trim().Length == 0) view.TitleText = TitleFor(titleNote); }

    bool renaming;

    /// <summary>Renames the open note to what the title box says.</summary>
    public async Task CommitRenameAsync()
    {
        var old = titleNote;
        if (old == null || renaming || view.TitleReadOnly) return;
        var input = view.TitleText.Trim();
        if (input.Length == 0 || input == TitleFor(old)) { view.TitleText = TitleFor(old); UpdateSaveButtons(); return; }   // nothing changed, or emptied: keep the name
        renaming = true;   // the list refresh below moves the focus; that must not commit a second time
        var name = old;
        try
        {
            var target = NoteFiles.RenameTarget(folder, old, input);
            if (target != old)
            {
                StopPlayback(); ReleaseAudioProbes();
                if (!NoteFiles.Rename(folder, old, target)) await view.AskAsync(Strings.Get("NameExists"));
                else
                {
                    name = target;
                    if (shownNote == old) shownNote = name;   // an edited transcript stays in its box and is saved under the new name
                    if (titleNote == old) titleNote = name;
                    stars.Move(old, name);
                    if (editedNotes.Remove(old)) editedNotes.Add(name);   // keep asking before Re-transcribe replaces hand edits
                    unread.Rename(old, name);
                    if (NoteRows.Durations.TryRemove(old, out var length)) NoteRows.Durations[name] = length;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Renaming failed for " + old, ex);
            await view.AskAsync(ex.Message);
        }
        finally { renaming = false; }
        if (titleNote == old || titleNote == name) { view.TitleText = TitleFor(name); UpdateSaveButtons(); }   // before the list is rebuilt: the title is not an open edit any more
        var wasSelected = Selected == old;
        RefreshList();
        if (wasSelected) view.SelectedNote = name;   // otherwise the user already went on to another note
        if (titleNote == old || titleNote == name) { view.TitleText = TitleFor(name); UpdateSaveButtons(); }
        _ = SyncNowAsync();
    }

    /// <summary>Whether the open note can be deleted right now: not while it is being re-transcribed or replaced.</summary>
    bool canDelete;
    bool CanDelete { set { canDelete = value; view.CanDelete = value; } }

    /// <summary>The bin above the note: deletes the open note.</summary>
    public Task DeleteSelectedAsync() => Selected is { } name ? DeleteAsync(name) : Task.CompletedTask;

    /// <summary>The bin of a list entry: deletes that note, which need not be the open one.</summary>
    public Task DeleteRowAsync(string name) => name == Selected && !canDelete ? Task.CompletedTask : DeleteAsync(name);

    /// <summary>Deletes a note after the usual question. The name is kept: the list can be refreshed while the question is open.</summary>
    async Task DeleteAsync(string name)
    {
        try
        {
            if (stars.IsStarred(name)) { await view.AskAsync(Strings.Get("StarredDelete")); return; }
        }
        catch (Exception ex)
        {
            Log.Error("Reading the stars failed", ex);
            await view.AskAsync(ex.Message);
            return;
        }
        if (name == shownNote && !await LeaveEditsAsync()) return;   // only the open note has edits to lose
        if (settings.ConfirmDelete)
        {
            var (yes, dontAskAgain) = await view.ConfirmAsync(Strings.Get("Delete"), Strings.Get("DeleteConfirm", name), Strings.Get("DeleteYes"), Strings.Get("Cancel"));
            if (!yes) return;
            if (dontAskAgain)   // only a confirmed delete is remembered; "Cancel" never turns deleting into a no-op
            {
                settings.ConfirmDelete = false;
                try { SaveSettings(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
            }
        }
        StopPlayback(); ReleaseAudioProbes();   // deleting ends playback, of any note
        DeleteWithUndo(name);
    }
}
