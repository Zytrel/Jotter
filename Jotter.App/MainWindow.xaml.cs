using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using RotateTransform = System.Windows.Media.RotateTransform;
using Jotter.Core;
using Jotter.Local;

namespace Jotter.App;

public partial class MainWindow : Window
{
    readonly Settings settings = Settings.Load(PlatformServices.Autostart.IsEnabled);
    IAudioPlayback? playback;   // set while playing
    TimeSpan total;      // length of the selected note
    TimeSpan startAt;    // where Play starts (set by seeking while stopped, or where it was stopped)
    System.Windows.Threading.DispatcherTimer? posTimer;
    bool dragging;

    public MainWindow()
    {
        InitializeComponent();
        NoWhiteFlash.Apply(this);
        Strings.Language = settings.UiLanguage;
        ApplyLanguage();
        UpdateTray();
    }

    /// <summary>The folder the app works on: the chosen audio folder. With Google Drive on, it is also the local copy of the Drive folder.</summary>
    string folder => settings.Folder;
    readonly UnreadTracker unread = new(UnreadTracker.DefaultPath);

    /// <summary>Redraws the list entries (green "new" dots, tooltip language) without touching the selection.</summary>
    void RefreshDots()
    {
        UnreadDot.IsUnread = unread.IsUnread;
        refreshingDots = true;
        try { NotesList.Items.Refresh(); } finally { refreshingDots = false; }
    }
    bool refreshingDots;
    // Transcript editing: the text box is editable; changes are written to the .txt when focus leaves, when another note is chosen, on rename and on exit.
    string? shownNote;        // note whose transcript is in the box
    bool transcriptDirty, settingTranscript;
    readonly HashSet<string> editedNotes = new();   // edited by hand in this session: Re-transcribe asks first

    void SetTranscript(string? note, string text)
    {
        settingTranscript = true; TranscriptBox.Text = text; settingTranscript = false;
        shownNote = note; transcriptDirty = false;
    }

