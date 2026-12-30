using Jotter.Core;
using Jotter.Local;

namespace Jotter.Desktop;

// The runs: what transcribes and names recordings, by itself or on a click, and the strip that shows their progress.
public sealed partial class MainPresenter
{
    /// <summary>Token of the run in progress (scan or manual re-transcribe); switching Auto-transcribe off or "Cancel" cancels it.</summary>
    CancellationTokenSource? runCts;

    // ---- "Cancel" in the progress strip ----
    CancellationTokenSource? updateCts;   // the download of a model update, which is no processing run
    bool cancelRequested;   // "Cancel" was clicked; stays set until the strip is used again
    /// <summary>
    /// Recordings that were waiting when the user cancelled: they do not start again by themselves. "Re-transcribe", the
    /// refresh button, the Auto-transcribe switch or the next start take them up again; recordings that arrive later are processed as usual.
    /// </summary>
    NoSpeechMemory cancelledFiles = new();
    bool manualRun;         // the run in progress was started by "Re-transcribe"
    ProgressKind stripPhase;
    string phaseText = "";   // what the strip says
    bool stripOpen;

    /// <summary>"Cancel" in the progress strip.</summary>
    public void Cancel()
    {
        if ((updateCts ?? runCts) is not { } cts || cancelRequested) return;
        cancelRequested = true;
        // A cancelled download must not start again for the recordings that wait for that model. (A cancelled run over the
        // folder notes its own recordings.)
        if (manualRun && stripPhase is ProgressKind.DownloadingWhisper or ProgressKind.DownloadingLlm) SkipWaiting();
        Log.Info("Cancelled by the user: " + phaseText);
        phaseText = Strings.Get("Cancelling");
        view.StripCancelling(phaseText);   // the model helper can take a few seconds to stop
        cts.Cancel();
    }

    void SkipWaiting()
    {
        try { foreach (var f in ScanPlan.Build(NoteProcessor.ListFiles(folder), noSpeech).Todo) cancelledFiles.Add(f); }
        catch (Exception ex) { Log.Error("Looking for waiting recordings failed", ex); }
    }

    void CloseStrip() { stripOpen = false; view.StripClose(); }

    /// <summary>Once a day: asks the server (HEAD only) whether the chosen models changed and asks before downloading anything.</summary>
    async Task CheckModelUpdatesAsync()
    {
        var want = ModelUpdates.Wanted(settings.CheckModelUpdates, settings.Api.TranscribesAll, settings.UseLlm);
        if ((!want.Whisper && !want.Llm) || scanning || DateTime.Now - settings.LastModelCheck < TimeSpan.FromHours(24)) return;
        settings.LastModelCheck = DateTime.Now;
        try { SaveSettings(); } catch { }
        var modelId = PlannedWhisper().Model;
        var type = WhisperModels.Get(modelId).Type;
        var candidates = new List<(string Name, string Url, string Path, ProgressKind Kind)>();
        if (want.Whisper) candidates.Add((WhisperTranscriber.IsParakeet(type) ? modelId : $"Whisper {modelId}", WhisperTranscriber.UrlOf(type), Path.Combine(ModelsDir, WhisperTranscriber.FileName(type)), ProgressKind.DownloadingWhisper));
        if (want.Llm) candidates.Add(("Qwen2.5 3B", LocalLlm.ModelUrl, Path.Combine(ModelsDir, LocalLlm.ModelFile), ProgressKind.DownloadingLlm));
        foreach (var c in candidates)
        {
            var u = await Task.Run(() => ModelUpdates.CheckAsync(c.Name, c.Url, c.Path, CancellationToken.None));
            if (Ending) return;
            if (u == null) continue;
            var key = Path.GetFileName(c.Path) + "|" + (u.RemoteTag != "" ? u.RemoteTag : u.RemoteBytes.ToString());
            if (settings.IgnoredModelUpdates.Contains(key)) continue;
            Log.Info($"Model update available: {c.Name} ({u.RemoteBytes} bytes)");
            var answer = await view.AskAsync(Strings.Get("ModelUpdateQuestion", c.Name, (u.RemoteBytes / 1_000_000).ToString()), Ask.YesNoCancel);
            if (Ending) return;
            if (answer == Answer.No) { settings.IgnoredModelUpdates.Add(key); try { SaveSettings(); } catch { } continue; }
            if (answer != Answer.Yes) continue;
            if (scanning) return;
            scanning = true; var errors = 0; var last = "";
            try
            {
                curIndex = 1; curTotal = 1; curFile = c.Name; ShowStrip(true); StatusKey = "Working"; SetStatus("");
                DisposeModels();   // a loaded model keeps its file open, and the new one could not take its place
                var cancel = (updateCts = new CancellationTokenSource()).Token;
                await Task.Run(() => ModelUpdates.ApplyAsync(u, c.Kind, Report, cancel));
                Log.Info($"Model updated: {c.Name}");
            }
            catch (OperationCanceledException) when (updateCts?.IsCancellationRequested == true) { Log.Info("Model update cancelled: " + c.Name); }
            catch (Exception ex) { errors = 1; last = ex.Message; Log.Error("Model update failed for " + c.Name, ex); }
            finally { scanning = false; updateCts?.Dispose(); updateCts = null; }
            FinishStrip(errors, last, new List<string>());
            await SyncWantedAsync();
        }
    }

