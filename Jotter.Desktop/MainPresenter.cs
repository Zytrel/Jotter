using Jotter.Core;
using Jotter.Local;

namespace Jotter.Desktop;

/// <summary>
/// Everything the main window does, without a window: the list of notes, the open note, the runs that transcribe and name
/// recordings, the sync with Google Drive, playback, updates and the tray. A window implements <see cref="IMainView"/>, passes on
/// what the user does and shows what it is told. All members run on the UI thread (<see cref="IUiThread"/>).
/// The parts: this file (settings, header, tray, start and end), Run (runs and the progress strip), Models (local and online
/// backends), Drive, Watch (the audio folder), List, Note (the open note and its recording), Draft (the transcript in the making), Follow (reading along),
/// Undo (after deleting), Import (adding audio files), Welcome (the first start), Player, Updates.
/// </summary>
public sealed partial class MainPresenter
{
    readonly IMainView view;
    readonly IDesktopPlatform platform;
    readonly IUiThread ui;
    readonly IAudioLab lab;
    readonly Settings settings;
    readonly Func<DriveSettings, AudioEditHistory, DriveClient> driveClient;

    /// <param name="settings">Tests pass their own; the app loads the saved ones.</param>
    /// <param name="dataDir">Tests keep everything that is remembered between starts (settings, marks, models) in a folder of their own; the app uses the user's.</param>
    /// <param name="driveClient">Tests give a Drive of their own; the app talks to Google's with the stored sign-in.</param>
    public MainPresenter(IMainView view, IDesktopPlatform platform, IUiThread ui, Settings? settings = null, string? dataDir = null,
        Func<DriveSettings, AudioEditHistory, DriveClient>? driveClient = null)
    {
        this.view = view; this.platform = platform; this.ui = ui;
        this.driveClient = driveClient ?? ((d, history) =>
            new DriveClient(GoogleAuth.For(d.EffectiveClientId, d.EffectiveClientSecret, d.RefreshToken)) { AudioHistory = history });
        lab = platform.AudioLab;
        Gpu = platform.Gpu;
        this.settings = settings ?? Settings.Load(platform.Autostart.IsEnabled);
        string? In(string file) => dataDir == null ? null : Path.Combine(dataDir, file);
        settingsFile = In("settings.json");
        ModelsDir = In("models") ?? Settings.ModelsDir;
        unread = new(In("unread.json") ?? UnreadTracker.DefaultPath);
        stars = new(In("stars.json"));
        sources = new(In("transcript-sources.json"));
        titleSources = new(In("title-sources.json"), titles: true);
        redo = new(In("cloud-redo.json"));
        stronger = new(In("stronger-redo.json"));
        noSpeech = new(In("no-speech.json") ?? NoSpeechMemory.DefaultFile);
        wordTimes = new(In("word-times") ?? WordTimes.DefaultFolder);
        heardStore = new(In("heard.json") ?? HeardStore.DefaultFile);
        later = new(In("later.json") ?? LaterWork.DefaultFile);
        recordings = new(In("recording") ?? RecordingStore.DefaultDir);
        defaultFolder = In("Jotter") ?? DefaultFolder();
    }

    readonly string defaultFolder;   // the audio folder offered at the first start
    readonly string? settingsFile;   // null: where the app keeps its settings

    void SaveSettings() { if (settingsFile == null) settings.Save(); else settings.SaveTo(settingsFile); }

    /// <summary>Call once, when the window has its controls: sets the language, the texts and the tray icon.</summary>
    public void Init()
    {
        Strings.Language = settings.UiLanguage;
        ApplyLanguage();
        UpdateTray();
        _ = WatchMicrophonesAsync();
    }

    /// <summary>Width of the note list, as the user left it.</summary>
    public double ListWidth => settings.ListWidth;

    public void SaveListWidth(double width)
    {
        settings.ListWidth = Math.Round(width);
        try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
    }

    bool IsVisible => view.IsVisible;

    /// <summary>The folder the app works on: the chosen audio folder. With Google Drive on, it is also the local copy of the Drive folder.</summary>
    string folder => settings.Folder;
    readonly UnreadTracker unread;

    string status = "";
    string StatusKey = "Ready";

