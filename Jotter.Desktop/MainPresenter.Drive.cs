using Jotter.Core;

namespace Jotter.Desktop;

// Google Drive: the sync at the start and end of a run, after every change made by hand, and every 2 minutes.
public sealed partial class MainPresenter
{
    /// <summary>
    /// The new recordings that the run starting now will transcribe and name: the sync at its start leaves them here, so that they
    /// go to Drive once, finished, with the closing sync (which then always comes), not first as recorded and then again.
    /// Null when nothing may wait: with audio edits and no backup of the originals, the upload as recorded is what keeps the original.
    /// </summary>
    Func<string, bool>? HoldForRun() { runSaw = null; return HoldUnfinished(arrivedOnly: false); }

    /// <summary>
    /// For the closing sync of a run that went through: the new recordings that came into the folder while it worked (one saved
    /// here, for example). They wait for the next run instead of going up as recorded, and a phone that syncs meanwhile does not
    /// transcribe them a second time. Only when that next run is sure to come (see <see cref="StartNextRun"/>); what this run
    /// has seen never waits again, whatever became of it, so nothing can stay behind.
    /// </summary>
    Func<string, bool>? HoldArrived() =>
        runSaw == null || autoPaused || modelLoadBlocked || !(ProcessingActive || CloudInTray) || quitting || Ending ? null : HoldUnfinished(arrivedOnly: true);

    HashSet<string>? runSaw;   // the recordings in the folder when the run in progress looked at it; null when its syncs hold nothing
    bool heldForNext;          // the closing sync of the last run left recordings for the next one, which has to come
    bool runWanted;            // a recording was saved here during a run: the next one starts right after it

    /// <summary>A recording that a run still has to transcribe and name, told by its file name.</summary>
    static bool IsUnfinished(string name) => NoteFiles.IsAudio(name) && !NoteNaming.IsAlreadyNamed(Path.GetFileNameWithoutExtension(name));

    Func<string, bool>? HoldUnfinished(bool arrivedOnly)
    {
        if (!settings.Drive.Usable || !AudioFolder.IsUsable(folder)) return null;
        if (EditsAudio && OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, folder) == null) return null;
        try
        {
            var files = NoteProcessor.ListFiles(folder);
            var fresh = NoteProcessor.FindNew(files)
                .Where(f => !noSpeech.Contains(f) && !failedFiles.Contains(f) && !cancelledFiles.Contains(f)).ToList();
            // In the tray only what the online service takes gets its transcript now: the others go up as they are.
            if (!ProcessingActive) fresh.RemoveAll(f => !GoesOnlineInTray(f));
            // What "Delete old recordings" takes next is not processed: it goes up as it is, and the clean-up after this sync takes it.
            if (GoesAsOld() is { } old && fresh.RemoveAll(f => old(f)) > 0) oldDue = true;
            var here = files.Where(NoteFiles.IsAudio).Select(f => Path.GetFileName(f)).ToHashSet(FileNames.Comparer);
            if (arrivedOnly) fresh.RemoveAll(f => runSaw!.Contains(Path.GetFileName(f)));
            else runSaw = new HashSet<string>(here, FileNames.Comparer);
            // Everything else that is here now goes up. Asked by name, on the thread of the sync: a recording that comes in
            // while the sync is on its way waits like the ones found here.
            here.ExceptWith(fresh.Select(f => Path.GetFileName(f)));
            return name => IsUnfinished(name) && !here.Contains(name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }   // the sync says what is wrong with the folder
    }

    /// <summary>
    /// After every run: starts the one that takes up what was left for it. A recording saved here meanwhile is complete, so its
    /// run starts at once. Other recordings that the closing sync held wait for the quiet period like everything that comes into
    /// the folder (they may still be being written); <see cref="FolderQuiet"/> then starts the run, or brings them to Drive as
    /// they are when nothing transcribes them any more.
    /// </summary>
    void StartNextRun()
    {
        if (scanning || quitting || Ending) return;   // a run on the way ends with this as well
        if (runWanted || (heldForNext && quietTimer == null))
        {
            runWanted = false;
            if (ProcessingActive || CloudInTray) _ = ScanAndProcessAsync();
            else _ = SyncDriveOnlyAsync();
        }
        else if (trayRun && ProcessingActive) _ = ScanAndProcessAsync();   // opened while only the online service worked: now the rest
        else if (heldForNext && quietTimer is { IsEnabled: false }) quietTimer.Start();
        else if (strongerGoesOn && !actionWaiting && !refreshWaiting && ProcessingActive)
        {
            strongerGoesOn = false;   // the run may do something else (Auto-transcribe was switched off): it must not start the next one then
            _ = ScanAndProcessAsync();
        }
    }