    /// <summary>Processes all recordings that are not named yet (runs when the app opens or the folder changes).</summary>
    bool scanningFlag;
    /// <summary>True while a run is in progress. Changing it refreshes the status lights (they show activity only).</summary>
    bool scanning
    {
        get => scanningFlag;
        set
        {
            if (value && !scanningFlag) { lights.ResetFailures(); curIndex = curTotal = 0; trayWork = null; }   // a new run: forget the failures and the counts of the last one
            bool started = value && !scanningFlag, ended = scanningFlag && !value;
            if (value != scanningFlag) syncOnly = false;   // whoever starts a run says so if it only syncs
            scanningFlag = value;
            // A run renames and rewrites recordings: nothing of ours may hold them open. Only now that the run counts as started:
            // while this waits, Windows still delivers some messages (a click on the tray icon), and that would start a second run.
            if (value) ReleaseAudioProbes();
            if (!value) lights.Activity = null;
            // The end of a run also changes the status text: "off" instead of "idle" when Auto-transcribe was switched off meanwhile.
            if (ended) UpdateHeader(); else UpdateLights();
            // The start of a run stopped a waveform that was still being read: read it again, now from a copy (see LoadPeaks).
            if (ended || started) ui.Post(() => { if (ended) StartDurationScan(); if (Selected is { } open && view.WavePeaks == null && HasAudio(open)) LoadPeaks(open); });
            if (ended) WakeWaitingAction();
            if (ended) ui.Post(StartNextRun);
            if (ended) ScheduleModelRelease();
            QueueTrayState();
        }
    }

    /// <summary>True while the run only syncs with Drive (after every edit, every 2 minutes, at the start and end of a scan).</summary>
    bool syncOnly
    {
        get => syncOnlyFlag;
        set { syncOnlyFlag = value; if (!value) { runWorked = true; WakeWaitingAction(); } QueueTrayState(); }   // real work starts: a waiting action is refused
    }
    bool syncOnlyFlag;
    bool runWorked;    // the run did more than sync (transcribed, renamed, edited): its results go to Drive at its end
    bool syncWanted;   // a change made by hand during a run asked for a sync: the run's closing sync does it
    bool uploadsHeld;  // the last sync left new recordings here: at the start of a run for its closing sync, which has to come then
    TaskCompletionSource? idle;
    void WakeWaitingAction() { if (idle is { } done) { idle = null; done.TrySetResult(); } }
    bool actionWaiting;

    /// <summary>
    /// For an action the user clicked (trim, normalize, restore, re-transcribe). A Drive sync takes a few
    /// seconds and starts after every edit, so a click in that time used to be dropped with "busy" and
    /// needed a second one. Now the action waits for the sync and then runs. Real work (transcribing,
    /// another edit) still refuses it. False when it must not run; a second click while one waits is ignored.
    /// </summary>
    async Task<bool> ReadyForActionAsync()
    {
        if (actionWaiting) return false;
        while (scanning)
        {
            if (!syncOnly && !StopStronger()) { SetStatus(Strings.Get("Busy")); return false; }
            actionWaiting = true;
            view.AudioActionsEnabled = view.CanRetranscribe = false;   // shows that the click was taken
            try
            {
                idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await idle.Task;
            }
            finally
            {
                actionWaiting = false;
                view.AudioActionsEnabled = true;
                view.CanRetranscribe = Selected != null;
            }
        }
        return !quitting;
    }