    /// <summary>Applies the current UI language to all texts.</summary>
    void ApplyLanguage()
    {
        view.ApplyLanguage();
        UpdateHeader();
        UpdatePauseUi();
        SelectionChanged();
        RefreshDots();
    }

    /// <summary>Auto-transcribe is switched off (saved setting; off on a fresh install). Manual re-transcribe still works.</summary>
    bool autoPaused => !settings.AutoTranscribe;

    void UpdatePauseUi()
    {
        view.ShowAutoTranscribe(!autoPaused);
        UpdateHeader();
        if (tray != null) UpdateTray();   // the tray menu has the same toggle
    }

    public void TogglePause()
    {
        settings.AutoTranscribe = !settings.AutoTranscribe;
        try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        Log.Info(autoPaused ? "Auto-transcribe switched off by the user" : "Auto-transcribe switched on by the user");
        if (autoPaused && scanning) { StatusKey = "Pausing"; SetStatus(""); runCts?.Cancel(); }   // abort at once; nothing half-done is left behind
        cancelledFiles = new();   // the switch is a fresh start either way
        strongerOff = false;
        UpdatePauseUi();
        if (!autoPaused) _ = ScanAndProcessAsync();
    }

    /// <summary>Header right side: folder · note count · processing status.</summary>
    void UpdateHeader()
    {
        var driveExpired = settings.Drive.Enabled && settings.Drive.ReauthNeeded && !settings.Drive.SignedIn;
        var driveOn = settings.Drive.Usable || driveExpired;
        bool showError = driveExpired || (!driveSyncing && driveError != null);
        var driveTip = driveSyncing ? Strings.Get("SyncingDrive")
            : driveExpired ? Strings.Get("DriveExpired") : driveError == null ? Strings.Get("DriveOn") : Strings.Get("DriveOff", driveError);
        // The count comes from the last listing of the folder (RefreshList); the header is redrawn far more often than files change.
        var count = AudioFolder.IsUsable(folder) ? recordingCount ??= NoteFiles.CountRecordings(folder) : 0;
        view.ShowHeader(new HeaderState(AudioFolder.IsSet(folder) ? folder : null, settings.Drive.Usable ? folder + "\n" + settings.Drive.FolderPath : folder,
            driveOn, showError, driveTip, Strings.Get(driveOn ? "DriveRefreshNow" : "RefreshNow"), count, Strings.Get("NoteCount", count),
            status.Length > 0 ? status : Strings.Get("Processing") + " " + Strings.Get(autoPaused && !scanning ? "ProcessingOff" : StatusKey)));
        UpdateLights();
    }

    bool plannedGpu;   // set when the services are created: the device the local speech model will use
    bool SmallCard => !WhisperModels.FitsWithTextModel(PlannedWhisper().Model, Gpu?.VramMb);   // too small for the speech model and the text model together
    volatile Task? cardFreed;      // a replaced text model letting go of the card
    bool timingsChanged;           // measured text model times wait to be saved with the settings
    volatile bool loadTextAhead;   // set there too: the local text model is on the CPU and has a title to make after each transcript
    readonly StatusLights lights = new();

    bool longOnline;   // "long recordings only": the recording being transcribed goes to the online service
    LightInputs LightState() => new(settings.Api.TranscribesAll || (settings.Api.SendsLongOnly && longOnline), settings.Api.TextEnabled, settings.UseLlm, llmCache is { OnGpu: true }, LocalOnGpu());
    void MarkFailed() { lights.MarkFailed(LightState()); UpdateLights(); }
    bool LocalOnGpu() => whisperCache is { } w && (w.Loaded ? w.UsingGpu : plannedGpu);