    void Transcript_Changed(object sender, TextChangedEventArgs e) { if (!settingTranscript && shownNote != null) { transcriptDirty = true; editedNotes.Add(shownNote); } }
    void Transcript_LostFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) => SaveTranscript();

    void SaveTranscript()
    {
        if (!transcriptDirty || shownNote == null) return;
        try
        {
            var txt = Path.Combine(folder, shownNote + ".txt");
            // Note deleted or renamed meanwhile: nothing to write to. A transcript-only note has no recording but its .txt exists.
            if (!HasAudio(shownNote) && !File.Exists(txt)) { transcriptDirty = false; return; }
            AtomicFile.WriteAllText(txt, TranscriptBox.Text);
            transcriptDirty = false;
            Log.Info("Transcript edited and saved: " + shownNote);
        }
        catch (Exception ex) { Log.Error("Saving the edited transcript failed", ex); SetStatus(Strings.Get("TranscriptSaveFailed", ex.Message)); }
    }

    string? Selected => NotesList.SelectedItem as string;

    bool HasAudio(string name) => NoteFiles.FindAudio(folder, name) != null;

    string AudioPath(string name) => NoteFiles.FindAudio(folder, name) ?? throw new FileNotFoundException("No recording for " + name);

    string status = "";
    string StatusKey = "Ready";

    /// <summary>Applies the current UI language to all static texts.</summary>
    void ApplyLanguage()
    {
        PlayBtn.Content = playback == null ? Strings.Get("PlayIcon") : Strings.Get("StopIcon");
        RenameBtn.Content = Strings.Get("RenameIcon");
        RetranscribeBtn.Content = Strings.Get("RetranscribeIcon");
        DeleteBtn.Content = Strings.Get("DeleteIcon");
        ListHeader.Text = Strings.Get("ListHeader");
        SearchPlaceholder.Text = Strings.Get("SearchHint");
        SearchBox.ToolTip = Strings.Get("Tip.Search");
        SearchClear.ToolTip = Strings.Get("SearchClear");
        NoMatchText.Text = Strings.Get("SearchNoMatch");
        UpdateHeader();
        UpdatePauseUi();
        NotesList_SelectionChanged(null!, null!);
        RefreshDots();
    }

    /// <summary>Auto-transcribe is switched off (saved setting; off on a fresh install). Manual re-transcribe still works.</summary>
    bool autoPaused => !settings.AutoTranscribe;
    /// <summary>Token of the run in progress (scan or manual re-transcribe); "Stop" cancels it.</summary>
    CancellationTokenSource? runCts;

    void UpdatePauseUi()
    {
        AutoSwitch.Content = Strings.Get("AutoTranscribe");
        AutoSwitch.IsChecked = !autoPaused;
        AutoSwitch.ToolTip = Strings.Get("Tip.PauseAuto");
        UpdateHeader();
        if (tray != null) UpdateTray();   // the tray menu has the same toggle
    }

    void Pause_Click(object sender, RoutedEventArgs e) => TogglePause();

    void TogglePause()
    {
        settings.AutoTranscribe = !settings.AutoTranscribe;
        try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        Log.Info(autoPaused ? "Auto-transcribe switched off by the user" : "Auto-transcribe switched on by the user");
        if (autoPaused && scanning) { StatusKey = "Pausing"; SetStatus(""); runCts?.Cancel(); }   // abort at once; nothing half-done is left behind
        UpdatePauseUi();
        if (!autoPaused) _ = ScanAndProcessAsync();
    }

    /// <summary>Header right side: folder · note count · processing status.</summary>
    void UpdateHeader()
    {
        var driveOn = settings.Drive.Usable;
        if ((DriveCloudHost.Visibility == Visibility.Visible) != driveOn)
        {
            DriveCloudHost.Visibility = driveOn ? Visibility.Visible : Visibility.Collapsed;
            DriveIcons.UpdateLayout();
        }
        bool showError = !driveSyncing && driveError != null;
        DriveCloud.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, showError ? "Danger" : "Muted");
        DriveCloudAlert.Visibility = showError ? Visibility.Visible : Visibility.Collapsed;
        DriveCloudHost.ToolTip = driveSyncing ? Strings.Get("SyncingDrive")
            : driveError == null ? Strings.Get("DriveOn") : Strings.Get("DriveOff", driveError);
        DriveRefresh.ToolTip = Strings.Get(driveOn ? "DriveRefreshNow" : "RefreshNow");
        FitFolder();
        FolderText.ToolTip = settings.Drive.Usable ? folder + "\n" + settings.Drive.FolderPath : folder;
        SettingsBtn.ToolTip = Strings.Get("Settings");
        // The count comes from the last listing of the folder (RefreshList); the header is redrawn far more often than files change.
        var count = AudioFolder.IsUsable(folder) ? recordingCount ??= NoteFiles.CountRecordings(folder) : 0;
        CountText.Text = "  ·  " + Strings.Get("NoteCount", count) + "  ·  ";
        StatusText.Text = status.Length > 0 ? status
            : Strings.Get("Processing") + " " + Strings.Get(autoPaused && !scanning ? "ProcessingOff" : StatusKey);
        UpdateLights();
    }

    bool plannedGpu;   // set when the services are created: the device the local speech model will use
    readonly StatusLights lights = new();

    LightInputs LightState() => new(settings.Api.TranscribeEnabled, settings.Api.TextEnabled, settings.UseLlm, Gpu != null, LocalOnGpu());
    Backend? CurrentBackend() => lights.Current(LightState());
    void MarkFailed() { lights.MarkFailed(LightState()); UpdateLights(); }
    bool LocalOnGpu() => whisperCache is { } w && (w.Loaded ? w.UsingGpu : plannedGpu);

    /// <summary>Green = this backend is doing work right now, transparent = not in use (all dots have an outline in the label color), red x = something failed on it in the last run.</summary>
    void UpdateLights()
    {
        var current = scanning ? CurrentBackend() : null;
        bool gpu = current == Backend.Gpu, cpu = current == Backend.Cpu, cloud = current == Backend.Cloud;
        void Set(System.Windows.Shapes.Ellipse dot, FrameworkElement x, FrameworkElement host, bool on, bool failed, string name, string key)
        {
            dot.Fill = (System.Windows.Media.Brush)FindResource(on && !failed ? "StatusOn" : "StatusIdle");
            dot.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
            x.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            host.ToolTip = Strings.Get("LightTip", name, Strings.Get(failed ? "LightFailed" : on ? "LightOn" : "LightOff"), Strings.Get(key));
        }
        Set(CpuDot, CpuX, CpuLight, cpu, lights.CpuFailed, "CPU", "LightCpuInfo");
        Set(GpuDot, GpuX, GpuLight, gpu, lights.GpuFailed, "GPU", "LightGpuInfo");
        Set(CloudDot, CloudX, CloudLight, cloud, lights.CloudFailed, Strings.Get("LightCloudName"), "LightCloudInfo");
    }

    void FolderHost_SizeChanged(object sender, SizeChangedEventArgs e) => FitFolder();

    /// <summary>Shows the complete folder path when it fits; otherwise cuts the beginning ("...\parent\folder") as far as needed.</summary>
    void FitFolder()
    {
        if (!AudioFolder.IsSet(folder)) { FolderText.Text = Strings.Get("FolderNone"); return; }
        double avail = FolderHost.ActualWidth - DriveIcons.ActualWidth;
        double Width(string t) => new System.Windows.Media.FormattedText(t, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new System.Windows.Media.Typeface(FolderText.FontFamily, FolderText.FontStyle, FolderText.FontWeight, FolderText.FontStretch), FolderText.FontSize,
            System.Windows.Media.Brushes.Black, System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip).Width;
        FolderText.Text = FolderDisplay.Shorten(folder, p => Strings.Get("FolderLabel", p), t => avail <= 0 || Width(t) <= avail);
    }

    int? recordingCount;   // recordings in the folder at the last listing; null: not known yet

    void SetStatus(string text) { status = text; UpdateHeader(); }
    void SetReady() { status = ""; StatusKey = "Ready"; UpdateHeader(); }

    ITray? tray;
    bool trayTipShown;
    int hiddenProcessed;   // recordings finished while the window was hidden
    System.Windows.Threading.DispatcherTimer? notifyTimer;
    bool exiting;

    /// <summary>Stores the Google Drive settings (sign-in token included, DPAPI-encrypted) as soon as the Drive dialog is confirmed.</summary>
    void SaveDriveNow(DriveSettings drive)
    {
        settings.Drive = drive;
        try { settings.Save(); Log.Info($"Google Drive settings saved: enabled={drive.Enabled}, signed in={drive.SignedIn}, folder={drive.FolderPath}"); }
        catch (Exception ex) { Log.Error("Google Drive settings could not be saved", ex); MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings(false);

    /// <summary>The cloud icon: Settings, straight to the Google Drive dialog.</summary>
    void DriveCloud_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => OpenSettings(true);

    void OpenSettings(bool openDrive)
    {
        SaveTranscript();   // while the transcript path still points to the current folder
        var folderBefore = folder;
        var driveBefore = settings.Drive.Usable ? settings.Drive.FolderId : "";   // the Drive dialog saves its settings at once, so the old folder has to be noted before
        var dlg = new SettingsWindow(settings, ModelsDir, () => ModelManager.InUse(scanning, settings.WhisperModel == "auto" ? WhisperModels.Recommend(Gpu?.VramMb) : settings.WhisperModel, settings.UseLlm), update, pre => CheckUpdatesAsync(manual: true, includePrereleases: pre), SaveDriveNow, openDrive) { Owner = this };
        // The window may delete or replace model files: release the loaded models first (they are loaded again at the next run).
        if (!scanning) DisposeModels();
        if (dlg.ShowDialog() != true) return;
        modelLoadBlocked = false;
        var r = dlg.Result;
        var oldFolder = folderBefore;
        settings.Drive = r.Drive;
        var driveChanged = (r.Drive.Usable ? r.Drive.FolderId : "") != driveBefore;   // switched on/off or another Drive folder: sync (import) right away
        var folderChanged = r.Folder != settings.Folder || folder != oldFolder;
        if (folderChanged) recordingCount = null;
        settings.Folder = r.Folder; settings.UiLanguage = r.UiLanguage; settings.SpeechLanguage = r.SpeechLanguage;
        settings.Api = r.Api; settings.Theme = r.Theme; settings.UseLlm = r.UseLlm; settings.CloseAction = r.CloseAction; settings.CloseWhileBusy = r.CloseWhileBusy; settings.ConfirmDelete = r.ConfirmDelete; settings.StartInTray = r.StartInTray;
        settings.BackupOriginals = r.BackupOriginals; settings.BackupFolder = r.BackupFolder;
        settings.BackupPrune = r.BackupPrune; settings.BackupPruneValue = r.BackupPruneValue; settings.BackupPruneUnit = r.BackupPruneUnit;
        settings.WhisperModel = r.WhisperModel; settings.WhisperDevice = r.WhisperDevice; settings.CheckModelUpdates = r.CheckModelUpdates; settings.FallbackMode = r.FallbackMode;
        var channelChanged = settings.UpdatePrereleases != r.UpdatePrereleases;
        settings.CheckForUpdates = r.CheckForUpdates; settings.AutoUpdate = r.AutoUpdate; settings.UpdatePrereleases = r.UpdatePrereleases; settings.UpdatePopup = r.UpdatePopup;
        if (channelChanged) { settings.LastUpdateCheck = DateTime.MinValue; update = null; settings.PendingUpdate = null; }   // another channel: look again
        try { settings.Save(); Log.Info("Settings saved. " + settings.Api.KeySummary()); }
        catch (Exception ex) { Log.Error("Settings could not be saved", ex); MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Strings.Language = settings.UiLanguage;
        PruneTick(null, EventArgs.Empty);   // enabling the option takes effect right away
        Theme.Apply(settings.Theme);
        UpdateTray();
        ApplyLanguage();
        UpdateWatching();
        UpdateDrivePoll();
        _ = UpdateTickAsync();
        if (folderChanged || driveChanged)
        {
            StopPlayback(); SetTranscript(null, "");
            try { RefreshList(); } catch (Exception ex) { Log.Error("Listing the new folder failed", ex); }   // never show the old folder's notes for the new folder
            _ = ScanAndProcessAsync();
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
                tray = PlatformServices.CreateTray();
                tray.Activated += () => Dispatcher.Invoke(ShowFromTray);
            }
            tray.SetMenu(
            [
                new(Strings.Get("TrayOpen"), () => Dispatcher.Invoke(ShowFromTray)),
                new(Strings.Get("AutoTranscribe"), () => Dispatcher.Invoke(TogglePause), Checked: !autoPaused),
                .. update == null ? Array.Empty<TrayMenuItem>() : [new TrayMenuItem(Strings.Get("TrayUpdate", update.Version), () => Dispatcher.Invoke(() => _ = OfferUpdateAsync(update, userAsked: true)))],
                new(Strings.Get("TrayExit"), () => Dispatcher.Invoke(() => { exiting = true; Close(); })),
            ]);
            Log.Info($"Tray: icon visible={tray.IsVisible}, closeAction={settings.CloseAction}");
        }
        catch (Exception ex)
        {
            Log.Error("Tray icon could not be created", ex);
            tray = null;
        }
    }

    /// <summary>Shows or clears the "new notes" dot on the tray icon.</summary>
    void SetBadge(bool on) => tray?.SetBadge(on, on ? Strings.Get("TrayNewNotes") : "Jotter");

    /// <summary>While the window is hidden: look for new recordings every few minutes (also when nothing else runs) and show the dot.</summary>
    void StartNotifyCheck()
    {
        notifyTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        notifyTimer.Tick -= NotifyTick; notifyTimer.Tick += NotifyTick;
        notifyTimer.Start();
        NotifyTick(null, EventArgs.Empty);
    }

    void StopNotifyCheck() { notifyTimer?.Stop(); hiddenProcessed = 0; SetBadge(false); }

    void NotifyTick(object? sender, EventArgs e)
    {
        if (IsVisible) return;
        if (hiddenProcessed > 0) { SetBadge(true); return; }
        if (!AudioFolder.IsUsable(folder)) return;
        var f = folder;
        _ = Task.Run(() => { try { return NoteProcessor.FindNew(f).Any(); } catch { return false; } })
            .ContinueWith(t => Dispatcher.BeginInvoke(() => { if (!IsVisible && t.Result) SetBadge(true); }), TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    public void ShowFromTray()
    {
        StopNotifyCheck();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        UpdateWatching();
        _ = ScanAndProcessAsync();   // paused mode: catch up on what arrived meanwhile (no-op when nothing is new or a run is active)
    }

    /// <summary>
    /// Hides the window in the tray; the first time a balloon tells the user where it went. Returns false (and leaves the
    /// window alone) if there is no working tray icon, so the window can never vanish without a way back.
    /// </summary>
    bool HideToTray()
    {
        if (tray is not { IsVisible: true }) { Log.Error("Not hiding the window: there is no tray icon"); return false; }
        Hide();
        StartNotifyCheck();
        UpdateWatching();
        if (settings.CloseAction == "background") _ = ScanAndProcessAsync();   // files that arrived before hiding
        if (!trayTipShown)
        {
            trayTipShown = true;
            tray.ShowHint("Jotter", Strings.Get(settings.CloseAction == "background" ? "TrayHintBackground" : "TrayHint"));
        }
        return true;
    }

    // The audio folder is watched while the window is shown and, in background mode, while it is hidden. New recordings (made,
    // copied or synced while Jotter runs, also during a run) are processed after a short quiet period, because they are often
    // still being written when they appear.
    FileSystemWatcher? watcher;
    System.Windows.Threading.DispatcherTimer? quietTimer;
    // Safety net while watching: change notifications can be lost (buffer overflow when a sync client drops many files at once,
    // network or virtual drives that report nothing), so the folder is also looked at every few minutes. Cheap: one directory listing.
    System.Windows.Threading.DispatcherTimer? pollTimer;

    /// <summary>Starts, moves or stops the folder watcher to match the window state, the settings and the folder.</summary>
    void UpdateWatching()
    {
        var wanted = AudioFolder.IsUsable(folder) && (IsVisible || settings.CloseAction == "background");
        if (!wanted) { StopWatching(); return; }
        if (watcher?.Path == folder) return;
        StopWatching();
        try
        {
            quietTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            quietTimer.Tick += (_, _) => FolderQuiet();
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false };
            void Changed(object? s, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() => { quietTimer?.Stop(); quietTimer?.Start(); });
            watcher.Created += Changed; watcher.Renamed += Changed; watcher.Changed += Changed;
            // Lost events (buffer overflow) or a folder that went away for a moment (drive reconnected): start watching again and look now.
            watcher.Error += (_, e) => Dispatcher.BeginInvoke(() =>
            {
                Log.Error("Watching the audio folder failed, starting again", e.GetException());
                StopWatching();
                UpdateWatching();
                quietTimer?.Start();
            });
            watcher.EnableRaisingEvents = true;
            pollTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            pollTimer.Tick += (_, _) => { if (quietTimer is { IsEnabled: false }) FolderQuiet(); };   // a pending quiet period does it anyway
            pollTimer.Start();
            Log.Info("Watching " + folder);
        }
        catch (Exception ex) { Log.Error("The audio folder cannot be watched: " + folder, ex); StopWatching(); }
    }

    /// <summary>The folder was quiet for a while after a change: show what is there and process what is new.</summary>
    void FolderQuiet()
    {
        quietTimer?.Stop();
        if (scanning || OwnedWindows.Count > 0) { quietTimer?.Start(); return; }   // not during a run or while a dialog is open: later
        try
        {
            if (!AudioFolder.IsUsable(folder)) return;
            RefreshList();
            if (!autoPaused && NoteProcessor.HasPending(folder, noSpeech, failedFiles)) _ = ScanAndProcessAsync();
        }
        catch (Exception ex) { Log.Error("Looking for new recordings failed", ex); }
    }

    void StopWatching()
    {
        if (watcher != null) { watcher.Dispose(); watcher = null; Log.Info("Stopped watching the audio folder"); }
        quietTimer?.Stop(); quietTimer = null;
        pollTimer?.Stop(); pollTimer = null;
    }

    bool quitting;

    /// <summary>Asked to end from outside (the installer): cancels a run, waits for it to finish cleanly and closes.</summary>
    public async Task QuitAsync()
    {
        if (quitting) return;
        Log.Info("Closing on request (installer)");
        quitting = exiting = true;
        StopWatching();
        runCts?.Cancel();
        for (var i = 0; scanning && i < 200; i++) await Task.Delay(100);
        Close();
        Application.Current.Shutdown();
    }
    /// <summary>Closes the app for good (used after an unexpected error), ignoring the tray option.</summary>
    public void ExitNow() { exiting = true; Close(); }

    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveTranscript();
        if (exiting || settings.CloseAction == "exit") return;
        if (settings.CloseAction == "tray" && scanning && !ConfirmCloseWhileBusy())
        { e.Cancel = true; return; }   // user wants to wait; paused mode would otherwise hide while work is running
        if (HideToTray()) e.Cancel = true;
    }

    /// <summary>Asks (or uses the remembered answer) whether to move to the tray while recordings are processed. True = move to the tray.</summary>
    bool ConfirmCloseWhileBusy()
    {
        if (settings.CloseWhileBusy is "tray" or "stay") return settings.CloseWhileBusy == "tray";
        var dlg = new ConfirmWindow("Jotter", Strings.Get("CloseWhileBusy"), Strings.Get("CloseBusyTray"), Strings.Get("CloseBusyStay")) { Owner = this };
        var toTray = dlg.ShowDialog() == true;
        if (dlg.DontAskAgain)
        {
            settings.CloseWhileBusy = toTray ? "tray" : "stay";
            try { settings.Save(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
        }
        return toTray;
    }

    System.Windows.Threading.DispatcherTimer? pruneTimer;

    /// <summary>Optional clean-up of old backups: once now, then daily while the app runs. Does nothing unless the user enabled it.</summary>
    void StartBackupPrune()
    {
        pruneTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(24) };
        pruneTimer.Tick -= PruneTick; pruneTimer.Tick += PruneTick;
        pruneTimer.Start();
        PruneTick(null, EventArgs.Empty);
    }

    async void PruneTick(object? sender, EventArgs e)
    {
        if (!settings.BackupPrune) return;
        var dir = OriginalBackup.ResolveFolder(settings.BackupFolder, settings.Folder);
        if (dir == null) return;
        var (audio, value, unit) = (settings.Folder, settings.BackupPruneValue, settings.BackupPruneUnit);
        try { await Task.Run(() => BackupPruner.Prune(dir, audio, value, unit, DateTime.UtcNow)); }
        catch (Exception ex) { Log.Error("Backup prune failed", ex); }
    }

    async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (settings.StartInTray && settings.CloseAction != "exit") HideToTray();   // "Start in the tray" option: begin hidden
        StartUpdateChecks();
        UpdateHeader();
        UpdateDrivePoll();
        StartBackupPrune();
        if (!settings.AlphaNoticeShown)
        {
            // Alpha: recordings are renamed, normalized (overwritten) and deleted automatically, so ask for a backup once.
            MessageBox.Show(Strings.Get("AlphaNotice"), "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
            settings.AlphaNoticeShown = true;
            try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        }
        // Fresh install = only a hint; folder set but gone = pick a new one right away.
        {
            if (!AudioFolder.IsSet(folder)) { SetStatus(Strings.Get("FolderNotSet")); return; }   // fresh install: no folder yet, nothing is touched until the user picks one in the settings
            if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); await PickFolderAsync(); return; }
        }
        UpdateWatching();
        await ScanAndProcessAsync();
        await CheckModelUpdatesAsync();
    }

    /// <summary>Once a day: asks the server (HEAD only) whether the chosen models changed and asks before downloading anything.</summary>
    async Task CheckModelUpdatesAsync()
    {
        var want = ModelUpdates.Wanted(settings.CheckModelUpdates, settings.Api.TranscribeEnabled, settings.Api.TextEnabled, settings.UseLlm);
        if ((!want.Whisper && !want.Llm) || scanning || DateTime.Now - settings.LastModelCheck < TimeSpan.FromHours(24)) return;
        settings.LastModelCheck = DateTime.Now;
        try { settings.Save(); } catch { }
        var modelId = settings.WhisperModel == "auto" ? WhisperModels.Recommend(Gpu?.VramMb) : settings.WhisperModel;
        var type = WhisperModels.Get(modelId).Type;
        var candidates = new List<(string Name, string Url, string Path, ProgressKind Kind)>();
        if (want.Whisper) candidates.Add(($"Whisper {modelId}", WhisperTranscriber.ModelUrlBase + $"ggml-{WhisperTranscriber.Slug(type)}.bin", Path.Combine(ModelsDir, $"ggml-{type}.bin"), ProgressKind.DownloadingWhisper));
        if (want.Llm) candidates.Add(("Qwen2.5 3B", LocalLlm.ModelUrl, Path.Combine(ModelsDir, LocalLlm.ModelFile), ProgressKind.DownloadingLlm));
        foreach (var c in candidates)
        {
            var u = await Task.Run(() => ModelUpdates.CheckAsync(c.Name, c.Url, c.Path, CancellationToken.None));
            if (u == null) continue;
            var key = Path.GetFileName(c.Path) + "|" + (u.RemoteTag != "" ? u.RemoteTag : u.RemoteBytes.ToString());
            if (settings.IgnoredModelUpdates.Contains(key)) continue;
            Log.Info($"Model update available: {c.Name} ({u.RemoteBytes} bytes)");
            var answer = MessageBox.Show(this, Strings.Get("ModelUpdateQuestion", c.Name, (u.RemoteBytes / 1_000_000).ToString()), "Jotter", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.No) { settings.IgnoredModelUpdates.Add(key); try { settings.Save(); } catch { } continue; }
            if (answer != MessageBoxResult.Yes) continue;
            if (scanning) return;
            scanning = true; var errors = 0; var last = "";
            try
            {
                curIndex = 1; curTotal = 1; curFile = c.Name; ShowStrip(true); StatusKey = "Working"; SetStatus("");
                await Task.Run(() => ModelUpdates.ApplyAsync(u, c.Kind, Report, CancellationToken.None));
                Log.Info($"Model updated: {c.Name}");
            }
            catch (Exception ex) { errors = 1; last = ex.Message; Log.Error("Model update failed for " + c.Name, ex); }
            finally { scanning = false; }
            FinishStrip(errors, last, new List<string>());
        }
    }

    // ---- Updates ----

    /// <summary>The newer release found by the last check (also kept in the settings, so the hint survives a restart).</summary>
    UpdateInfo? update;
    System.Windows.Threading.DispatcherTimer? updateTimer;
    bool installingUpdate;

    void StartUpdateChecks()
    {
        // A kept offer counts only while it is still newer than this version (the user may have updated by hand).
        var kept = settings.PendingUpdate;
        update = kept != null && IsNewer(kept.Tag) ? kept : null;
        if (update == null && settings.PendingUpdate != null) { settings.PendingUpdate = null; try { settings.Save(); } catch { } }
        UpdateTray();
        updateTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(3) };
        updateTimer.Tick += async (_, _) => await UpdateTickAsync();
        updateTimer.Start();
        _ = UpdateTickAsync();
    }

    static bool IsNewer(string tag) => AppVersion.TryParse(tag) is { } v && AppVersion.TryParse(VersionInfo.Current) is { } me && v.CompareTo(me) > 0;

    /// <summary>The automatic check: only when switched on and a day has passed since the last one.</summary>
    async Task UpdateTickAsync()
    {
        if (!settings.CheckForUpdates || installingUpdate || !UpdateChecker.Due(settings.LastUpdateCheck, DateTime.Now)) { await MaybeAutoUpdateAsync(); return; }
        await CheckUpdatesAsync(manual: false, settings.UpdatePrereleases);
    }

    /// <summary>One request to GitHub. Manual checks (the "Check now" button) ignore the daily limit and never open the popup.</summary>
    async Task<UpdateResult> CheckUpdatesAsync(bool manual, bool includePrereleases)
    {
        var r = await Task.Run(() => UpdateChecker.CheckAsync(VersionInfo.Current, includePrereleases, CancellationToken.None));
        if (r.Error != null) { Log.Info("Update check: " + r.Error); return r; }
        settings.LastUpdateCheck = DateTime.Now;
        var isNew = r.Update != null && r.Update.Tag != update?.Tag;
        update = r.Update;
        settings.PendingUpdate = r.Update;
        try { settings.Save(); } catch { }
        Log.Info(r.Update == null ? "Update check: up to date" : $"Update check: {r.Update.Tag} is available");
        UpdateTray();
        if (!manual && isNew) await AnnounceUpdateAsync(r.Update!);
        return r;
    }

    async Task AnnounceUpdateAsync(UpdateInfo u)
    {
        if (await MaybeAutoUpdateAsync()) return;
        if (!settings.UpdatePopup || settings.DismissedUpdate == u.Tag) return;
        if (!IsVisible) { tray?.ShowHint("Jotter", Strings.Get("TrayUpdateHint", u.Version)); return; }   // hidden in the tray: no popup out of nowhere
        await OfferUpdateAsync(u, userAsked: false);
    }

    /// <summary>With "Install updates automatically" on: installs a found update as soon as nothing is being processed. True when it started.</summary>
    async Task<bool> MaybeAutoUpdateAsync()
    {
        if (update == null || !settings.CheckForUpdates || !settings.AutoUpdate || VersionInfo.IsDebug || scanning || installingUpdate || !UpdateChecker.CanInstall(update)) return false;
        await InstallUpdateAsync(update);
        return installingUpdate;
    }

    async Task OfferUpdateAsync(UpdateInfo u, bool userAsked)
    {
        var canInstall = !VersionInfo.IsDebug && UpdateChecker.CanInstall(u);
        var note = VersionInfo.IsDebug ? Strings.Get("UpdateDebugNote") : canInstall ? null : Strings.Get("UpdateNoInstaller");
        var w = new UpdateWindow(u, canInstall, note) { Owner = IsVisible ? this : null };
        w.ShowDialog();
        if (w.DontShowAgain) { settings.DismissedUpdate = u.Tag; try { settings.Save(); } catch { } }   // no more popup for this version; the hint in the settings and the tray stays
        if (w.Choice == UpdateChoice.OpenPage)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.PageUrl) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Error("Could not open the release page", ex); }
        }
        else if (w.Choice == UpdateChoice.Install) await InstallUpdateAsync(u);
    }

    /// <summary>Downloads and verifies the installer, starts it silently and closes Jotter; the installer starts the new version afterwards.</summary>
    async Task InstallUpdateAsync(UpdateInfo u)
    {
        if (installingUpdate || VersionInfo.IsDebug) return;
        installingUpdate = true;
        try
        {
            SetStatus(Strings.Get("UpdateDownloading", 0));
            var lastPercent = -1;
            var path = await Task.Run(() => UpdateChecker.DownloadAsync(u, Path.Combine(Path.GetTempPath(), "Jotter-update"), (done, total) =>
            {
                var p = total > 0 ? (int)(done * 100 / total) : 0;
                if (p == lastPercent) return;
                lastPercent = p;
                Dispatcher.BeginInvoke(() => SetStatus(Strings.Get("UpdateDownloading", p)));
            }, CancellationToken.None));
            Log.Info("Starting the installer of " + u.Tag);
            UpdateChecker.Installer.Start(path);
            await QuitAsync();
        }
        catch (Exception ex)
        {
            installingUpdate = false;
            Log.Error("Update failed", ex);
            SetReady();
            MessageBox.Show(this, Strings.Get("UpdateFailed", ex.Message), "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void Window_Closed(object? sender, EventArgs e) { drivePoll?.Stop(); StopWatching(); notifyTimer?.Stop(); StopPlayback(); tray?.Dispose(); DisposeModels(); }

    /// <summary>Processes all recordings that are not named yet (runs when the app opens or the folder changes).</summary>
    bool scanningFlag;
    /// <summary>True while a run is in progress. Changing it refreshes the status lights (they show activity only).</summary>
    bool scanning
    {
        get => scanningFlag;
        set
        {
            if (value && !scanningFlag) lights.ResetFailures();   // a new run: forget the failures of the last one
            scanningFlag = value;
            if (!value) lights.Activity = null;
            UpdateLights();
        }
    }

    async Task ScanAndProcessAsync()
    {
        if (scanning || quitting) return; // a run is already in progress
        if (autoPaused) { RefreshList(); UpdateHeader(); return; }
        if (modelLoadBlocked) return;   // the model could not be loaded: no new attempt for every folder change, only after Retry or a settings change
        scanning = true;
        runCts = new CancellationTokenSource();
        string? driveWarning = null;
        try
        {
            driveWarning = await SyncDriveAsync();   // new recordings from Drive first
            try { await ScanCoreAsync(); }
            catch (Exception ex)
            {
                // E.g. the folder vanished during the run: show it like any other failed run instead of crashing or staying on "working".
                Log.Error("Scan failed", ex);
                ShowStrip(false);
                retryAction = () => _ = ScanAndProcessAsync();
                FinishStrip(1, ex.Message, Array.Empty<string>());
            }
            driveWarning ??= await SyncDriveAsync();   // then the results (renamed audio, transcripts, removals) back
        }
        finally { scanning = false; runCts.Dispose(); runCts = null; }
        if (driveWarning != null) ShowDriveWarning(driveWarning);
    }

    // ---- Google Drive ----

    /// <summary>Syncs the local working copy with the Drive folder. Returns a warning text when it failed (local work is never blocked by it), else null. Call only while holding <see cref="scanning"/>.</summary>
    async Task<string?> SyncDriveAsync()
    {
        var d = settings.Drive;
        if (!d.Usable || !AudioFolder.IsUsable(folder)) return null;
        var token = runCts?.Token ?? CancellationToken.None;
        try
        {
            driveSyncing = true;
            DriveCloudPulse.BeginAnimation(OpacityProperty, new DoubleAnimation(0.1, 1, TimeSpan.FromSeconds(1))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            });
            StatusKey = "SyncingDrive"; SetStatus("");
            var api = new DriveClient(new GoogleAuth(d.EffectiveClientId, d.EffectiveClientSecret, d.RefreshToken));
            var sync = new DriveSync(api, d.FolderId, folder);
            await Task.Run(() => sync.SyncAsync(token));
            // Opened-here notes are marked on Drive; notes opened on another device lose their dot here.
            var readElsewhere = await ReadMarks.SyncAsync(api, d.FolderId, unread.Opened, token);
            if (unread.ApplyRead(readElsewhere)) RefreshDots();
            driveError = null;
            RefreshList();
            return null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }   // Stop pressed; an HTTP timeout is also an OperationCanceledException and is a real failure
        catch (Exception ex)
        {
            Log.Error("Google Drive sync failed", ex);
            driveError = ex.Message;   // the warning strip only appears after a manual sync
            return Strings.Get("DriveSyncFailed", ex.Message);
        }
        finally
        {
            driveSyncing = false;
            DriveCloudPulse.BeginAnimation(OpacityProperty, null);
            StatusKey = "Working"; SetStatus("");
        }
    }

    /// <summary>Syncs right after a manual change (rename, delete, re-transcribe) so that Drive follows; skipped while a run is active (that run syncs at its end).</summary>
    async Task SyncNowAsync()
    {
        if (!settings.Drive.Usable || scanning) return;
        scanning = true; runCts = new CancellationTokenSource();
        string? warning;
        try { warning = await SyncDriveAsync(); }
        finally { scanning = false; runCts.Dispose(); runCts = null; SetReady(); }
        if (warning != null) ShowDriveWarning(warning);
    }

    bool driveSyncing;
    string? driveError;        // the last Drive sync failed (offline, signed out, ...): the cloud icon shows it
    bool driveManualSync;      // the user pressed the sync button: a failure is also shown in the strip once

    async void DriveRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (scanning) return;   // a run is active; it syncs at its start and end
        driveManualSync = settings.Drive.Usable;
        const double turnMs = 850;
        var angle = RotateTransform.AngleProperty;
        double start = RefreshRotation.Angle;
        RefreshRotation.BeginAnimation(angle, new DoubleAnimation(start, start + 360, TimeSpan.FromMilliseconds(turnMs))
        {
            RepeatBehavior = RepeatBehavior.Forever
        });
        try { await ScanAndProcessAsync(); }
        finally
        {
            // Finish the turn even when a local refresh completes synchronously.
            double current = RefreshRotation.Angle % 360;
            RefreshRotation.BeginAnimation(angle, new DoubleAnimation(current, 360, TimeSpan.FromMilliseconds(turnMs * (360 - current) / 360))
            {
                FillBehavior = FillBehavior.Stop
            });
        }
    }

    void ShowDriveWarning(string text)
    {
        var manual = driveManualSync; driveManualSync = false;
        if (!manual) return;   // background polls every 2 minutes: the icon shows it, no repeated warning
        if (ProgressStrip.Visibility == Visibility.Visible) return;   // an error of the processing run is shown there already; this one is in the log
        ShowStrip(false);
        FinishStrip(0, "", [text]);
    }

    System.Windows.Threading.DispatcherTimer? drivePoll;

    /// <summary>With Drive on, looks for new recordings in the Drive folder every 2 minutes (window open, or hidden in "keep processing" mode).</summary>
    void UpdateDrivePoll()
    {
        drivePoll?.Stop();
        if (!settings.Drive.Usable) { drivePoll = null; return; }
        drivePoll ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        drivePoll.Tick -= DrivePoll_Tick; drivePoll.Tick += DrivePoll_Tick;
        drivePoll.Start();
    }

    void DrivePoll_Tick(object? sender, EventArgs e)
    {
        if (!IsVisible && settings.CloseAction != "background") return;   // hidden in the tray as "inactive": no processing
        _ = ScanAndProcessAsync();
    }

    int curIndex, curTotal;
    string curFile = "";

    /// <summary>Shows the current phase (and percent) in the progress strip. Safe to call from any thread.</summary>
    readonly PhaseLogFilter phaseLog = new();

    void Report(ProgressInfo p) => Dispatcher.InvokeAsync(() =>
    {
        if (scanning) { lights.Activity = p.Kind; }
        var pct = p.Percent >= 0 ? $"{p.Percent}%" : "…";
        PhaseText.Text = p.Kind switch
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
        Bar.IsIndeterminate = p.Percent < 0;
        if (p.Percent >= 0) Bar.Value = p.Percent;
        if (phaseLog.ShouldLog(p, PhaseText.Text)) Log.Info("Phase: " + PhaseText.Text);
    });

    static string ModelsDir => Settings.ModelsDir;

    /// <summary>Everything a run needs. Local models load lazily; API backends (if enabled) wrap them and fall back to them with a warning.</summary>
    sealed class Services : IAsyncDisposable
    {
        public NoteProcessor Proc = null!;
        public WhisperTranscriber Whisper = null!;
        public LocalLlm? Llm;
        public readonly List<string> Warnings = [];
        // Whisper and the AI model are shared between runs (see CreateServices) and are not disposed with the run.
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // The loaded models live across runs: loading takes seconds (Whisper) to much longer (AI model), so a run reuses them.
    WhisperTranscriber? whisperCache; string? whisperKey;
    LocalLlm? llmCache;
    Action<string>? currentWarn;
    bool modelLoadBlocked;

    void DisposeModels()
    {
        var w = whisperCache; var l = llmCache;
        whisperCache = null; whisperKey = null; llmCache = null;
        try { w?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); } catch (Exception ex) { Log.Error("Releasing the speech model failed", ex); }
        try { l?.Dispose(); } catch (Exception ex) { Log.Error("Releasing the AI model failed", ex); }
    }

    /// <summary>Asks before the local model replaces a failed online backend. Runs on the UI thread.</summary>
    Task<bool> AskFallback(string task, string error)
    {
        var tcs = new TaskCompletionSource<bool>();
        Dispatcher.InvokeAsync(() =>
        {
            Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            var yes = MessageBox.Show(this, Strings.Get("FallbackQuestion", Strings.Get(task == "text" ? "FallbackTaskText" : "FallbackTaskTranscription"), error),
                "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
            tcs.SetResult(yes);
        });
        return tcs.Task;
    }

    /// <summary>Asks whether a damaged/unloadable model file may be deleted and downloaded again. Runs on the UI thread.</summary>
    Task<bool> AskRepair(string path, string reason)
    {
        var tcs = new TaskCompletionSource<bool>();
        Dispatcher.InvokeAsync(() =>
        {
            Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            var yes = MessageBox.Show(this, Strings.Get("RepairQuestion", path, reason), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
            Log.Info($"Repair question for {path}: {(yes ? "yes, delete and download again" : "no")}");
            tcs.SetResult(yes);
        });
        return tcs.Task;
    }

    void OpenLog_Click(object sender, RoutedEventArgs e) => LogOpener.Open();

    void PhaseText_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (LogLink.Visibility == Visibility.Visible) LogOpener.Open();   // error/warning texts open the log when clicked
    }

    static readonly GpuInfo? Gpu = PlatformServices.Gpu.Detect();

    bool cpuNoticeShown;

    void CloudFailed(bool text) => Dispatcher.InvokeAsync(() => { lights.MarkCloudFailed(text); UpdateLights(); });

    Services CreateServices()
    {
        var s = new Services();
        void Warn(string w) { lock (s.Warnings) s.Warnings.Add(w); }
        currentWarn = Warn;
        var modelId = settings.WhisperModel == "auto" ? WhisperModels.Recommend(Gpu?.VramMb) : settings.WhisperModel;
        var autoDevice = settings.WhisperDevice == "auto";
        var device = settings.WhisperDevice switch { "gpu" => WhisperDevice.Gpu, "cpu" => WhisperDevice.Cpu, _ => WhisperDevice.Auto };
        if (device == WhisperDevice.Auto && PlatformServices.GpuBackend.PreferCpu(Gpu))
        {
            device = WhisperDevice.Cpu;   // old or small cards: CPU is the reliable default (the user can still force the GPU in the settings)
            Log.Info("Graphics card is old or has less than 6 GB: using the CPU for transcription (setting 'Graphics card only' overrides this)");
            if (!cpuNoticeShown) { cpuNoticeShown = true; if (settings.WhisperDevice != "auto") Warn(Strings.Get("GpuNotUsable")); }   // in "Auto" a CPU fallback is expected: no warning
        }
        Log.Info($"Whisper model: {modelId} (setting '{settings.WhisperModel}'), device setting: {device}, GPU: {(Gpu == null ? "unknown" : Gpu.Name + ", " + Gpu.VramMb + " MB")}");
        plannedGpu = device != WhisperDevice.Cpu;
        var key = $"{modelId}|{device}|{settings.SpeechLanguage}";
        if (whisperCache != null && (whisperKey != key || whisperCache.Failed))
        {
            Log.Info(whisperKey != key ? "Speech model settings changed: loading the model again" : "The last attempt to load the speech model failed: trying again");
            var old = whisperCache; whisperCache = null;
            _ = old.DisposeAsync();
        }
        if (whisperCache == null)
        {
            whisperKey = key;
            whisperCache = new WhisperTranscriber(ModelsDir, settings.SpeechLanguage, WhisperModels.Get(modelId).Type, Report, AskRepair, device,
                onGpuFailed: _ =>
                {
                    Dispatcher.InvokeAsync(() => { lights.MarkGpuFailed(); UpdateLights(); });
                    if (!autoDevice) currentWarn?.Invoke(Strings.Get("GpuFellBack"));   // in "Auto" the fallback is expected
                    whisperKey = $"{modelId}|{WhisperDevice.Cpu}|{settings.SpeechLanguage}";   // it runs on the CPU now: no reload because of the changed setting
                    // Called on the transcription thread: the settings are changed and saved on the UI thread, which saves them too
                    // (two writers of the same file would collide).
                    Dispatcher.InvokeAsync(() => { settings.WhisperDevice = "cpu"; try { settings.Save(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } });
                },
                gpuBackend: PlatformServices.GpuBackend);
        }
        s.Whisper = whisperCache;
        if (llmCache != null && (!settings.UseLlm || llmCache.Failed)) { llmCache.Dispose(); llmCache = null; }
        if (settings.UseLlm) llmCache ??= new LocalLlm(ModelsDir, Report, AskRepair, PlatformServices.GpuBackend);
        s.Llm = llmCache;
        var api = settings.Api;
        Log.Info(api.TranscribeEnabled ? $"Transcription backend: online ({api.TranscribeProvider}); local {modelId} on {device} is used only as fallback (mode {settings.FallbackMode})" : $"Transcription backend: local {modelId} on {device}");
        var policy = new FallbackPolicy(settings.FallbackMode switch
        {
            "always" => (_, _) => Task.FromResult(true),
            "never" => (_, _) => Task.FromResult(false),
            _ => AskFallback
        });

        ITranscriber transcriber = s.Whisper;
        if (api.TranscribeEnabled)
        {
            try
            {
                var ep = api.ToEndpoint(api.TranscribeProvider, true);
                transcriber = new FallbackTranscriber(ApiTranscriber.Create(ep, settings.SpeechLanguage, report: Report), s.Whisper, w => { CloudFailed(false); Warn(w); }, policy);
            }
            catch (Exception ex) { Log.Error("API transcription is not usable", ex); CloudFailed(false); Warn("API transcription is not usable (" + ex.Message + "). Using local Whisper."); }
        }

        ITitleGenerator localTitles = s.Llm != null ? s.Llm : new HeuristicTitleGenerator();
        ITitleGenerator titles = localTitles;
        ITranscriptCorrector? corrector = s.Llm;
        if (api.TextEnabled)
        {
            var tasks = new TextTasks(new ApiTextClient(api.ToEndpoint(api.TextProvider, false)).AskAsync, new HeuristicTitleGenerator());
            var fb = new FallbackText(tasks, tasks, localTitles, s.Llm, w => { CloudFailed(true); Warn(w); }, policy);
            titles = fb; corrector = fb;
        }
        s.Proc = new NoteProcessor(PlatformServices.CreateAudioTools(), transcriber, titles, corrector, Report, OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, settings.Folder));
        return s;
    }

    /// <summary>What the Retry button does for the error currently shown (null: no retry offered).</summary>
    Action? retryAction;

    void Retry_Click(object sender, RoutedEventArgs e)
    {
        modelLoadBlocked = false;
        var a = retryAction; retryAction = null; RetryBtn.Visibility = Visibility.Collapsed;
        Log.Info("Retry requested by the user");
        a?.Invoke();
    }

    void ShowStrip(bool firstStartHint)
    {
        retryAction = null; RetryBtn.Visibility = Visibility.Collapsed;
        LogLink.Visibility = Visibility.Collapsed; PhaseText.Cursor = null; PhaseText.ToolTip = null;
        HintText.Text = firstStartHint ? Strings.Get("FirstStartHint") : "";
        HintText.Visibility = firstStartHint ? Visibility.Visible : Visibility.Collapsed;
        PhaseText.Foreground = (System.Windows.Media.Brush)FindResource("Text");
        Bar.Visibility = Visibility.Visible; Bar.IsIndeterminate = true; Bar.Value = 0;
        ProgressStrip.Visibility = Visibility.Visible;
    }

    /// <summary>Ends a run: errors and API warnings stay visible instead of silently returning to "ready".</summary>
    void FinishStrip(int errors, string lastError, IReadOnlyList<string> warnings)
    {
        Bar.Visibility = Visibility.Collapsed;
        HintText.Text = ""; HintText.Visibility = Visibility.Collapsed;
        if (errors > 0 || warnings.Count > 0)
        {
            PhaseText.Foreground = System.Windows.Media.Brushes.IndianRed;
            PhaseText.Text = errors > 0 ? Strings.Get("DoneWithErrors", errors, lastError) : Strings.Get("DoneWithWarnings", warnings[^1]);
            LogHyperlink.Inlines.Clear(); LogHyperlink.Inlines.Add(Strings.Get("OpenLogLink"));
            LogLink.Visibility = Visibility.Visible; PhaseText.Cursor = System.Windows.Input.Cursors.Hand;
            if (errors > 0 && retryAction != null) { RetryBtn.Content = Strings.Get("Retry"); RetryBtn.Visibility = Visibility.Visible; }
            PhaseText.ToolTip = Strings.Get("OpenLogLink");
        }
        else ProgressStrip.Visibility = Visibility.Collapsed;
        SetReady();
    }

    readonly NoSpeechMemory noSpeech = new();   // named recordings without speech: not transcribed again on every scan
    readonly NoSpeechMemory failedFiles = new();   // failed files: a folder change alone does not start a run for them

    async Task ScanCoreAsync()
    {
        UpdateHeader();
        if (!AudioFolder.IsSet(folder)) { SetStatus(Strings.Get("FolderNotSet")); return; }
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); return; }
        RefreshList();
        var files = NoteProcessor.ListFiles(folder);   // one listing for all three kinds of work
        var plan = ScanPlan.Build(files, noSpeech);
        var todo = plan.Todo; var transcribeOnly = plan.TranscribeOnly;
        if (todo.Count == 0) { SetReady(); ProgressStrip.Visibility = Visibility.Collapsed; return; }

        var api = settings.Api;
        var firstStart = (!api.TranscribeEnabled && !File.Exists(Path.Combine(ModelsDir, "ggml-" + WhisperModels.Get(settings.WhisperModel == "auto" ? WhisperModels.Recommend(Gpu?.VramMb) : settings.WhisperModel).Type + ".bin")))
                         || (settings.UseLlm && !api.TextEnabled && !File.Exists(Path.Combine(ModelsDir, LocalLlm.ModelFile)));
        ShowStrip(firstStart);
        StatusKey = "Working"; SetStatus("");

        await using var svc = CreateServices();
        curTotal = todo.Count;
        var result = await NoteRunner.RunAsync(plan, svc.Proc, noSpeech, failedFiles, () => autoPaused || quitting, runCts!.Token,
            onStart: (index, total, path) => { curIndex = index; curFile = Path.GetFileName(path); Report(new ProgressInfo(ProgressKind.Transcribing)); },
            onNewProcessed: _ => { if (!IsVisible) { hiddenProcessed++; SetBadge(true); } },
            onError: _ => MarkFailed(),
            afterEach: RefreshList);
        int errors = result.Errors; string lastError = result.LastError;
        if (result.ModelLoadBlocked) modelLoadBlocked = true;
        if (autoPaused) { ProgressStrip.Visibility = Visibility.Collapsed; SetReady(); RefreshList(); return; }
        // Failed recordings keep their old name, so a new scan picks up exactly those (plus anything new).
        if (errors > 0) retryAction = () => _ = ScanAndProcessAsync();
        FinishStrip(errors, lastError, svc.Warnings);
    }

    /// <summary>Creates the transcript of the selected note again, with a new title: the recording and its transcript are renamed to match.</summary>
    void Retranscribe_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        if (editedNotes.Contains(Selected) && MessageBox.Show(this, Strings.Get("EditedRetranscribe"), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        transcriptDirty = false;   // the user agreed to replace the edits
        _ = HasAudio(Selected) ? RetranscribeAsync(Selected) : RetitleOrphanAsync(Selected);
    }

    /// <summary>Transcript-only note: new title (and date) from its text, the .txt is renamed.</summary>
    async Task RetitleOrphanAsync(string name)
    {
        if (scanning) { SetStatus(Strings.Get("Busy")); return; }
        SaveTranscript();
        scanning = true;
        runCts = new CancellationTokenSource();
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
            if (renamedTo != null) { if (editedNotes.Remove(name)) editedNotes.Add(renamedTo); unread.Rename(name, renamedTo); RefreshList(); SelectNote(renamedTo); }
            NotesList_SelectionChanged(null!, null!);
        }
        if (error != "") SetStatus(error);
    }

    async Task RetranscribeAsync(string name)
    {
        if (scanning) { SetStatus(Strings.Get("Busy")); return; }
        scanning = true;
        string audio;
        try { audio = AudioPath(name); } catch { scanning = false; return; }
        runCts = new CancellationTokenSource();
        StopPlayback();
        PlayBtn.IsEnabled = RetranscribeBtn.IsEnabled = RenameBtn.IsEnabled = DeleteBtn.IsEnabled = false;
        curIndex = 1; curTotal = 1; curFile = Path.GetFileName(audio);
        ShowStrip(false); StatusKey = "Working"; SetStatus("");
        int errors = 0; string lastError = ""; var warnings = new List<string>(); string? renamedTo = null;
        try
        {
            await using var svc = CreateServices();
            var token = runCts!.Token;
            var result = await Task.Run(() => svc.Proc.RetranscribeAndRenameAsync(audio, token));
            var newName = Path.GetFileNameWithoutExtension(result.AudioPath);
            editedNotes.Remove(name);
            warnings.AddRange(svc.Warnings);
            if (newName != name) renamedTo = newName;   // also when another note was chosen meanwhile: the read state moves with the note
            if (Selected == name) SetTranscript(renamedTo ?? name, result.Text);
        }
        catch (OperationCanceledException) when (autoPaused || quitting) { Log.Info("Re-transcribe stopped: " + audio); }
        catch (Exception ex)
        {
            errors = 1; lastError = Strings.Get("RetranscribeFailed", ex.Message); MarkFailed();
            Log.Error("Re-transcribe failed for " + audio, ex);
        }
        finally
        {
            scanning = false; runCts?.Dispose(); runCts = null;
            if (renamedTo != null)
            {
                var wasSelected = Selected == name;
                unread.Rename(name, renamedTo); RefreshList();
                if (wasSelected) SelectNote(renamedTo);   // the note has a new name now
            }
            NotesList_SelectionChanged(null!, null!);
        }
        if (autoPaused) { ProgressStrip.Visibility = Visibility.Collapsed; SetReady(); return; }
        if (errors > 0) retryAction = () => _ = RetranscribeAsync(name);
        FinishStrip(errors, lastError, warnings);
        _ = SyncNowAsync();
    }

    void RefreshList()
    {
        var sel = Selected;
        if (!AudioFolder.IsUsable(folder))
        {
            recordingCount = null; allNames = new(); transcriptCache.Clear();
            if (NotesList.ItemsSource is List<string> { Count: > 0 }) NotesList.ItemsSource = new List<string>();
            UpdateNoMatch(0);
            return;
        }
        // (the unread state is synced below, once the names are known)
        var files = NoteProcessor.ListFiles(folder);
        recordingCount = files.Count(NoteFiles.IsAudio);
        allNames = NoteFiles.Names(files);
        var dotsChanged = unread.Sync(folder, allNames);
        if (sel != null && IsVisible && unread.MarkRead(sel)) dotsChanged = true;   // the note on screen is not "new" any more
        var names = Filtered(allNames);
        UpdateNoMatch(names.Count);
        if (NotesList.ItemsSource is List<string> current && current.SequenceEqual(names))
        {
            if (dotsChanged) RefreshDots();
            // Same notes as shown: re-setting the list would stop playback and reload the transcript (caret jumps) after every
            // processed file. Only pick up a transcript that was written meanwhile for the shown note.
            if (sel != null && shownNote == sel && !transcriptDirty)
            {
                var txt = Path.Combine(folder, sel + ".txt");
                var text = File.Exists(txt) ? File.ReadAllText(txt) : "";
                if (text != TranscriptBox.Text) SetTranscript(sel, text);
            }
            UpdateHeader();
            return;
        }
        UnreadDot.IsUnread = unread.IsUnread;
        if (InlineRename.Current != null && !names.Contains(InlineRename.Current)) InlineRename.Current = null;   // the note vanished while its title was edited
        NotesList.ItemsSource = names;
        if (sel != null && names.Contains(sel)) NotesList.SelectedItem = sel;
        UpdateHeader();
        foreach (var gone in transcriptCache.Keys.Where(k => !allNames.Contains(k)).ToList()) transcriptCache.Remove(gone);
    }

    // ---- Search: the list shows only the notes whose name or transcript contains every word typed into the search box ----

    List<string> allNames = new();   // all notes of the folder at the last listing; the list shows Filtered(allNames)
    string[] searchTerms = [];
    System.Windows.Threading.DispatcherTimer? searchTimer;
    // Transcripts read for searching, by note, with the file time they were read at (re-read only when the .txt changed).
    readonly Dictionary<string, (DateTime Written, string Text)> transcriptCache = new();

    List<string> Filtered(List<string> names) =>
        searchTerms.Length == 0 ? names : names.Where(n => NoteSearch.Matches(n, () => SearchText(n), searchTerms)).ToList();

    /// <summary>Transcript text to search in: the text box for the shown note (it may hold unsaved edits), otherwise the .txt.</summary>
    string? SearchText(string name)
    {
        if (name == shownNote) return TranscriptBox.Text;
        try
        {
            var txt = Path.Combine(folder, name + ".txt");
            if (!File.Exists(txt)) return null;
            var written = File.GetLastWriteTimeUtc(txt);
            if (transcriptCache.TryGetValue(name, out var c) && c.Written == written) return c.Text;
            var text = File.ReadAllText(txt);
            transcriptCache[name] = (written, text);
            return text;
        }
        catch (Exception) { return null; }   // locked or being written right now: the name still counts
    }

    void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var empty = SearchBox.Text.Length == 0;
        SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SearchClear.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        // Short pause while typing, so a long list is not filtered (and transcripts read) after every key.
        searchTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(150), System.Windows.Threading.DispatcherPriority.Input,
            (_, _) => ApplySearch(), Dispatcher) { IsEnabled = false };
        searchTimer.Stop();
        if (empty) ApplySearch(); else searchTimer.Start();
    }

    /// <summary>Filters the list by the current search text; the selected note stays selected while it still matches.</summary>
    void ApplySearch()
    {
        searchTimer?.Stop();
        var terms = NoteSearch.Terms(SearchBox.Text);
        if (terms.SequenceEqual(searchTerms) && NotesList.ItemsSource != null) return;
        searchTerms = terms;
        var names = Filtered(allNames);
        UpdateNoMatch(names.Count);
        if (NotesList.ItemsSource is List<string> current && current.SequenceEqual(names)) return;
        var sel = Selected ?? hiddenSelection;
        NotesList.ItemsSource = names;
        // A note the search hid comes back selected once it matches again (e.g. when the search is cleared).
        if (sel != null && names.Contains(sel)) { hiddenSelection = null; NotesList.SelectedItem = sel; }
        else hiddenSelection = sel;
    }
    string? hiddenSelection;   // selected note that the current search hides

    void UpdateNoMatch(int shown) =>
        NoMatchText.Visibility = shown == 0 && searchTerms.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    void ClearSearch()
    {
        if (SearchBox.Text.Length == 0) return;
        SearchBox.Text = "";   // TextChanged filters at once for an empty box
    }

    /// <summary>Selects a note, clearing the search first when the note is not in the filtered list (e.g. renamed to a title that no longer matches).</summary>
    void SelectNote(string name)
    {
        if (searchTerms.Length > 0 && NotesList.ItemsSource is List<string> shown && !shown.Contains(name) && allNames.Contains(name)) ClearSearch();
        NotesList.SelectedItem = name;
    }

    void SearchClear_Click(object sender, RoutedEventArgs e) { ClearSearch(); SearchBox.Focus(); }

    void SearchFrame_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && IsInside(d, SearchClear)) return;
        if (!SearchBox.IsKeyboardFocusWithin) { SearchBox.Focus(); SearchBox.CaretIndex = SearchBox.Text.Length; e.Handled = true; }
    }

    static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d)) if (d == parent) return true;
        return false;
    }

    void SearchBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case System.Windows.Input.Key.Escape:
                e.Handled = true;
                if (SearchBox.Text.Length > 0) ClearSearch(); else NotesList.Focus();
                break;
            case System.Windows.Input.Key.Down:
            case System.Windows.Input.Key.Enter:
                // On to the results: the selected note, or the first one.
                e.Handled = true;
                ApplySearch();
                if (NotesList.Items.Count == 0) break;
                if (NotesList.SelectedIndex < 0) NotesList.SelectedIndex = 0;
                NotesList.UpdateLayout();
                if (NotesList.ItemContainerGenerator.ContainerFromIndex(NotesList.SelectedIndex) is ListBoxItem item) item.Focus(); else NotesList.Focus();
                break;
        }
    }

    void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            e.Handled = true;
            SearchBox.Focus(); SearchBox.SelectAll();
        }
    }

    void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingDots) return;
        var name = Selected;
        if (name != null) hiddenSelection = null;   // another note was chosen during a search: that one stays selected afterwards
        if (name != null && IsVisible && unread.MarkRead(name)) RefreshDots();   // opening a note clears its dot
        SaveTranscript();   // keep edits of the note that was shown before
        StopPlayback();   // position and length belong to the selected note
        var orphan = name != null && !HasAudio(name);   // transcript without a recording: read-only, can only be deleted
        PlayBtn.IsEnabled = name != null && !orphan;
        RetranscribeBtn.IsEnabled = RenameBtn.IsEnabled = name != null;   // for transcript-only notes: title from the text / rename the .txt
        DeleteBtn.IsEnabled = name != null;
        TranscriptBox.IsReadOnly = false;
        if (name == null) { TitleText.Text = MetaText.Text = ""; SetTranscript(null, ""); total = TimeSpan.Zero; UpdateSeekUi(); return; }
        var txt = Path.Combine(folder, name + ".txt");
        SetTranscript(name, File.Exists(txt) ? File.ReadAllText(txt) : "");

        // "2026-12-03 0505h (1) - Title": show the title, then date · time · duration · normalized.
        var parts = NoteNaming.Parts(name);
        TitleText.Text = parts?.Title ?? name;
        var meta = new List<string>();
        if (parts is { } p) { meta.Add(p.Date); meta.Add($"{p.Time}h"); }
        total = TimeSpan.Zero;
        if (orphan) { UpdateSeekUi(); MetaText.Text = Strings.Get("TranscriptOnly"); return; }
        try
        {
            total = PlatformServices.AudioPlayer.Duration(AudioPath(name));
            meta.Add(AudioTime.Format(total));
        }
        catch { /* duration is optional */ }
        UpdateSeekUi();
        if (parts != null) meta.Add(Strings.Get("Normalized"));
        MetaText.Text = string.Join(" · ", meta);
    }

    /// <param name="keepPosition">true for the Stop/Pause button: Play continues from there; otherwise the position goes back to 0.</param>
    void StopPlayback(bool keepPosition = false)
    {
        var pos = playback?.Position ?? TimeSpan.Zero;
        playback?.Stop(); playback?.Dispose(); playback = null;
        posTimer?.Stop();
        startAt = keepPosition && pos < total ? pos : TimeSpan.Zero;
        PlayBtn.Content = Strings.Get("PlayIcon");
        UpdateSeekUi();
    }

    void Play_Click(object sender, RoutedEventArgs e)
    {
        if (playback != null) { StopPlayback(keepPosition: true); return; }
        if (Selected == null) return;
        try
        {
            var p = playback = PlatformServices.AudioPlayer.Open(AudioPath(Selected));
            if (startAt > TimeSpan.Zero && startAt < p.Duration - TimeSpan.FromMilliseconds(200)) p.Position = startAt;
            // End of file: back to the start. The event also arrives after Stop/Dispose; then it belongs to an old playback and must
            // not reset the position the user stopped at (or stop a newer playback).
            p.Stopped += () => Dispatcher.Invoke(() => { if (playback == p) StopPlayback(); });
            p.Play();
        }
        catch (Exception ex)
        {
            Log.Error("Playback failed for " + Selected, ex);
            StopPlayback();
            MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        PlayBtn.Content = Strings.Get("StopIcon");
        posTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        posTimer.Tick -= PosTimer_Tick; posTimer.Tick += PosTimer_Tick; posTimer.Start();
        UpdateSeekUi();
    }

    void PosTimer_Tick(object? sender, EventArgs e) { if (!dragging) UpdateSeekUi(); }

    TimeSpan CurrentPosition => playback?.Position ?? startAt;

    /// <summary>Refreshes elapsed time, total length and the bar (fill and thumb).</summary>
    void UpdateSeekUi(TimeSpan? overridePos = null)
    {
        var pos = overridePos ?? CurrentPosition;
        var has = total > TimeSpan.Zero;
        SeekRow.IsEnabled = has; SeekRow.Opacity = has ? 1 : 0.4;
        PosText.Text = AudioTime.Format(has ? pos : TimeSpan.Zero);
        TotalText.Text = AudioTime.Format(total);
        var w = SeekBar.ActualWidth;
        var x = AudioTime.Fraction(pos, total) * w;
        SeekFill.Width = Math.Max(0, x);
        SeekThumb.Margin = new Thickness(Math.Clamp(x - SeekThumb.Width / 2, 0, Math.Max(0, w - SeekThumb.Width)), 0, 0, 0);
    }

    void SeekBar_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSeekUi();

    /// <summary>Jumps to the clicked place; works while playing and while stopped (Play then starts there).</summary>
    void SeekTo(TimeSpan t)
    {
        if (total <= TimeSpan.Zero) return;
        if (playback != null) { try { playback.Position = t; } catch (Exception ex) { Log.Error("Seeking failed", ex); } }
        else startAt = t;
        UpdateSeekUi(t);
    }

    void SeekBar_Down(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (total <= TimeSpan.Zero) return;
        dragging = true; SeekBar.CaptureMouse();
        UpdateSeekUi(AudioTime.FromBar(e.GetPosition(SeekBar).X, SeekBar.ActualWidth, total));   // preview while dragging
        e.Handled = true;
    }

    void SeekBar_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (dragging) UpdateSeekUi(AudioTime.FromBar(e.GetPosition(SeekBar).X, SeekBar.ActualWidth, total));
    }

    void SeekBar_Up(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!dragging) return;
        dragging = false; SeekBar.ReleaseMouseCapture();
        SeekTo(AudioTime.FromBar(e.GetPosition(SeekBar).X, SeekBar.ActualWidth, total));
    }

    /// <summary>Rename button / F2 / double-click: the title in the list turns into a text box (date and time stay fixed).</summary>
    void Rename_Click(object sender, RoutedEventArgs e) => BeginRename();

    void BeginRename()
    {
        if (Selected == null || InlineRename.Current != null) return;
        SaveTranscript();
        InlineRename.Current = Selected;
        RefreshRenameRow();
    }

    void RefreshRenameRow()
    {
        refreshingDots = true;   // rebuilding the rows must not count as a new selection
        try { NotesList.Items.Refresh(); } finally { refreshingDots = false; }
    }

    void TitleEdit_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox box || box.DataContext is not string name || name != InlineRename.Current) return;
        // Named notes: only the title is edited (see NoteFiles.RenameTarget). Others: the whole name.
        box.Text = NoteNaming.IsAlreadyNamed(name) ? NoteNaming.TitleOf(name) : name;
        Dispatcher.BeginInvoke(new Action(() => { box.Focus(); box.SelectAll(); }), System.Windows.Threading.DispatcherPriority.Input);
    }

    void TitleEdit_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; CommitRename(box.Text); }
        else if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; EndRename(); }
    }

    void TitleEdit_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box && InlineRename.Current != null) CommitRename(box.Text);
    }

    void NotesList_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F2 && InlineRename.Current == null) { e.Handled = true; BeginRename(); }
    }

    void NotesList_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (InlineRename.Current != null || e.OriginalSource is not DependencyObject d) return;
        for (; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (d is ListBoxItem) { e.Handled = true; BeginRename(); return; }
    }

    void EndRename()
    {
        InlineRename.Current = null;
        RefreshRenameRow();
        NotesList.Focus();
    }

    void CommitRename(string input)
    {
        var old = InlineRename.Current;
        if (old == null) return;
        InlineRename.Current = null;   // first: the refresh below removes the box and its focus-lost event must not commit again
        var name = old;
        if (!string.IsNullOrWhiteSpace(input))
        {
            try
            {
                var target = NoteFiles.RenameTarget(folder, old, input);
                if (target != old)
                {
                    StopPlayback();
                    if (!NoteFiles.Rename(folder, old, target)) MessageBox.Show(this, Strings.Get("NameExists"));
                    else
                    {
                        name = target;
                        if (editedNotes.Remove(old)) editedNotes.Add(name);   // keep asking before Re-transcribe replaces hand edits
                        unread.Rename(old, name);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Renaming failed for " + old, ex);
                MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        RefreshList();
        RefreshRenameRow();
        SelectNote(name);
        _ = SyncNowAsync();
        NotesList.Focus();
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        var name = Selected;   // kept: the list can be refreshed while the question is open
        if (name == null) return;
        if (settings.ConfirmDelete)
        {
            var dlg = new ConfirmWindow(Strings.Get("Delete"), Strings.Get("DeleteConfirm", name), Strings.Get("DeleteYes"), Strings.Get("Cancel")) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            if (dlg.DontAskAgain)   // only a confirmed delete is remembered; "Cancel" never turns deleting into a no-op
            {
                settings.ConfirmDelete = false;
                try { settings.Save(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
            }
        }
        StopPlayback();
        try
        {
            NoteFiles.Delete(folder, name);
            if (shownNote == name) transcriptDirty = false;   // only now: if deleting fails, the edits are still saved
        }
        catch (Exception ex)
        {
            // E.g. the file is open in another program.
            Log.Error("Deleting failed for " + name, ex);
            MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        RefreshList();
        _ = SyncNowAsync();
    }


    /// <summary>Lets the user choose the audio folder; the choice is saved and used on the next start.</summary>
    async Task PickFolderAsync()
    {
        if (scanning) { SetStatus(Strings.Get("Busy")); return; }
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(folder) ? folder : null };
        if (dlg.ShowDialog() != true) return;
        SaveTranscript();   // before the folder changes, so edits go to the right file
        settings.Folder = dlg.FolderName; settings.Save();
        recordingCount = null;
        StopPlayback();
        SetTranscript(null, "");
        UpdateWatching();
        await ScanAndProcessAsync();
    }
}