    /// <summary>One run: sync with Google Drive, process what waits (unless Auto-transcribe is off), sync the results. Does nothing while a run is on the way.</summary>
    public async Task ScanAndProcessAsync()
    {
        if (scanning || quitting) return; // a run is already in progress
        if (autoPaused)
        {
            // Nothing is processed, but Google Drive still syncs: new recordings show up, renames and deletions go up. This used
            // to skip the sync as well, so with "Auto-transcribe" off (the default) Drive was only synced after a manual change.
            await SyncDriveOnlyAsync();
            RefreshList(); UpdateHeader();
            return;
        }
        if (modelLoadBlocked) return;   // the model could not be loaded: no new attempt for every folder change, only after Retry, the refresh button or a settings change
        runCts = new CancellationTokenSource();   // first: Exit in the tray menu can come in while the next line waits
        scanning = true;
        trayRun = !ProcessingActive; openedMeanwhile = false;
        syncOnly = true;   // until ScanCoreAsync finds recordings to process
        runWorked = syncWanted = uploadsHeld = heldForNext = false;   // what was left for a run is taken up by this one
        string? driveWarning = null;
        try
        {
            var wentThrough = false;
            driveWarning = await SyncDriveAsync(HoldForRun());   // new recordings from Drive first
            try { await RedoOnlineAsync(); if (!runCts.IsCancellationRequested) { await FinishLaterAsync(); if (!runCts.IsCancellationRequested) await ScanCoreAsync(); if (!runCts.IsCancellationRequested) await RedoStrongerAsync(); wentThrough = !runCts.IsCancellationRequested; } syncOnly = true; }   // errors of the scan stay visible: nothing is transcribed again then
            catch (Exception ex)
            {
                // E.g. the folder vanished during the run: show it like any other failed run instead of crashing or staying on "working".
                Log.Error("Scan failed", ex);
                ShowStrip(false);
                retryAction = () => _ = ScanAndProcessAsync();
                FinishStrip(1, Said(ex), Array.Empty<string>());
            }
            // Then the results (renamed audio, transcripts, removals) back. Most runs find nothing to do (this also runs every
            // 2 minutes for Drive): a second sync right after the first would only ask Drive for the same list again.
            // After "Cancel" (not after switching Auto-transcribe off or closing), what was finished still goes to Drive.
            if (runCts.IsCancellationRequested && !autoPaused && !quitting && !closed) { runCts.Dispose(); runCts = new CancellationTokenSource(); }
            // A change made by hand during that closing sync gets one more right after it, like in a run that only syncs.
            if (runWorked || syncWanted || uploadsHeld)
            {
                // What came in while the run worked waits for the next run. After "Cancel" or an error everything goes up as it is.
                var arrived = wentThrough ? HoldArrived() : null;
                uploadsHeld = false;
                do { syncWanted = false; driveWarning ??= await SyncDriveAsync(arrived); }
                while (syncWanted && driveWarning == null && !quitting && !runCts.IsCancellationRequested);
                heldForNext = arrived != null && uploadsHeld;
                if (heldForNext) Log.Info("Recordings came in during the run: they go to Drive when the next run has finished them");
            }
        }
        finally { scanning = false; runCts.Dispose(); runCts = null; }
        if (oldDue && !settings.Drive.Usable) _ = RemoveOldAsync();   // what the run left for "Delete old recordings"
        if (driveWarning != null) ShowDriveWarning(driveWarning);
    }

    int curIndex, curTotal;
    string curFile = "";

    /// <summary>Shows the current phase (and percent) in the progress strip. Safe to call from any thread.</summary>
    readonly PhaseLogFilter phaseLog = new();

    void Report(ProgressInfo p) => ui.Post(() =>
    {
        if (scanning) { lights.Activity = p.Kind; }
        ShowTrayState();   // "recording 2 of 5" in the tooltip
        if (cancelRequested) { UpdateLights(); return; }   // the strip says "Cancelling"
        stripPhase = p.Kind;
        var pct = p.Percent >= 0 ? $"{p.Percent}%" : "…";
        phaseText = p.Kind switch
        {
            ProgressKind.DownloadingWhisper => Strings.Get("PhaseDownloadWhisper", pct),
            ProgressKind.DownloadingLlm => Strings.Get("PhaseDownloadLlm", pct),
            ProgressKind.LoadingModel or ProgressKind.LoadingLlm => Strings.Get("PhaseLoading"),
            ProgressKind.Transcribing => Strings.Get("PhaseTranscribing", curIndex, curTotal, curFile),
            ProgressKind.Normalizing => Strings.Get("PhaseNormalizing", curIndex, curTotal),
            ProgressKind.Correcting => Strings.Get("PhaseCorrecting", curIndex, curTotal),
            _ => Strings.Get("PhaseTitling", curIndex, curTotal),
        };
        UpdateLights();
        // Cancel is offered for downloads and for work of the local models, not while the online service transcribes.
        var cancellable = scanning && (updateCts ?? runCts) != null
            && (p.Kind is ProgressKind.DownloadingWhisper or ProgressKind.DownloadingLlm
                || !LightState().TranscribeApi || lights.TranscribeFellBack || lights.Current(LightState()) is Backend.Cpu or Backend.Gpu);
        view.StripProgress(phaseText, p.Percent, cancellable);
        if (phaseLog.ShouldLog(p, phaseText)) Log.Info("Phase: " + phaseText);
    });

    /// <summary>What the Retry button does for the error currently shown (null: no retry offered).</summary>
    Action? retryAction;

    public void Retry()
    {
        modelLoadBlocked = false;
        var a = retryAction; retryAction = null; view.StripRetryTaken();
        Log.Info("Retry requested by the user");
        a?.Invoke();
    }

    void ShowStrip(bool firstStartHint)
    {
        retryAction = null;
        cancelRequested = false;
        stripOpen = true;
        view.StripOpen(firstStartHint ? Strings.Get("FirstStartHint") : null);
    }

    /// <summary>Ends a run: errors and API warnings stay visible instead of silently returning to "ready".</summary>
    void FinishStrip(int errors, string lastError, IReadOnlyList<string> warnings)
    {
        if (errors > 0 || warnings.Count > 0)
        {
            phaseText = errors > 0 ? Strings.Get("DoneWithErrors", errors, Plain(lastError)) : Strings.Get("DoneWithWarnings", Plain(warnings[^1]));
            view.StripDone(phaseText, errors > 0 && retryAction != null);
        }
        else { stripOpen = false; view.StripDone(null, false); }
        SetReady();
    }

    readonly NoSpeechMemory noSpeech;   // recordings without speech that stay (named or starred): not transcribed again on every scan or start
    readonly NoSpeechMemory failedFiles = new();   // failed files: a folder change alone does not start a run for them
    readonly HeardStore heardStore;   // transcripts of a collected run that still wait for their title: not made again after Stop, a close or a crash