    /// <summary>
    /// Gold and pulsing = this backend is doing work right now, gray = ready to be used, faint gray = not available with the
    /// current settings (no graphics card, no online service), red x = something failed on it in the last run.
    /// </summary>
    void UpdateLights()
    {
        var state = LightState();
        var current = scanning ? lights.Current(state) : null;
        bool gpu = current == Backend.Gpu, cpu = current == Backend.Cpu, cloud = current == Backend.Cloud;
        static LightView Light(bool on, bool ready, bool failed, string name, string key, bool off = false)
        {
            // Switched off for the speech model in the settings ("CPU only" / "GPU only"). The AI model for titles and corrections
            // can still work there (e.g. on the CPU while the speech model has a small card): then the light shows it.
            if (on || failed) off = false;
            if (off) ready = false;
            return new LightView(on && !failed, ready, failed, off,
                Strings.Get("LightTip", name, Strings.Get(failed ? "LightFailed" : on ? "LightOn" : ready ? "LightReady" : "LightOff"), Strings.Get(key)));
        }
        view.ShowLights(
            Light(cpu, true, lights.CpuFailed, "CPU", "LightCpuInfo", off: string.Equals(settings.WhisperDevice, "gpu", StringComparison.OrdinalIgnoreCase)),
            Light(gpu, Gpu != null, lights.GpuFailed, "GPU", "LightGpuInfo", off: string.Equals(settings.WhisperDevice, "cpu", StringComparison.OrdinalIgnoreCase)),
            Light(cloud, settings.Api.TranscribeEnabled || settings.Api.TextEnabled, lights.CloudFailed, Strings.Get("LightCloudName"), "LightCloudInfo"));
    }

    int? recordingCount;   // recordings in the folder at the last listing; null: not known yet

    void SetStatus(string text) { status = text; UpdateHeader(); }
    void SetReady() { status = ""; StatusKey = "Ready"; UpdateHeader(); }

    ITray? tray;
    bool trayTipShown;
    IUiTimer? notifyTimer;
    bool exiting;
    bool closed;
    /// <summary>Jotter is ending or its window is gone ("Exit" in the tray, the installer): after a question or a wait, open nothing and start nothing.</summary>
    bool Ending => closed || exiting;

    /// <summary>Stores the Google Drive settings (sign-in token included, encrypted) as soon as the Drive dialog is confirmed.</summary>
    void SaveDriveNow(DriveSettings drive)
    {
        TakeDrive(drive);
        try { SaveSettings(); Log.Info($"Google Drive settings saved: enabled={drive.Enabled}, signed in={drive.SignedIn}, folder={drive.FolderPath}"); }
        catch (Exception ex) { Log.Error("Google Drive settings could not be saved", ex); _ = view.AskAsync(ex.Message); }
    }

    /// <summary>The Drive settings from the dialog. A sync may have taken over a newer "Google Docs" option from another device while it was open: that one stays.</summary>
    void TakeDrive(DriveSettings drive)
    {
        if (settings.Drive.DocsAt > drive.DocsAt) (drive.Docs, drive.DocsAt, drive.DocsTrash) = (settings.Drive.Docs, settings.Drive.DocsAt, settings.Drive.DocsTrash);
        drive.LastSynced = settings.Drive.LastSynced;   // so does what a sync noted meanwhile
        settings.Drive = drive;
    }

    /// <summary>The theme the button in the header leads to: light or dark, or back to the theme in colors it was left from.</summary>
    /// <param name="systemDark">Whether the system itself is dark right now.</param>
    public string NextTheme(bool systemDark) => AppTheme.Switched(settings.Theme, settings.LeftTheme, systemDark, settings.Colors).Theme;

    /// <summary>Switches to <see cref="NextTheme"/> and remembers the choice ("System" is left by this).</summary>
    public void SwitchTheme(bool systemDark)
    {
        (settings.Theme, settings.LeftTheme) = AppTheme.Switched(settings.Theme, settings.LeftTheme, systemDark, settings.Colors);
        try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        view.ApplyTheme(settings.Theme, settings.Look, settings.Colors);
        UpdateLights();
    }

    /// <summary>The folder symbol and the path: opens the audio folder in the file manager; without a folder, the dialog to choose one.</summary>
    public void OpenFolder()
    {
        if (!AudioFolder.IsSet(folder) || !Directory.Exists(folder)) { _ = PickFolderAsync(); return; }
        try { platform.OpenFolder(folder); }
        catch (Exception ex) { Log.Error("Opening the audio folder failed", ex); SetStatus(ex.Message); }
    }

    bool settingsOpen;