    /// <summary>Syncs the local working copy with the Drive folder. Returns a warning text when it failed (local work is never blocked by it), else null. Call only while holding <see cref="scanning"/>.</summary>
    async Task<string?> SyncDriveAsync(Func<string, bool>? holdNew = null)
    {
        var d = settings.Drive;
        if (!d.Usable || !AudioFolder.IsUsable(folder)) return null;
        // This sync is also the look at Drive: the next one by the clock is due 2 minutes from now, not a moment after a sync
        // that a change made by hand or a run has just done.
        if (drivePoll is { IsEnabled: true }) { drivePoll.Stop(); drivePoll.Start(); }
        var token = runCts?.Token ?? CancellationToken.None;
        var statusBefore = StatusKey;
        try
        {
            driveSyncing = true;
            view.ShowDriveSyncing(true, false);
            StatusKey = "SyncingDrive"; SetStatus("");
            var api = driveClient(d, lab.History);
            var sync = new DriveSync(api, d.FolderId, folder, audioHistory: lab.History, stars: stars,
                backup: settings.OriginalsInDrive ? OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, folder) : null)   // without it, originals stay on this PC only
                { HoldNew = holdNew, FolderChanged = d.IsOtherFolder(folder), Unedited = EditsAudio ? NoteUnedited : null };
            var synced = d.SyncKey(folder);
            // Nothing new on Drive since the last sync: that sync's listing is still right, and Drive is not asked for it again.
            var look = await driveSeen.LookAsync(api, d.FolderId, token);
            var (report, listing) = await Task.Run(() => sync.SyncWithListingAsync(token, look.Known));
            uploadsHeld = report.Held > 0;
            if (settings.Drive.LastSynced != synced)
            {
                settings.Drive.LastSynced = synced;
                try { SaveSettings(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
            }
            // Another device recorded a new edit status for the open recording (same audio), or its original arrived: show it.
            if (report.Marked + report.Originals > 0 && analyzedNote is { } marked && marked == Selected && NoteFiles.FindAudio(folder, marked) is { } markedPath)
            {
                var edit = await Task.Run(() => ReadAudioEdit(markedPath));
                if (analyzedNote == marked && Selected == marked) { audioEdit = edit; RenderAudioActions(); }
            }
            if (report.Downloaded > 0 && Selected is { } open && HasAudio(open))
            {
                view.WavePeaks = null;
                UpdateAudioLength(open);
            }
            listing ??= await api.ListAsync(d.FolderId, token);   // the sync changed files on Drive: ask once for both steps below
            // Opened-here notes are marked on Drive; notes opened on another device lose their dot here.
            var readElsewhere = await ReadMarks.SyncAsync(api, d.FolderId, unread.Opened, token, listing);
            if (unread.ApplyRead(readElsewhere)) { RefreshDots(); UpdateBadge(); }
            // Off the UI thread: both write their file here for every note they take over (many on the first sync of a full folder).
            await Task.Run(() => sources.SyncAsync(api, listing, token));
            await Task.Run(() => titleSources.SyncAsync(api, listing, token));
            if (await Task.Run(() => stars.SyncAsync(api, listing, token))) RefreshRows();
            // "Delete old recordings": only now, with the stars and the shared setting as current as they can be. What went
            // here goes to the Drive trash with one more sync right after this one.
            if (await SyncOldRuleAsync(api, d.FolderId, look.Known == null, token) && await RemoveOldAsync(d.FolderId) > 0) syncWanted = true;
            await SyncDocsAsync(api, d.FolderId, listing, token);
            if (api.Writes == 0) driveSeen.Keep(d.FolderId, look, listing);   // what this sync changed on Drive is not in its listing
            driveError = null;
            RefreshList();
            return null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }   // Stop pressed; an HTTP timeout is also an OperationCanceledException and is a real failure
        catch (Exception ex)
        {
            Log.Error("Google Drive sync failed", ex);
            driveError = ex.Message;   // the warning strip only appears after a manual sync
            if (ex is DriveAuthException { SignInExpired: true } || ex.InnerException is DriveAuthException { SignInExpired: true })
            {
                // Google rejected the stored sign-in: do not keep showing "signed in"; the cloud turns red until the user signs in again.
                settings.Drive.MarkExpired(); driveError = null;
                try { SaveSettings(); } catch (Exception se) { Log.Error("Saving the settings failed", se); }
                UpdateHeader();
            }
            return Strings.Get("DriveSyncFailed", ex.Message);
        }
        finally
        {
            driveSyncing = false;
            view.ShowDriveSyncing(false, driveError != null);
            // Back to what the line said before: the sync at the end of a run used to leave "working" behind for good.
            StatusKey = statusBefore == "SyncingDrive" ? "Ready" : statusBefore; SetStatus("");
        }
    }

    /// <summary>One of the audio edits for new recordings is switched on.</summary>
    bool EditsAudio => settings.NormalizeAudio || settings.TrimSilence || settings.DeclickAudio || settings.DenoiseAudio;

    /// <summary>
    /// A recording came from Drive as it was recorded. Without a transcript it is a new one for the next run. With one (made by the
    /// phone, whose own audio processing is off) no run would touch it: its audio edits are made up for, the transcript stays.
    /// </summary>
    void NoteUnedited(string path)
    {
        try { if (Loudness.CanNormalize(path) && lab.History.Read(path) == null) later.Add(path, edits: true, simpleTitle: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("The audio edits are not made up for: " + path, ex); }
    }

    readonly TranscriptDocs transcriptDocs = new();

    /// <summary>"Save transcripts as Google Docs": the docs follow the transcripts this sync found on Drive; the option itself is shared with the other devices.</summary>
    async Task SyncDocsAsync(IDriveDocs api, string folderId, List<DriveFile> listing, CancellationToken ct)
    {
        var local = new DocsRule(settings.Drive.Docs, settings.Drive.DocsAt, settings.Drive.DocsTrash);
        var rule = await Task.Run(() => transcriptDocs.SyncAsync(api, folderId, listing, local, ct));
        if (rule.At <= settings.Drive.DocsAt) return;   // also when the user changed it here meanwhile
        (settings.Drive.Docs, settings.Drive.DocsAt, settings.Drive.DocsTrash) = (rule.On, rule.At, false);
        try { SaveSettings(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
        Log.Info($"\"Save transcripts as Google Docs\" taken over from another device: {(rule.On ? "on" : "off")}");
    }

    /// <summary>Syncs right after a manual change (rename, delete, re-transcribe) so that Drive follows; during a run, that run is told to sync at its end.</summary>
    async Task SyncNowAsync()
    {
        if (!settings.Drive.Usable) return;
        syncSoon?.Stop();   // what still waited to go up goes with this sync
        if (scanning) { syncWanted = true; return; }
        string? warning;
        try { warning = await SyncRunAsync(); }
        finally { SetReady(); }
        if (warning != null) ShowDriveWarning(warning);
    }

    /// <summary>After work without a closing sync of its own (the benchmark, a model update): brings what was changed by hand meanwhile to Drive.</summary>
    Task SyncWantedAsync() => syncWanted && !scanning && !quitting && !Ending ? SyncNowAsync() : Task.CompletedTask;

    /// <summary>How long a sync waits for the next star, and for the next note that is opened for the first time (looking through new notes takes longer).</summary>
    static readonly TimeSpan StarWait = TimeSpan.FromSeconds(2), ReadWait = TimeSpan.FromSeconds(5);

    IUiTimer? syncSoon;   // starSoon or readSoon, whichever was started last
    IUiTimer? starSoon, readSoon;

    /// <summary>
    /// Like <see cref="SyncNowAsync"/>, for a change that often comes several times in a row (stars, notes that were read): the
    /// sync waits a moment for the next one, so that they go up together instead of with one sync each.
    /// </summary>
    void SyncSoon(ref IUiTimer? timer, TimeSpan wait)
    {
        if (!settings.Drive.Usable) return;
        if (timer == null)
        {
            timer = ui.CreateTimer(wait);
            timer.Tick += (_, _) => _ = SyncNowAsync();   // stops the timer
        }
        syncSoon?.Stop();   // every further change starts the wait again
        syncSoon = timer;
        syncSoon.Start();
    }

    void SyncStarSoon() => SyncSoon(ref starSoon, StarWait);

    /// <summary>A note was opened for the first time: its dot goes out on the other devices too.</summary>
    void SyncReadSoon() => SyncSoon(ref readSoon, ReadWait);

    /// <summary>
    /// A run that only syncs with Drive. Changes made by hand while it is on the way (<see cref="syncWanted"/>) get one sync together
    /// right after it: they used to wait for the next look at Drive (up to 2 minutes) and stayed behind when the app was closed before.
    /// Call only when no run is active.
    /// </summary>
    async Task<string?> SyncRunAsync()
    {
        runCts = new CancellationTokenSource(); scanning = true; syncOnly = true;
        heldForNext = false;   // this sync holds nothing back
        try
        {
            string? warning;
            do { syncWanted = false; warning = await SyncDriveAsync(); }
            while (syncWanted && warning == null && !quitting && !runCts.IsCancellationRequested);
            return warning;
        }
        finally { scanning = false; runCts.Dispose(); runCts = null; }
    }

    readonly DriveListingCache driveSeen = new();   // the Drive folder as the last sync saw it
    bool driveSyncing;
    string? driveError;        // the last Drive sync failed (offline, signed out, ...): the cloud icon shows it
    bool driveManualSync;      // the user pressed the sync button: a failure is also shown in the strip once

    bool refreshWaiting;   // the refresh button was clicked during a sync: its run follows that one

    /// <summary>
    /// The refresh button, to be followed by <see cref="RefreshNowAsync"/>. False while a run works on recordings: it syncs at its
    /// start and end. With Auto-transcribe on, the click also takes up what no run starts by itself: recordings that waited when the
    /// user cancelled, and everything after a model that could not be loaded. Recordings known to hold no speech stay left out.
    /// </summary>
    public bool BeginManualRefresh()
    {
        if (scanning && (autoPaused || (!syncOnly && strongerCts == null) || actionWaiting || refreshWaiting)) return false;
        driveManualSync = settings.Drive.Usable;
        if (!autoPaused) { cancelledFiles = new(); modelLoadBlocked = strongerOff = false; }
        return true;
    }

    /// <summary>The run the refresh button asked for. A sync on the way is waited for; when that turns into a run over the recordings, it does the work.</summary>
    public async Task RefreshNowAsync()
    {
        refreshWaiting = true;
        try
        {
            while (scanning)
            {
                if (!syncOnly && !StopStronger()) return;
                idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await idle.Task;
            }
        }
        finally { refreshWaiting = false; }
        await ScanAndProcessAsync();
    }

    void ShowDriveWarning(string text)
    {
        var manual = driveManualSync; driveManualSync = false;
        if (!manual) return;   // background polls every 2 minutes: the icon shows it, no repeated warning
        if (stripOpen) return;   // an error of the processing run is shown there already; this one is in the log
        ShowStrip(false);
        FinishStrip(0, "", [text]);
    }

    IUiTimer? drivePoll;
    int drivePollMinutes;

    /// <summary>
    /// With Drive on, looks at the Drive folder by the clock: as often as the Drive settings say for the open window and for
    /// the tray (2 minutes each unless changed; 0 = not by the clock). Called whenever the settings or the window's place change.
    /// A timer that already runs with the right time is left alone.
    /// </summary>
    void UpdateDrivePoll()
    {
        var minutes = settings.Drive.PollMinutesFor(IsVisible);
        if (drivePoll != null && minutes == drivePollMinutes) { drivePoll.Start(); return; }
        if (drivePoll != null) { drivePoll.Stop(); drivePoll.Tick -= DrivePoll_Tick; drivePoll = null; }
        drivePollMinutes = minutes;
        if (minutes <= 0) return;
        drivePoll = ui.CreateTimer(TimeSpan.FromMinutes(minutes));
        drivePoll.Tick += DrivePoll_Tick;
        drivePoll.Start();
    }

    /// <summary>False while the window is hidden in the tray as "inactive": new recordings are only detected then, not processed.</summary>
    bool ProcessingActive => IsVisible || settings.CloseAction == "background";

    /// <summary>
    /// Hidden as "inactive" nothing uses the processor or the graphics card of this PC, but the online service still transcribes:
    /// all recordings, or the long ones. Their audio edits and AI titles follow when the window is open (<see cref="LaterWork"/>).
    /// </summary>
    bool CloudInTray => !ProcessingActive && !autoPaused && settings.Api.TranscribeEnabled;

    void DrivePoll_Tick(object? sender, EventArgs e)
    {
        if (!ProcessingActive && !CloudInTray) { _ = SyncDriveOnlyAsync(); return; }   // hidden as "inactive": fetch new recordings, no processing
        _ = ScanAndProcessAsync();
    }

    /// <summary>
    /// Only the Drive sync, without transcribing or editing audio (hidden in the tray as "inactive", or "Auto-transcribe" off).
    /// Does nothing during a run.
    /// </summary>
    async Task SyncDriveOnlyAsync()
    {
        if (scanning || quitting || !settings.Drive.Usable) return;
        var warning = await SyncRunAsync();   // a failure is logged there
        if (warning != null) ShowDriveWarning(warning);   // the strip only shows after a manual sync (the refresh button)
    }
}