    async Task ScanCoreAsync()
    {
        UpdateHeader();
        if (!AudioFolder.IsSet(folder)) { SetStatus(Strings.Get("FolderNotSet")); return; }
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); return; }
        RefreshList();
        var files = NoteProcessor.ListFiles(folder);   // one listing for all three kinds of work
        runSaw?.UnionWith(files.Where(NoteFiles.IsAudio).Select(f => Path.GetFileName(f)));
        runWanted = false;   // a recording saved here up to now is in this listing
        var plan = ScanPlan.Build(files, noSpeech, cancelledFiles, GoesAsOld());
        if (plan.Left > 0) oldDue = true;   // too old: the clean-up takes them (with Drive after the next sync, else after this run)
        var tray = !ProcessingActive;   // only the online service works then, and only on what goes there
        if (tray) plan.OnlyRecordings(GoesOnlineInTray);
        var todo = plan.Todo; var transcribeOnly = plan.TranscribeOnly;
        if (todo.Count == 0) { SetReady(); CloseStrip(); return; }
        syncOnly = false;   // real work from here on: a clicked action is refused, not queued

        var api = settings.Api;
        var firstStart = !tray && (!api.TranscribesAll && !File.Exists(Path.Combine(ModelsDir, WhisperTranscriber.FileName(WhisperModels.Get(PlannedWhisper().Model).Type))))
                         || (!tray && settings.UseLlm && !api.TextEnabled && !File.Exists(Path.Combine(ModelsDir, LocalLlm.ModelFile)));
        ShowStrip(firstStart);
        StatusKey = "Working"; SetStatus("");

        Services made;
        try { made = tray ? CreateServices(onlineOnly: true, finishLater: true) : CreateServices(waiting: todo.Count - transcribeOnly.Count); }
        catch (Exception ex) when (tray)
        {
            Log.Error("The online service is not usable, the recordings wait until Jotter is opened", ex);
            PauseCloudInTray(); CloseStrip(); SetReady();
            return;
        }
        await using var svc = made;
        heardStore.Prune();
        curTotal = todo.Count;
        var token = runCts!.Token;
        string? curPath = null;
        var cloudAway = false;   // in the tray: the service cannot be used now, so the others wait too
        RunResult result;
        try { result = await NoteRunner.RunAsync(plan, svc.Proc, noSpeech, tray ? new() : failedFiles, () => autoPaused || cloudAway || token.IsCancellationRequested || quitting || closed, token,
            onStart: (index, total, path) => { BeginDraft(curPath = path); curIndex = index; curTotal = total; curFile = Path.GetFileName(path); Report(new ProgressInfo(ProgressKind.Transcribing)); },
            onError: ex => { MarkFailed(); if (tray) cloudAway = !NoteFailedInTray(curPath, ex); },
            afterEach: () => FinishDraft(curPath, () => RefreshList()), say: Said,
            collect: svc.Collect,
            onFinishStart: (index, total, path) => { curPath = path; curIndex = index; curTotal = total; curFile = Path.GetFileName(path); Report(new ProgressInfo(ProgressKind.Titling)); },
            kept: heardStore); }
        finally { ClearDrafts(); }
        int errors = result.Errors; string lastError = result.LastError;
        if (timingsChanged) { timingsChanged = false; try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } }
        if (result.ModelLoadBlocked) modelLoadBlocked = true;
        // The card did its work: an earlier hang was a single one.
        if (settings.GpuHangs > 0 && whisperCache is { UsingGpu: true }) { settings.GpuHangs = 0; try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } }
        RefreshList();   // a run that stopped early has not redrawn its last file
        if (autoPaused || token.IsCancellationRequested)
        {
            if (!autoPaused) foreach (var path in todo.Where(File.Exists)) cancelledFiles.Add(path);   // the finished ones are renamed or have their text
            CloseStrip(); SetReady(); return;
        }
        if (tray)
        {
            // Nobody looks, and nothing is lost: what failed waits, for a later try here or for the open window with its local model.
            if (errors == 0) cloudPause = TimeSpan.Zero;
            else if (cloudAway) PauseCloudInTray();
            CloseStrip(); SetReady(); return;
        }
        // Failed recordings keep their old name, so a new scan picks up exactly those (plus anything new).
        if (errors > 0) retryAction = () => _ = ScanAndProcessAsync();
        FinishStrip(errors, lastError, svc.Warnings);
    }

    // ---- In the tray without "Stay active in the tray": only the online service works ----
    readonly LaterWork later;   // what these notes still need: audio edits, a title by the AI model
    bool trayRun;               // the run in progress (or the last one) began that way
    TimeSpan cloudPause;        // how long the online service was left alone after the last failure
    DateTime cloudNotBefore;
    NoSpeechMemory cloudRefused = new();   // recordings the service refuses (too large, unknown model): not sent again and again

    bool RedoInTray => CloudInTray && (settings.Api.TextEnabled || !settings.UseLlm);

    void ResetCloudInTray() { cloudPause = TimeSpan.Zero; cloudNotBefore = default; cloudRefused = new(); }

    /// <summary>Leaves the service alone for 5 minutes, then twice as long after each failure, at most an hour.</summary>
    void PauseCloudInTray()
    {
        cloudPause = cloudPause == TimeSpan.Zero ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(Math.Min(60, cloudPause.TotalMinutes * 2));
        cloudNotBefore = DateTime.Now + cloudPause;
        Log.Info($"In the tray: the next try with the online service in {cloudPause.TotalMinutes:0} minutes or when Jotter is opened");
    }

    /// <summary>Is this recording one that the online service transcribes while Jotter is hidden as "inactive"?</summary>
    bool GoesOnlineInTray(string path)
    {
        var api = settings.Api;
        return CloudInTray && DateTime.Now >= cloudNotBefore && !cloudRefused.Contains(path)
            && CloudUse.GoesOnline(api.TranscribeEnabled, api.SendsLongOnly, api.SendsLongOnly ? LengthOf(path) : null);
    }

    bool WaitsForCloudInTray() =>
        ScanPlan.Build(NoteProcessor.ListFiles(folder), noSpeech, cancelledFiles, GoesAsOld()).OnlyRecordings(GoesOnlineInTray).Todo.Count > 0
        || (RedoInTray && redo.IsDue(folder));

    /// <summary>True when only this recording is concerned; false when the others would fail the same way now.</summary>
    bool NoteFailedInTray(string? path, Exception ex)
    {
        if (CloudFailures.Of(ex) != CloudFailure.Rejected) return false;
        if (path != null && File.Exists(path)) cloudRefused.Add(path);
        return true;
    }

    /// <summary>The window is open (or Jotter may work in the tray): does what the notes from the time in the tray still need.</summary>
    async Task FinishLaterAsync()
    {
        if (autoPaused || quitting || !ProcessingActive || playback != null || !AudioFolder.IsUsable(folder) || !later.Any(folder)) return;
        var dir = folder;
        var todo = (await Task.Run(() => later.Take(dir))).Where(w => !InUse(w.AudioPath, starting: true)).ToList();
        if (todo.Count == 0 || autoPaused || quitting) return;
        syncOnly = false;
        ShowStrip(settings.UseLlm && todo.Exists(w => w.NewTitle) && !File.Exists(Path.Combine(ModelsDir, LocalLlm.ModelFile)));
        StatusKey = "Working"; SetStatus("");
        Log.Info($"Finishing {todo.Count} note(s): audio edits from the time in the tray, titles by the local AI");
        var token = runCts!.Token;
        await using var svc = CreateServices(waiting: todo.Count);
        try
        {
            for (var i = 0; i < todo.Count && !autoPaused && !token.IsCancellationRequested && !quitting && !closed; i++)
            {
                var w = todo[i];
                UnlockRedone();
                curIndex = i + 1; curTotal = todo.Count; curFile = Path.GetFileName(w.AudioPath);
                var (path, entry) = (w.AudioPath, w.Entry);
                bool May() => w.CanFinish(path) && ui.Invoke(() => LockForRedo(path));
                try
                {
                    if (w.NewTitle)
                    {
                        var name = Path.GetFileNameWithoutExtension(path);
                        try
                        {
                            // The local AI first, when it is switched on. Without an answer from it, a title of the online service
                            // stays, and a simple one gets what the settings say.
                            var made = false;
                            if (settings.UseLlm && svc.Llm is { } ai)
                            {
                                titlingHere = true;
                                path = await Task.Run(() => svc.Proc.RetitleAsync(w.AudioPath, token, May, async (text, ct) => { var title = await ai.TitleOrNullAsync(text, ct); made = title != null; return title; }));
                                titlingHere = false;
                            }
                            if (!made && entry.SimpleName != null) path = await Task.Run(() => svc.Proc.RetitleAsync(w.AudioPath, token, May));
                        }
                        catch (Exception ex) when (ex is not NoteInUseException && !token.IsCancellationRequested) { Log.Error("No new title, the note keeps its name: " + path, ex); }
                        entry = later.Titled(entry, path);
                        var newName = Path.GetFileNameWithoutExtension(path);
                        if (newName != name)
                        {
                            var open = Selected == name;
                            if (open) SetTranscript(newName, view.TranscriptText);
                            if (editedNotes.Remove(name)) editedNotes.Add(newName);
                            unread.Rename(name, newName); RefreshList();
                            if (open) { view.SelectedNote = newName; redoLocked = newName; }
                        }
                    }
                    if (entry.Edits)
                    {
                        await Task.Run(() => svc.Proc.EditLaterAsync(path, token, May));
                        var name = Path.GetFileNameWithoutExtension(path);
                        NoteRows.Durations.TryRemove(name, out _);
                        if (Selected == name) { view.WavePeaks = null; UpdateAudioLength(name); }   // the waveform is read again after the run
                    }
                    later.Done(entry);
                }
                catch (NoteInUseException) { Log.Info("Left for later, the note is in use: " + w.AudioPath); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception ex) { Log.Error("Finishing the note failed, it is tried again later: " + w.AudioPath, ex); }
            }
        }
        finally { titlingHere = false; if (cancelRequested) later.Postpone(); UnlockRedone(); CloseStrip(); SetReady(); RefreshList(); }
    }

    bool titlingHere;      // the local AI makes a title although an online service is chosen for it
    bool openedMeanwhile;   // the window was opened during a run: the notes that waited for it are next

    /// <summary>The window is opened: titles of the online service that waited for it are made again by the local AI.</summary>
    void Opened()
    {
        later.Opened();
        openedMeanwhile = scanning && later.Any(folder);
    }

    /// <summary>
    /// Transcribes the notes again that the local model did only because the online service was away. Part of an automatic run, so
    /// it never happens with Auto-transcribe off. Failures only go to the log: the note has its local transcript.
    /// </summary>
    async Task RedoOnlineAsync()
    {
        // In the tray as "inactive" no local AI model makes the new title: such notes wait for the open window.
        if (autoPaused || quitting || !(ProcessingActive || RedoInTray) || !settings.Api.TranscribeEnabled || !AudioFolder.IsUsable(folder)
            || playback != null || view.HasOpenDialog || !redo.IsDue(folder)) return;
        var dir = folder;
        var todo = (await Task.Run(() => redo.Take(dir, sources, wanted: settings.Api.SendsLongOnly ? path => CloudUse.IsLong(LengthOf(path)) : null))).Where(w => !InUse(w.AudioPath, starting: true) && !cancelledFiles.Contains(w.AudioPath)).ToList();
        if (todo.Count == 0 || autoPaused || quitting) return;
        Services svc;
        try { svc = CreateServices(onlineOnly: true); }
        catch (Exception ex)
        {
            Log.Error("The online service is not usable, notes keep their local transcript", ex);
            foreach (var w in todo) redo.Failed(w.Entry, CloudFailure.Account);   // until the settings change
            return;
        }
        syncOnly = false;
        ShowStrip(false); StatusKey = "Working"; SetStatus("");
        Log.Info($"The online service may be back: transcribing {todo.Count} note(s) again");
        var token = runCts!.Token;
        var changedElsewhere = ChangedElsewhere(dir, token);
        await using (svc)
        {
            try
            {
                await CloudRedo.RunAsync(redo, todo, svc.Proc, () => autoPaused || token.IsCancellationRequested || quitting || closed, token,
                    mayReplace: w => !changedElsewhere(w.TranscriptPath) && ui.Invoke(() => LockForRedo(w.AudioPath)),
                    onStart: (index, total, path) =>
                    {
                        UnlockRedone();
                        curIndex = index; curTotal = total; curFile = Path.GetFileName(path);
                        Report(new ProgressInfo(ProgressKind.Transcribing));
                    },
                    onDone: (path, result) =>
                    {
                        var name = Path.GetFileNameWithoutExtension(path);
                        var newName = Path.GetFileNameWithoutExtension(result.AudioPath);
                        var open = Selected == name;
                        if (open) SetTranscript(newName, result.Text);
                        editedNotes.Remove(name);
                        if (newName != name)
                        {
                            unread.Rename(name, newName); RefreshList();
                            if (open) view.SelectedNote = newName;
                        }
                        redoLocked = open ? newName : null;
                        UnlockRedone();
                    });
            }
            finally
            {
                if (token.IsCancellationRequested && !autoPaused) foreach (var w in todo.Where(w => File.Exists(w.AudioPath))) cancelledFiles.Add(w.AudioPath);
                UnlockRedone(); CloseStrip(); SetReady();
            }
        }
    }

    /// <summary>
    /// An edit another device made since the sync at the start of this run would lose against a new transcript ("the newer
    /// one wins"), so Drive is asked once more right before a note is replaced. The answer takes a transcript and runs on the worker thread.
    /// </summary>
    Func<string, bool> ChangedElsewhere(string dir, CancellationToken token)
    {
        var d = settings.Drive;
        if (!d.Usable) return _ => false;
        var drive = new DriveSync(driveClient(d, lab.History), d.FolderId, dir);
        return txt =>
        {
            try { if (!drive.ChangedOnDriveAsync(txt, token).GetAwaiter().GetResult()) return false; }
            catch (Exception ex) when (!token.IsCancellationRequested) { Log.Info("Drive could not be asked before transcribing again; going on: " + ex.Message); return false; }
            Log.Info("Left for the next sync, the note was changed on another device: " + txt);
            return true;
        };
    }

    string? redoLocked;   // the open note, while a run replaces its transcript

    /// <summary>Right before a run replaces the transcript of a note: false while the user works on it, else the open note cannot be changed until <see cref="UnlockRedone"/>.</summary>
    bool LockForRedo(string audioPath)
    {
        if (InUse(audioPath, starting: false)) return false;
        var name = Path.GetFileNameWithoutExtension(audioPath);
        if (Selected == name)
        {
            redoLocked = name;
            view.TranscriptReadOnly = view.TitleReadOnly = true;
            CanDelete = view.CanPlay = view.CanRetranscribe = false;
        }
        return true;
    }

    void UnlockRedone() { if (redoLocked != null && Selected == redoLocked) SelectionChanged(); redoLocked = null; }

    // ---- "Retranscribe with a stronger model" ----
    readonly StrongerRedo stronger;
    CancellationTokenSource? strongerCts;   // while such a run is on: a click on something else ends it
    bool strongerOff;      // "Cancel", or the model is not to be had: not again before the refresh button, the Auto-transcribe switch, new settings or the next start
    bool strongerLeft;     // notes are left for a later run
    bool strongerGoesOn;   // and that run can follow at once
    /// <summary>Notes per run: after each run the results go to Drive, and new recordings come first.</summary>
    const int StrongerBatch = 5;

    /// <summary>These notes can wait: ends the run over them, so that what the user clicked comes first. False when no such run is on.</summary>
    bool StopStronger()
    {
        if (strongerCts is not { } cts) return false;
        cts.Cancel();
        return true;
    }

    /// <summary>
    /// Transcribes notes again whose transcript is from a weaker model or an online service and was not edited. The last and least
    /// part of an automatic run: only when the scan left nothing to do or to say. Failures only go to the log: the note has its transcript.
    /// </summary>
    async Task RedoStrongerAsync()
    {
        strongerLeft = strongerGoesOn = false;
        if (!settings.RetranscribeStronger || settings.Api.TranscribesAll || strongerOff || modelLoadBlocked || stripOpen
            || autoPaused || quitting || !ProcessingActive || !AudioFolder.IsUsable(folder)) return;
        var dir = folder;
        var model = PlannedWhisper().Model;
        // The card failed earlier and the smaller model stands in for this session.
        if (whisperCache is { Loaded: true } loaded && ModelStrength.Of(WhisperTranscriber.Slug(loaded.ActiveModel)) < ModelStrength.Of(model)) model = WhisperTranscriber.Slug(loaded.ActiveModel);
        var old = GoesAsOld();
        // The long ones are meant to come from the online service: its transcripts stay, whichever model is chosen here.
        var longOnly = settings.Api.SendsLongOnly;
        var found = await Task.Run(() => stronger.Find(dir, sources, model, old, keep: (audio, made) => longOnly && made.Cloud && CloudUse.IsLong(LengthOf(audio))));
        if (found.Count == 0) return;
        strongerLeft = true;
        if (playback != null || view.HasOpenDialog || autoPaused || quitting || runWanted || actionWaiting || refreshWaiting || runCts!.IsCancellationRequested) return;
        var todo = found.Where(w => !InUse(w.AudioPath, starting: true) && !editedNotes.Contains(Path.GetFileNameWithoutExtension(w.AudioPath))).Take(StrongerBatch).ToList();
        if (todo.Count == 0) return;
        using var cts = strongerCts = CancellationTokenSource.CreateLinkedTokenSource(runCts.Token);
        var token = cts.Token;
        syncOnly = false;
        ShowStrip(false); StatusKey = "Working"; SetStatus("");
        Log.Info($"Transcribing {todo.Count} of {found.Count} note(s) again with the stronger model {model}");
        var changedElsewhere = ChangedElsewhere(dir, token);
        try
        {
            await using var svc = CreateServices(waiting: 0, localSpeech: true);
            var outcome = await stronger.RunAsync(todo, svc.Proc, () => svc.Used,
                // A new recording does not wait for old notes. (One that is still being written ends this run, too.)
                () => token.IsCancellationRequested || autoPaused || quitting || closed || runWanted || playback != null || NewWaits(dir), token,
                mayReplace: w => !changedElsewhere(w.TranscriptPath) && ui.Invoke(() => LockForRedo(w.AudioPath)),
                onStart: (index, total, path) =>
                {
                    UnlockRedone();
                    curIndex = index; curTotal = total; curFile = Path.GetFileName(path);
                    Report(new ProgressInfo(ProgressKind.Transcribing));
                },
                onDone: (w, text) =>
                {
                    var name = Path.GetFileNameWithoutExtension(w.AudioPath);
                    if (Selected == name) SetTranscript(name, text);
                    UnlockRedone();
                });
            if (outcome.Blocked) strongerOff = true;
            strongerLeft = found.Count > outcome.Replaced;
            strongerGoesOn = strongerLeft && outcome.Replaced > 0 && !strongerOff && !token.IsCancellationRequested;
            if (outcome.Replaced > 0) RefreshList();
        }
        finally
        {
            strongerCts = null;
            if (cancelRequested) strongerOff = true;
            UnlockRedone(); CloseStrip(); SetReady();
        }
    }

    /// <summary>The length of a recording, as the list shows it. Reads the file when the list has not got to it yet; zero when it cannot be read.</summary>
    TimeSpan LengthOf(string audioPath)
    {
        if (NoteRows.Durations.TryGetValue(Path.GetFileNameWithoutExtension(audioPath), out var known)) return known;
        try { return platform.AudioPlayer.Duration(audioPath); }
        catch (Exception ex) { Log.Info($"The length of {audioPath} cannot be read: {ex.Message}"); return TimeSpan.Zero; }
    }

    bool NewWaits(string dir)
    {
        try { return NoteProcessor.HasPending(dir, noSpeech, failedFiles, cancelledFiles); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Is the user working on this note? Then it must not be replaced. Before the start, a cursor in one of its boxes counts too.</summary>
    bool InUse(string audioPath, bool starting)
    {
        var name = Path.GetFileNameWithoutExtension(audioPath);
        if (Selected != name && shownNote != name) return false;
        return transcriptDirty || playback != null || (titleNote == name && view.TitleText.Trim() != TitleFor(name))
            || (starting && view.EditingText);
    }

    /// <summary>Creates the transcript of the selected note again, with a new title: the recording and its transcript are renamed to match.</summary>
    public async Task RetranscribeSelectedAsync()
    {
        if (Selected is not { } name || !await LeaveEditsAsync()) return;
        if (editedNotes.Contains(name) && await view.AskAsync(Strings.Get("EditedRetranscribe"), Ask.YesNo) != Answer.Yes) return;
        if (!await ReadyForActionAsync() || Selected != name) return;
        transcriptDirty = false;   // the user agreed to replace the edits
        UpdateSaveButtons();
        _ = HasAudio(name) ? RetranscribeAsync(name) : RetitleOrphanAsync(name);
    }

    /// <summary>Transcript-only note: new title (and date) from its text, the .txt is renamed.</summary>
    async Task RetitleOrphanAsync(string name)
    {
        if (scanning) { SetStatus(Strings.Get("Busy")); return; }
        if (!SaveTranscript()) return;
        scanning = true;
        trayWork = "TrayRetitle";
        runCts = new CancellationTokenSource();
        StatusKey = "Working"; SetStatus("");
        string? renamedTo = null; string error = "";
        try
        {
            await using var svc = CreateServices();
            var token = runCts.Token;
            var path = Path.Combine(folder, name + ".txt");
            var result = await Task.Run(() => svc.Proc.RetitleTranscriptAsync(path, token));
            var newName = Path.GetFileNameWithoutExtension(result);
            if (newName != name) renamedTo = newName;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { error = ex.Message; Log.Error("Titling failed for " + name, ex); }
        finally
        {
            scanning = false; runCts?.Dispose(); runCts = null;
            StatusKey = "Ready"; UpdateHeader();
            if (renamedTo != null) { if (editedNotes.Remove(name)) editedNotes.Add(renamedTo); unread.Rename(name, renamedTo); RefreshList(); view.SelectedNote = renamedTo; }
            SelectionChanged();
        }
        await SyncNowAsync();   // Drive follows right away, as after Re-transcribe
        if (error != "") SetStatus(error);   // after the sync, which clears the line
    }

    async Task RetranscribeAsync(string name)
    {
        if (scanning) { SetStatus(Strings.Get("Busy")); return; }
        scanning = true;
        string audio;
        try { audio = AudioPath(name); } catch { scanning = false; return; }
        runCts = new CancellationTokenSource();
        manualRun = true;
        trayWork = "TrayRetranscribe";
        StopPlayback();
        CanDelete = view.CanPlay = view.CanRetranscribe = false; view.TitleReadOnly = true;
        curIndex = 1; curTotal = 1; curFile = Path.GetFileName(audio);
        ShowStrip(false); StatusKey = "Working"; SetStatus("");
        int errors = 0; string lastError = ""; var warnings = new List<string>(); string? renamedTo = null;
        double? place = null;   // where the text in the making was being read
        BeginDraft(audio);
        try
        {
            await using var svc = CreateServices();
            var token = runCts!.Token;
            var result = await Task.Run(() => svc.Proc.RetranscribeAndRenameAsync(audio, token, addMissingEdits: true));
            var newName = Path.GetFileNameWithoutExtension(result.AudioPath);
            editedNotes.Remove(name);
            warnings.AddRange(svc.Warnings);
            if (newName != name) renamedTo = newName;   // also when another note was chosen meanwhile: the read state moves with the note
            if (Selected == name) { place = DraftPlace; SetTranscript(renamedTo ?? name, result.Text); }
        }
        catch (OperationCanceledException) when (cancelRequested || autoPaused || quitting || closed) { Log.Info("Re-transcribe stopped: " + audio); }
        // Deleted meanwhile (the note was no longer the open one): nothing to show, only the log.
        catch (Exception ex) when (ex is not ModelLoadException && !File.Exists(audio) && Directory.Exists(folder)) { Log.Info($"Re-transcribe dropped, the recording was deleted meanwhile ({ex.Message}): {audio}"); }
        catch (Exception ex)
        {
            errors = 1; lastError = Strings.Get("RetranscribeFailed", Said(ex)); MarkFailed();
            Log.Error("Re-transcribe failed for " + audio, ex);
        }
        finally
        {
            scanning = false; runCts?.Dispose(); runCts = null;
            manualRun = false;
            ClearDrafts();   // the transcript is back in its box: the new one, or the old one after an error or "Cancel"
            // The audio may have been edited first, also when the transcript then failed: length and waveform are read again.
            NoteRows.Durations.TryRemove(name, out _);
            peaksNote = null;
            if (renamedTo == null && Selected != name) RefreshList();
            if (renamedTo != null)
            {
                var wasSelected = Selected == name;
                unread.Rename(name, renamedTo); RefreshList();
                if (wasSelected) view.SelectedNote = renamedTo;   // the note has a new name now
            }
            SelectionChanged();
            if (place is { } offset && Selected == (renamedTo ?? name)) view.ScrollTranscriptTo(offset);
        }
        if (cancelRequested) warnings.Clear();   // nothing to report about work the user stopped
        if (errors > 0) retryAction = () => _ = RetranscribeAsync(name);
        FinishStrip(errors, lastError, warnings);
        _ = SyncNowAsync();
    }
}