    /// <param name="openDrive">The cloud icon: straight to the Google Drive dialog.</param>
    /// <param name="openOnline">Straight to the page of the online services.</param>
    public async Task OpenSettingsAsync(bool openDrive, bool openOnline = false)
    {
        if (settingsOpen || Ending) return;   // one sheet only, however the request arrives (automation, a queued click)
        if (!await LeaveEditsAsync()) return;   // the settings can change the folder under the open note
        CommitDelete();
        var folderBefore = folder;
        var driveBefore = settings.Drive.Usable ? settings.Drive.FolderId : "";   // the Drive dialog saves its settings at once, so the old folder has to be noted before
        var oldRuleBefore = OldRuleHere;
        var docsBefore = settings.Drive.DocsAt;
        var request = new SettingsRequest(settings, ModelsDir, ModelUse, update, channel => CheckUpdatesAsync(manual: true, channel), SaveDriveNow, openDrive, openOnline) { Benchmark = BenchmarkAsync };
        // The window may delete or replace model files: release the loaded models first (they are loaded again at the next run).
        if (!scanning) DisposeModels();
        Settings? r;
        settingsOpen = true;
        try { r = await view.EditSettingsAsync(request); } finally { settingsOpen = false; }
        if (r == null) return;
        // Changed in the dialog (not merely taken over from another device while it was open), and confirmed where more would go.
        var oldRuleChanged = (r.DeleteOld, r.DeleteOldValue, r.DeleteOldUnit) != (oldRuleBefore.On, oldRuleBefore.Value, oldRuleBefore.Unit)
            && await ConfirmOldRuleAsync(r, oldRuleBefore);
        modelLoadBlocked = false;
        redo.Reset();   // maybe another key or model
        ResetCloudInTray();
        strongerOff = false;
        var modelBefore = (settings.RetranscribeStronger, settings.WhisperModel, settings.WhisperDevice, settings.Api.TranscribesAll);
        var oldFolder = folderBefore;
        TakeDrive(r.Drive);
        var driveChanged = (r.Drive.Usable ? r.Drive.FolderId : "") != driveBefore;   // switched on/off or another Drive folder: sync (import) right away
        var folderChanged = r.Folder != settings.Folder || folder != oldFolder;
        if (folderChanged) recordingCount = null;
        settings.Folder = r.Folder; settings.UiLanguage = r.UiLanguage; settings.SpeechLanguage = r.SpeechLanguage;
        if (settings.Theme != r.Theme) settings.LeftTheme = "";   // chosen here: the button in the header starts anew
        settings.Api = r.Api; settings.Theme = r.Theme; settings.Colors = r.Colors; settings.Look = r.Look; settings.UseLlm = r.UseLlm; settings.CloseAction = r.CloseAction; settings.CloseWhileBusy = r.CloseWhileBusy; settings.ConfirmDelete = r.ConfirmDelete; settings.NormalizeAudio = r.NormalizeAudio; settings.TrimSilence = r.TrimSilence; settings.StartInTray = r.StartInTray;
        settings.BackupOriginals = r.BackupOriginals; settings.OriginalsInDrive = r.OriginalsInDrive; settings.BackupFolder = r.BackupFolder;
        settings.BackupPrune = r.BackupPrune; settings.BackupPruneValue = r.BackupPruneValue; settings.BackupPruneUnit = r.BackupPruneUnit;
        if (oldRuleChanged) { settings.DeleteOld = r.DeleteOld; settings.DeleteOldValue = r.DeleteOldValue; settings.DeleteOldUnit = r.DeleteOldUnit; OldRuleChanged(); }
        settings.WhisperModel = r.WhisperModel; if (settings.WhisperDevice != r.WhisperDevice) settings.GpuHangs = 0;
        settings.WhisperDevice = r.WhisperDevice; settings.RetranscribeStronger = r.RetranscribeStronger; settings.CheckModelUpdates = r.CheckModelUpdates; settings.FallbackMode = r.FallbackMode;
        var declickChanged = settings.DeclickAudio != r.DeclickAudio;
        settings.DeclickAudio = r.DeclickAudio; settings.DenoiseAudio = r.DenoiseAudio; settings.SkipSilence = r.SkipSilence;
        settings.Microphone = r.Microphone; settings.MicrophoneName = r.MicrophoneName; settings.RecordSampleRate = r.RecordSampleRate; settings.RecordBitRate = r.RecordBitRate;
        var channelChanged = settings.UpdateChannel != r.UpdateChannel;
        settings.CheckForUpdates = r.CheckForUpdates; settings.AutoUpdate = r.AutoUpdate; settings.UpdateChannel = r.UpdateChannel; settings.UpdatePopup = r.UpdatePopup;
        if (channelChanged) { settings.LastUpdateCheck = DateTime.MinValue; update = null; settings.PendingUpdate = null; }   // another channel: look again
        try { SaveSettings(); Log.Info("Settings saved. " + settings.Api.KeySummary()); }
        catch (Exception ex) { Log.Error("Settings could not be saved", ex); await view.AskAsync(ex.Message); }
        Strings.Language = settings.UiLanguage;
        PruneTick(null, EventArgs.Empty);   // enabling the option takes effect right away
        view.ApplyTheme(settings.Theme, settings.Look, settings.Colors);
        ReadOpenings();
        UpdateTray();
        ApplyLanguage();
        UpdateWatching();
        UpdateDrivePoll();
        _ = UpdateTickAsync();
        // The offers of the open recording were measured with the old switch (what Normalize and Trim would do changes with it).
        if (declickChanged && !folderChanged && !driveChanged && Selected is { } shown) { peaksNote = null; LoadPeaks(shown); }
        if ((oldRuleChanged || settings.Drive.DocsAt != docsBefore) && !folderChanged && !driveChanged) _ = SyncNowAsync();   // the other devices hear of it now, and with Drive the clean-up follows that sync
        if (folderChanged || driveChanged)
        {
            StopPlayback(); SetTranscript(null, "");
            try { RefreshList(); } catch (Exception ex) { Log.Error("Listing the new folder failed", ex); }   // never show the old folder's notes for the new folder
            _ = ScanAndProcessAsync();
            if (folderChanged) _ = RecoverRecordingsAsync();   // what could not be saved in the old one
        }
        else if (settings.RetranscribeStronger && !autoPaused && modelBefore != (true, settings.WhisperModel, settings.WhisperDevice, settings.Api.TranscribesAll))
        {
            strongerLeft = true;   // in case a sync is on right now: the next look at the folder starts it then
            _ = ScanAndProcessAsync();   // the notes the chosen model can do better, without waiting for the next look at Drive
        }
    }

    /// <summary>
    /// The tray icon is always there while the app runs (so it can be found); the settings only decide whether the window
    /// hides into it on minimize/close. Also refreshes the menu texts after a language change.
    /// </summary>
    void UpdateTray()
    {
        try
        {
            if (tray == null)
            {
                tray = platform.CreateTray();
                tray.Activated += () => ui.Invoke(ShowFromTray);
            }
            tray.SetMenu(
            [
                new(Strings.Get("TrayOpen"), () => ui.Invoke(ShowFromTray)),
                new(Strings.Get("AutoTranscribe"), () => ui.Invoke(TogglePause), Checked: !autoPaused),
                .. update == null ? Array.Empty<TrayMenuItem>() : [new TrayMenuItem(Strings.Get("TrayUpdate", update.Version), () => ui.Invoke(() => _ = OfferUpdateAsync(update)))],
                new(Strings.Get("TrayExit"), () => ui.Invoke(ExitNow)),
            ]);
            ShowTrayState();   // a new icon, or the tooltip in another language
            Log.Info($"Tray: icon visible={tray.IsVisible}, closeAction={settings.CloseAction}");
        }
        catch (Exception ex)
        {
            Log.Error("Tray icon could not be created", ex);
            tray = null;
        }
    }

    /// <summary>
    /// The "new notes" dot on the tray icon: on while the window is hidden and a note that came meanwhile is still unread. It goes out
    /// by itself once they were all read on another device or deleted, and when the window opens.
    /// </summary>
    void UpdateBadge()
    {
        var on = !IsVisible && unread.AnyArrived;
        if (on == trayNewNotes) return;
        trayNewNotes = on;
        ShowTrayState();
    }
    bool trayNewNotes, trayCheckQueued;
    string? trayWork;   // the text of the work a click started (an edit of the audio, a new transcript or title); null in an automatic run

    /// <summary>
    /// Tells the tray icon what to show: the "new notes" dot and whether recordings are processed right now (transcribing,
    /// titles, edits of the audio). A run that only syncs with Google Drive does not count: that happens every 2 minutes.
    /// The state comes from the run itself, so it ends with it, whatever ended it (error, Cancel, Auto-transcribe off).
    /// </summary>
    void ShowTrayState()
    {
        if (tray == null || closed) return;
        var working = scanning && !syncOnly;
        var tip = trayNewNotes ? Strings.Get("TrayNewNotes") : "Jotter";
        if (recording != null) tip += (trayNewNotes ? ", " : " - ") + Strings.Get("Recording");
        if (working)
        {
            // What a click started says so itself; an automatic run says which recording is on, and when its audio is edited.
            var counted = curTotal > 1 && curIndex >= 1 && curIndex <= curTotal;
            var audio = lights.Activity == ProgressKind.Normalizing;
            tip += (trayNewNotes || recording != null ? ", " : " - ") + (trayWork != null ? Strings.Get(trayWork)
                : counted ? Strings.Get(audio ? "TrayAudioCount" : "TrayWorkingCount", curIndex, curTotal)
                : Strings.Get(audio ? "TrayAudio" : "TrayWorking"));
        }
        try { tray.SetState(trayNewNotes, working, tip); }
        catch (Exception ex) { Log.Error("Tray icon could not be updated", ex); }
    }

    /// <summary>
    /// Looks at the tray state after what runs right now: the start of a run says "work" for a moment before it says
    /// "only a sync", and the icon must not flash gold for that.
    /// </summary>
    void QueueTrayState()
    {
        if (trayCheckQueued) return;
        trayCheckQueued = true;
        ui.Post(() => { trayCheckQueued = false; ShowTrayState(); });
    }


    /// <summary>While the window is hidden: look for new recordings every few minutes (also when nothing else runs) and show the dot.</summary>
    void StartNotifyCheck()
    {
        unread.SeenAll();   // what was in the list so far is no news
        notifyTimer ??= ui.CreateTimer(TimeSpan.FromMinutes(2));
        notifyTimer.Tick -= NotifyTick; notifyTimer.Tick += NotifyTick;
        notifyTimer.Start();
        NotifyTick(null, EventArgs.Empty);
    }

    void StopNotifyCheck() { notifyTimer?.Stop(); unread.SeenAll(); UpdateBadge(); }

    void NotifyTick(object? sender, EventArgs e)
    {
        if (IsVisible) return;
        if (!AudioFolder.IsUsable(folder)) return;
        try { RefreshList(); }   // shows what arrived (also notes named by the phone) and lights the dot for new ones
        catch (Exception ex) { Log.Error("Looking for new recordings failed", ex); }
    }

    public void ShowFromTray()
    {
        StopNotifyCheck();
        view.ShowWindow(activate: true);
        ResetCloudInTray();
        _ = CheckMicrophoneAsync();
        UpdateWatching();
        UpdateDrivePoll();   // the open window has its own time
        _ = ScanAndProcessAsync();   // paused mode: catch up on what arrived meanwhile (no-op when nothing is new or a run is active)
    }

    /// <summary>
    /// Hides the window in the tray; the first time a balloon tells the user where it went. Returns false (and leaves the
    /// window alone) if there is no working tray icon, so the window can never vanish without a way back.
    /// </summary>
    bool HideToTray()
    {
        if (tray is not { IsVisible: true }) { Log.Error("Not hiding the window: there is no tray icon"); return false; }
        CommitDelete();
        view.HideWindow();
        StartNotifyCheck();
        UpdateWatching();
        UpdateDrivePoll();   // the tray has its own time
        ScheduleModelRelease();
        if (settings.CloseAction == "background" || CloudInTray) _ = ScanAndProcessAsync();   // files that arrived before hiding
        if (recording != null) tray.ShowHint("Jotter", Strings.Get("TrayHintRecording"));   // every time: nobody should forget it
        else if (!trayTipShown)
        {
            trayTipShown = true;
            tray.ShowHint("Jotter", Strings.Get(settings.CloseAction == "background" ? "TrayHintBackground" : CloudInTray ? "TrayHintCloud" : "TrayHint"));
        }
        return true;
    }

    bool quitting;

    /// <summary>Asked to end from outside (the installer): cancels a run, waits for it to finish cleanly and closes.</summary>
    public async Task QuitAsync()
    {
        if (quitting || !SaveTranscript()) return;   // nobody can be asked here: an edited transcript is saved rather than lost
        Log.Info("Closing on request (installer)");
        quitting = exiting = true;
        StopWatching();
        runCts?.Cancel();
        // Saving a long recording can take a moment. What is not saved by then comes at the next start.
        await Task.WhenAny(FinishRecordingAsync(), Task.Delay(TimeSpan.FromSeconds(20)));
        for (var i = 0; scanning && i < 200; i++) await Task.Delay(100);
        view.CloseWindow();
        if (quitting) view.ShutdownApp();
    }
    /// <summary>Closes the app for good (used after an unexpected error and by "Exit" in the tray), ignoring the tray option.</summary>
    public void ExitNow() { exiting = true; view.CloseWindow(); }

    /// <summary>
    /// The window is about to close. False: it stays (the user keeps editing or waits for the run), or it went into the tray instead.
    /// </summary>
    public async Task<bool> ClosingAsync()
    {
        if (!await LeaveEditsAsync())
        {
            exiting = quitting = false;
            UpdateWatching();
            return false;
        }
        if (exiting || settings.CloseAction == "exit") { if (!quitting) await FinishRecordingAsync(); return true; }
        if (settings.CloseAction == "tray" && scanning && !await ConfirmCloseWhileBusyAsync())
            return false;   // user wants to wait; paused mode would otherwise hide while work is running
        return !HideToTray();
    }

    /// <summary>Asks (or uses the remembered answer) whether to move to the tray while recordings are processed. True = move to the tray.</summary>
    async Task<bool> ConfirmCloseWhileBusyAsync()
    {
        if (settings.CloseWhileBusy is "tray" or "stay") return settings.CloseWhileBusy == "tray";
        var (toTray, dontAskAgain) = await view.ConfirmAsync("Jotter", Strings.Get("CloseWhileBusy"), Strings.Get("CloseBusyTray"), Strings.Get("CloseBusyStay"));
        if (dontAskAgain)
        {
            settings.CloseWhileBusy = toTray ? "tray" : "stay";
            try { SaveSettings(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
        }
        return toTray;
    }

    IUiTimer? pruneTimer;

    /// <summary>Optional clean-up of old backups: once now, then daily while the app runs. Does nothing unless the user enabled it.</summary>
    void StartBackupPrune()
    {
        pruneTimer ??= ui.CreateTimer(TimeSpan.FromHours(24));
        pruneTimer.Tick -= PruneTick; pruneTimer.Tick += PruneTick;
        pruneTimer.Start();
        PruneTick(null, EventArgs.Empty);
    }

    IUiTimer? forgetTimer;

    /// <summary>What was measured about recordings that are gone or were changed (waveform, gain, trim) goes with them.</summary>
    void ForgetMeasured()
    {
        forgetTimer?.Stop();
        var folder = settings.Folder;
        if (AudioFolder.IsSet(folder)) _ = Task.Run(() => lab.Store.Prune(folder));
    }

    /// <summary>The same in a moment, once for several changes: a deleted recording may still be brought back, and a run renames one after the other.</summary>
    void ForgetMeasuredSoon()
    {
        if (closed) return;
        if (forgetTimer == null) { forgetTimer = ui.CreateTimer(TimeSpan.FromSeconds(30)); forgetTimer.Tick += (_, _) => ForgetMeasured(); }
        forgetTimer.Stop(); forgetTimer.Start();
    }

    async void PruneTick(object? sender, EventArgs e)
    {
        ForgetMeasured();   // independent of the backup setting
        OldRecordingsDue();
        if (!settings.BackupPrune) return;
        var dir = OriginalBackup.ResolveFolder(settings.BackupFolder, settings.Folder);
        var (audio, value, unit) = (settings.Folder, settings.BackupPruneValue, settings.BackupPruneUnit);
        try
        {
            await Task.Run(() =>
            {
                var keep = stars.CopiesToKeep(audio, lab.History);   // copies of starred notes stay
                if (dir != null) BackupPruner.Prune(dir, audio, value, unit, DateTime.UtcNow, keep: keep);
                // Local versions that lost against a newer one from Google Drive: same period as the backups.
                if (AudioFolder.IsSet(audio)) BackupPruner.Prune(Path.Combine(audio, DriveSync.ReplacedFolder), audio, value, unit, DateTime.UtcNow, transcriptsToo: true, keep: keep);
            });
        }
        catch (Exception ex) { Log.Error("Backup prune failed", ex); }
    }

    /// <summary>The window is on screen for the first time (or starts hidden in the tray): notices, then the first run.</summary>
    public async Task LoadedAsync()
    {
        if (settings.StartInTray && settings.CloseAction != "exit") HideToTray();   // "Start in the tray" option: begin hidden
        StartUpdateChecks();
        UpdateHeader();
        UpdateDrivePoll();
        StartBackupPrune();
        if (!settings.AlphaNoticeShown && !AudioFolder.IsSet(folder)) await WelcomeAsync();
        else if (!settings.AlphaNoticeShown)
        {
            // Alpha: recordings are renamed, normalized (overwritten) and deleted automatically, so ask for a backup once.
            await view.AskAsync(Strings.Get("AlphaNotice"), owned: false);
            settings.AlphaNoticeShown = true;
            try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        }
        if (settings.Drive.Enabled && settings.Drive.ReauthNeeded && !settings.Drive.ReauthNoticed)
        {
            // The stored Google sign-in no longer works (after an update to a new Google client, or it was revoked): ask once for a new one.
            settings.Drive.ReauthNoticed = true;
            try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
            var signIn = await view.AskAsync(Strings.Get("DriveReauthNotice"), Ask.YesNo, owned: false) == Answer.Yes;
            if (Ending) return;
            if (signIn)
            {
                if (!IsVisible) ShowFromTray();   // started in the tray: the settings are a sheet on the window, so show that first
                await OpenSettingsAsync(true);
            }
        }
        if (Ending) return;   // closed while one of the notices was open
        // Fresh install = only a hint; folder set but gone = pick a new one right away.
        {
            if (!AudioFolder.IsSet(folder)) { SetStatus(Strings.Get("FolderNotSet")); return; }   // nothing is touched until the user picks one
            if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); await PickFolderAsync(); return; }
        }
        UpdateWatching();
        _ = RecoverRecordingsAsync();
        await ScanAndProcessAsync();
        await CheckModelUpdatesAsync();
    }

    /// <summary>The window is gone: everything stops.</summary>
    public void Closed()
    {
        CommitDelete(ending: true);
        closed = true; barTimer?.Stop(); drivePoll?.Stop(); syncSoon?.Stop(); StopWatching(); notifyTimer?.Stop(); releaseTimer?.Stop(); pruneTimer?.Stop(); forgetTimer?.Stop(); updateTimer?.Stop();
        DropRecording();
        StopWatchingMicrophones();
        StopPlayback(); ReleaseAudioProbes(); tray?.Dispose();
        runCts?.Cancel();   // a run in progress stops instead of taking the ended helper for a crashed one
        updateCts?.Cancel();
        DisposeModels();
    }

    /// <summary>Lets the user choose the audio folder; the choice is saved and used on the next start.</summary>
    async Task PickFolderAsync()
    {
        if (scanning) { SetStatus(Strings.Get("Busy")); return; }
        var chosen = await view.PickFolderAsync(Directory.Exists(folder) ? folder : null);
        if (chosen == null) return;
        if (!await LeaveEditsAsync()) return;
        CommitDelete();
        settings.Folder = chosen;
        try { SaveSettings(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }   // the folder is used all the same; it is asked for again at the next start
        recordingCount = null;
        StopPlayback();
        SetTranscript(null, "");
        UpdateWatching();
        _ = RecoverRecordingsAsync();
        await ScanAndProcessAsync();
    }
}
