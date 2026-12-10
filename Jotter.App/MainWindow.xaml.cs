using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;
using Microsoft.VisualBasic;
using NAudio.Wave;

namespace Jotter.App;

public partial class MainWindow : Window
{
    readonly Settings settings = Settings.Load(Autostart.IsEnabled);
    WaveOutEvent? player;
    MediaFoundationReader? reader;
    TimeSpan total;      // length of the selected note
    TimeSpan startAt;    // where Play starts (set by seeking while stopped, or where it was stopped)
    System.Windows.Threading.DispatcherTimer? posTimer;
    bool dragging;

    public MainWindow()
    {
        InitializeComponent();
        Strings.Language = settings.UiLanguage;
        ApplyLanguage();
        UpdateTray();
    }

    /// <summary>The folder the app works on: the local working copy of the Drive folder when Google Drive is on, else the chosen audio folder.</summary>
    string folder => settings.Drive.Usable ? settings.Drive.CacheDir : settings.Folder;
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
            if (!HasAudio(shownNote)) { transcriptDirty = false; return; }   // note was deleted or renamed meanwhile
            AtomicFile.WriteAllText(txt, TranscriptBox.Text);
            transcriptDirty = false;
            Log.Info("Transcript edited and saved: " + shownNote);
        }
        catch (Exception ex) { Log.Error("Saving the edited transcript failed", ex); SetStatus(Strings.Get("TranscriptSaveFailed", ex.Message)); }
    }

    string? Selected => NotesList.SelectedItem as string;

    bool HasAudio(string name) =>
        Directory.EnumerateFiles(folder, name + ".*").Any(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()));

    string AudioPath(string name) =>
        Directory.EnumerateFiles(folder, name + ".*").First(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()));

    string status = "";
    string StatusKey = "Ready";

    /// <summary>Applies the current UI language to all static texts.</summary>
    void ApplyLanguage()
    {
        PlayBtn.Content = player == null ? Strings.Get("PlayIcon") : Strings.Get("StopIcon");
        RenameBtn.Content = Strings.Get("RenameIcon");
        RetranscribeBtn.Content = Strings.Get("RetranscribeIcon");
        DeleteBtn.Content = Strings.Get("DeleteIcon");
        ListHeader.Text = Strings.Get("ListHeader");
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
        FitFolder();
        FolderText.ToolTip = settings.Drive.Usable ? settings.Drive.FolderPath + "\n" + folder : folder;
        SettingsBtn.ToolTip = Strings.Get("Settings");
        var count = AudioFolder.IsUsable(folder) ? Directory.EnumerateFiles(folder).Count(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())) : 0;
        CountText.Text = "  ·  " + Strings.Get("NoteCount", count) + "  ·  ";
        StatusText.Text = status.Length > 0 ? status
            : autoPaused && !scanning ? Strings.Get("PausedStatus")
            : Strings.Get("Processing") + " " + Strings.Get(StatusKey);
        UpdateLights();
    }

    bool plannedGpu;   // set when the services are created: the device the local speech model will use
    ProgressKind? activity;   // what the run is doing right now (null: nothing that uses a backend)
    bool gpuFailed, cpuFailed, cloudFailed;   // something failed on that backend during the last run: shown as a red x
    bool transcribeFellBack, textFellBack;   // the online service failed in this run: the local model does that step now

    enum Backend { Cpu, Gpu, Cloud }

    /// <summary>
    /// The backend that does the current step: the online service when it is switched on for that step and has not failed in
    /// this run; otherwise the local model of that step. The speech model follows its own device (it is on the CPU on old or small
    /// cards); the local AI model for titles and corrections always asks for the graphics card when there is one.
    /// </summary>
    Backend? CurrentBackend()
    {
        if (activity is not { } a) return null;
        var api = settings.Api;
        var text = a is ProgressKind.Correcting or ProgressKind.Titling or ProgressKind.LoadingLlm;
        var work = a is ProgressKind.Transcribing or ProgressKind.Correcting or ProgressKind.Titling or ProgressKind.LoadingModel or ProgressKind.LoadingLlm;
        if (!work) return null;
        if (a is not (ProgressKind.LoadingModel or ProgressKind.LoadingLlm) && (text ? api.TextEnabled && !textFellBack : api.TranscribeEnabled && !transcribeFellBack)) return Backend.Cloud;
        return (text ? settings.UseLlm && Gpu != null : LocalOnGpu()) ? Backend.Gpu : Backend.Cpu;
    }

    /// <summary>Marks the backend that was working when something failed.</summary>
    void MarkFailed()
    {
        switch (CurrentBackend())
        {
            case Backend.Cloud: cloudFailed = true; break;
            case Backend.Gpu: gpuFailed = true; break;
            case Backend.Cpu: cpuFailed = true; break;
            default:   // failed outside of a step (e.g. while reading the file): blame the backend of the speech step
                if (settings.Api.TranscribeEnabled && !transcribeFellBack) cloudFailed = true; else if (LocalOnGpu()) gpuFailed = true; else cpuFailed = true;
                break;
        }
        UpdateLights();
    }

    bool LocalOnGpu() => whisperCache is { } w && (w.Loaded ? w.UsingGpu : plannedGpu);

    /// <summary>Green = this backend is doing work right now, red = not in use, red x = something failed on it in the last run.</summary>
    void UpdateLights()
    {
        var current = scanning ? CurrentBackend() : null;
        bool gpu = current == Backend.Gpu, cpu = current == Backend.Cpu, cloud = current == Backend.Cloud;
        void Set(System.Windows.Shapes.Ellipse dot, FrameworkElement x, FrameworkElement host, bool on, bool failed, string name, string key)
        {
            dot.Fill = (System.Windows.Media.Brush)FindResource(on && !failed ? "StatusOn" : "Danger");
            dot.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
            x.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            host.ToolTip = Strings.Get("LightTip", name, Strings.Get(failed ? "LightFailed" : on ? "LightOn" : "LightOff"), Strings.Get(key));
        }
        Set(CpuDot, CpuX, CpuLight, cpu, cpuFailed, "CPU", "LightCpuInfo");
        Set(GpuDot, GpuX, GpuLight, gpu, gpuFailed, "GPU", "LightGpuInfo");
        Set(CloudDot, CloudX, CloudLight, cloud, cloudFailed, Strings.Get("LightCloudName"), "LightCloudInfo");
    }

    void FolderHost_SizeChanged(object sender, SizeChangedEventArgs e) => FitFolder();

    /// <summary>Shows the complete folder path when it fits; otherwise cuts the beginning ("...\parent\folder") as far as needed.</summary>
    void FitFolder()
    {
        if (settings.Drive.Usable) { FolderText.Text = Strings.Get("DriveFolderLabel", settings.Drive.FolderPath); return; }
        if (!AudioFolder.IsSet(folder)) { FolderText.Text = Strings.Get("FolderNone"); return; }
        var parts = folder.TrimEnd('\\', '/').Split('\\', '/');
        double avail = FolderHost.ActualWidth;
        double Width(string t) => new System.Windows.Media.FormattedText(t, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new System.Windows.Media.Typeface(FolderText.FontFamily, FolderText.FontStyle, FolderText.FontWeight, FolderText.FontStretch), FolderText.FontSize,
            System.Windows.Media.Brushes.Black, System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip).Width;
        var text = Strings.Get("FolderLabel", folder);
        for (int keep = parts.Length - 1; avail > 0 && Width(text) > avail && keep >= 1; keep--)
            text = Strings.Get("FolderLabel", "...\\" + string.Join('\\', parts[^keep..]));
        FolderText.Text = text;
    }

    void SetStatus(string text) { status = text; UpdateHeader(); }
    void SetReady() { status = ""; StatusKey = "Ready"; UpdateHeader(); }

    System.Windows.Forms.NotifyIcon? tray;
    bool trayTipShown;
    System.Drawing.Icon? trayIconPlain, trayIconBadge;
    int hiddenProcessed;   // recordings finished while the window was hidden
    System.Windows.Threading.DispatcherTimer? notifyTimer;
    bool exiting;

    /// <summary>Stores the API settings (including the DPAPI-encrypted keys) as soon as the API dialog is confirmed.</summary>
    void SaveApiNow(ApiSettings api)
    {
        settings.Api = api;
        try { settings.Save(); Log.Info("API settings saved: " + settings.Api.KeySummary()); }
        catch (Exception ex) { Log.Error("API settings could not be saved", ex); MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    /// <summary>Stores the Google Drive settings (sign-in token included, DPAPI-encrypted) as soon as the Drive dialog is confirmed.</summary>
    void SaveDriveNow(DriveSettings drive)
    {
        settings.Drive = drive;
        try { settings.Save(); Log.Info($"Google Drive settings saved: enabled={drive.Enabled}, signed in={drive.SignedIn}, folder={drive.FolderPath}"); }
        catch (Exception ex) { Log.Error("Google Drive settings could not be saved", ex); MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        SaveTranscript();   // while the transcript path still points to the current folder
        var dlg = new SettingsWindow(settings, SaveApiNow, SaveDriveNow, ModelsDir, () => ModelManager.InUse(scanning, settings.WhisperModel == "auto" ? WhisperModels.Recommend(Gpu?.VramMb) : settings.WhisperModel, settings.UseLlm)) { Owner = this };
        // The window may delete or replace model files: release the loaded models first (they are loaded again at the next run).
        if (!scanning) DisposeModels();
        if (dlg.ShowDialog() != true) return;
        modelLoadBlocked = false;
        var r = dlg.Result;
        var oldFolder = folder;
        settings.Drive = r.Drive;
        settings.Folder = r.Folder; settings.UiLanguage = r.UiLanguage; settings.SpeechLanguage = r.SpeechLanguage;
        settings.Api = r.Api; settings.Theme = r.Theme; settings.UseLlm = r.UseLlm; settings.CloseAction = r.CloseAction; settings.StartInTray = r.StartInTray;
        settings.BackupOriginals = r.BackupOriginals; settings.BackupFolder = r.BackupFolder;
        settings.BackupPrune = r.BackupPrune; settings.BackupPruneValue = r.BackupPruneValue; settings.BackupPruneUnit = r.BackupPruneUnit;
        settings.WhisperModel = r.WhisperModel; settings.WhisperDevice = r.WhisperDevice; settings.CheckModelUpdates = r.CheckModelUpdates; settings.FallbackMode = r.FallbackMode;
        try { settings.Save(); }
        catch (Exception ex) { Log.Error("Settings could not be saved", ex); MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Strings.Language = settings.UiLanguage;
        PruneTick(null, EventArgs.Empty);   // enabling the option takes effect right away
        Theme.Apply(settings.Theme);
        UpdateTray();
        ApplyLanguage();
        UpdateDrivePoll();
        if (folder != oldFolder) { StopPlayback(); SetTranscript(null, ""); _ = ScanAndProcessAsync(); }
    }

    /// <summary>
    /// The tray icon is always there while the app runs (so it can be found); the settings only decide whether the window
    /// hides into it on minimize/close. Also refreshes the menu texts after a language change.
    /// </summary>
    void UpdateTray()
    {
        try
        {
            tray ??= CreateTray();
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add(Strings.Get("TrayOpen"), null, (_, _) => Dispatcher.Invoke(ShowFromTray));
            menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(Strings.Get("AutoTranscribe"), null, (_, _) => Dispatcher.Invoke(TogglePause)) { Checked = !autoPaused });
            menu.Items.Add(Strings.Get("TrayExit"), null, (_, _) => Dispatcher.Invoke(() => { exiting = true; Close(); }));
            tray.ContextMenuStrip?.Dispose();
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            Log.Info($"Tray: icon visible={tray.Visible}, closeAction={settings.CloseAction}");
        }
        catch (Exception ex)
        {
            Log.Error("Tray icon could not be created", ex);
            tray = null;
        }
    }

    System.Windows.Forms.NotifyIcon CreateTray()
    {
        // Windows Forms NotifyIcon: the most dependable tray icon; the icon is the one embedded in the app.
        System.Drawing.Icon icon;
        try
        {
            using var s = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Jotter.ico"))!.Stream;
            icon = new System.Drawing.Icon(s);
        }
        catch (Exception ex) { Log.Error("Tray icon resource missing, using the default icon", ex); icon = System.Drawing.SystemIcons.Application; }
        trayIconPlain = icon;
        try { trayIconBadge = MakeBadgedIcon(icon); } catch (Exception ex) { Log.Error("Tray badge icon could not be created", ex); }
        var t = new System.Windows.Forms.NotifyIcon { Icon = icon, Text = "Jotter", Visible = true };
        t.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Dispatcher.Invoke(ShowFromTray); };   // single left click opens; right click keeps the menu
        Log.Info($"Tray icon created ({icon.Width}x{icon.Height})");
        return t;
    }

    /// <summary>The tray icon with a small green dot in its lower right corner ("new notes").</summary>
    static System.Drawing.Icon MakeBadgedIcon(System.Drawing.Icon plain)
    {
        var size = System.Windows.Forms.SystemInformation.SmallIconSize;
        using var small = new System.Drawing.Icon(plain, size);
        using var bmp = small.ToBitmap();
        using (var g = System.Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var d = Math.Max(6, size.Width * 5 / 11);
            var r = new System.Drawing.Rectangle(size.Width - d, size.Height - d, d - 1, d - 1);
            using var ring = new System.Drawing.SolidBrush(System.Drawing.Color.White);
            using var dot = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(34, 197, 94));
            g.FillEllipse(ring, r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2);
            g.FillEllipse(dot, r);
        }
        var h = bmp.GetHicon();
        try { using var tmp = System.Drawing.Icon.FromHandle(h); return (System.Drawing.Icon)tmp.Clone(); }
        finally { DestroyIcon(h); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

    bool badgeOn;

    /// <summary>Shows or clears the "new notes" dot on the tray icon.</summary>
    void SetBadge(bool on)
    {
        if (tray == null || trayIconPlain == null || badgeOn == on) return;
        if (on && trayIconBadge == null) return;
        badgeOn = on;
        tray.Icon = on ? trayIconBadge : trayIconPlain;
        tray.Text = on ? Strings.Get("TrayNewNotes") : "Jotter";
        Log.Info("Tray badge " + (on ? "on" : "off"));
    }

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
        StopWatching();
        _ = ScanAndProcessAsync();   // paused mode: catch up on what arrived meanwhile (no-op when nothing is new or a run is active)
    }

    /// <summary>
    /// Hides the window in the tray; the first time a balloon tells the user where it went. Returns false (and leaves the
    /// window alone) if there is no working tray icon, so the window can never vanish without a way back.
    /// </summary>
    bool HideToTray()
    {
        if (tray is not { Visible: true }) { Log.Error("Not hiding the window: there is no tray icon"); return false; }
        Hide();
        StartNotifyCheck();
        if (settings.CloseAction == "background") StartWatching();
        if (!trayTipShown)
        {
            trayTipShown = true;
            tray.ShowBalloonTip(3000, "Jotter", Strings.Get(settings.CloseAction == "background" ? "TrayHintBackground" : "TrayHint"), System.Windows.Forms.ToolTipIcon.Info);
        }
        return true;
    }

    // Background mode: while the window is hidden, watch the audio folder and process new recordings after a short quiet period
    // (recordings are often still being written/synced when they appear).
    FileSystemWatcher? watcher;
    System.Windows.Threading.DispatcherTimer? quietTimer;

    void StartWatching()
    {
        StopWatching();
        if (!AudioFolder.IsUsable(folder)) return;
        quietTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        quietTimer.Tick += (_, _) => { quietTimer!.Stop(); _ = ScanAndProcessAsync(); };
        watcher = new FileSystemWatcher(folder) { EnableRaisingEvents = true, IncludeSubdirectories = false };
        void Changed(object? s, FileSystemEventArgs e) => Dispatcher.BeginInvoke(() => { quietTimer?.Stop(); quietTimer?.Start(); });
        watcher.Created += Changed; watcher.Renamed += Changed; watcher.Changed += Changed;
        Log.Info("Background mode: watching " + folder);
        _ = ScanAndProcessAsync();   // files that arrived before hiding
    }

    void StopWatching()
    {
        if (watcher != null) { watcher.Dispose(); watcher = null; Log.Info("Background mode: stopped watching"); }
        quietTimer?.Stop(); quietTimer = null;
    }

    /// <summary>Closes the app for good (used after an unexpected error), ignoring the tray option.</summary>
    public void ExitNow() { exiting = true; Close(); }

    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveTranscript();
        if (exiting || settings.CloseAction == "exit") return;
        if (settings.CloseAction == "tray" && scanning && MessageBox.Show(this, Strings.Get("CloseWhileBusy"), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        { e.Cancel = true; return; }   // user wants to wait; paused mode would otherwise hide while work is running
        if (HideToTray()) e.Cancel = true;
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
        // Drive: the local working copy is created by the sync. Otherwise: fresh install = only a hint; folder set but gone = pick a new one right away.
        if (!settings.Drive.Usable)
        {
            if (!AudioFolder.IsSet(folder)) { SetStatus(Strings.Get("FolderNotSet")); return; }   // fresh install: no folder yet, nothing is touched until the user picks one in the settings
            if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); await PickFolderAsync(); return; }
        }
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

    void Window_Closed(object? sender, EventArgs e) { drivePoll?.Stop(); StopWatching(); notifyTimer?.Stop(); StopPlayback(); tray?.Dispose(); trayIconBadge?.Dispose(); DisposeModels(); }

    /// <summary>Processes all recordings that are not named yet (runs when the app opens or the folder changes).</summary>
    bool scanningFlag;
    /// <summary>True while a run is in progress. Changing it refreshes the status lights (they show activity only).</summary>
    bool scanning
    {
        get => scanningFlag;
        set
        {
            if (value && !scanningFlag) { gpuFailed = cpuFailed = cloudFailed = false; transcribeFellBack = textFellBack = false; }   // a new run: forget the failures of the last one
            scanningFlag = value;
            if (!value) activity = null;
            UpdateLights();
        }
    }

    async Task ScanAndProcessAsync()
    {
        if (scanning) return; // a run is already in progress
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
        if (!d.Usable) return null;
        try
        {
            StatusKey = "SyncingDrive"; SetStatus("");
            var sync = new DriveSync(new DriveClient(new GoogleAuth(d.EffectiveClientId, d.EffectiveClientSecret, d.RefreshToken)), d.FolderId, d.CacheDir);
            var token = runCts?.Token ?? CancellationToken.None;
            await Task.Run(() => sync.SyncAsync(token));
            RefreshList();
            return null;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex)
        {
            Log.Error("Google Drive sync failed", ex);
            return Strings.Get("DriveSyncFailed", ex.Message);
        }
        finally { StatusKey = "Working"; SetStatus(""); }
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

    void ShowDriveWarning(string text)
    {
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
        if (scanning) { activity = p.Kind; }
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

    static string ModelsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "models");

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

    static readonly GpuInfo? Gpu = GpuInfo.Detect();

    bool cpuNoticeShown;

    void CloudFailed(bool text) => Dispatcher.InvokeAsync(() => { cloudFailed = true; if (text) textFellBack = true; else transcribeFellBack = true; UpdateLights(); });

    Services CreateServices()
    {
        var s = new Services();
        void Warn(string w) { lock (s.Warnings) s.Warnings.Add(w); }
        currentWarn = Warn;
        var modelId = settings.WhisperModel == "auto" ? WhisperModels.Recommend(Gpu?.VramMb) : settings.WhisperModel;
        var autoDevice = settings.WhisperDevice == "auto";
        var device = settings.WhisperDevice switch { "gpu" => WhisperDevice.Gpu, "cpu" => WhisperDevice.Cpu, _ => WhisperDevice.Auto };
        if (device == WhisperDevice.Auto && WhisperModels.PreferCpu(Gpu?.Name, Gpu?.VramMb))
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
                    Dispatcher.InvokeAsync(() => { gpuFailed = true; UpdateLights(); });
                    if (!autoDevice) currentWarn?.Invoke(Strings.Get("GpuFellBack"));   // in "Auto" the fallback is expected
                    settings.WhisperDevice = "cpu"; try { settings.Save(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); }
                    whisperKey = $"{modelId}|{WhisperDevice.Cpu}|{settings.SpeechLanguage}";   // it runs on the CPU now: no reload because of the changed setting
                });
        }
        s.Whisper = whisperCache;
        if (llmCache != null && (!settings.UseLlm || llmCache.Failed)) { llmCache.Dispose(); llmCache = null; }
        if (settings.UseLlm) llmCache ??= new LocalLlm(ModelsDir, Report, AskRepair);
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
        s.Proc = new NoteProcessor(new AudioTools(), transcriber, titles, corrector, Report, OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, settings.Folder));
        return s;
    }

    /// <summary>What the Retry button does for the error currently shown (null: no retry offered).</summary>
    Action? retryAction;

    static ModelLoadException? FindModelLoadFailure(Exception? ex)
    {
        for (; ex != null; ex = ex.InnerException) if (ex is ModelLoadException m) return m;
        return null;
    }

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

    async Task ScanCoreAsync()
    {
        UpdateHeader();
        if (!AudioFolder.IsSet(folder)) { SetStatus(Strings.Get("FolderNotSet")); return; }
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); return; }
        RefreshList();
        var todo = NoteProcessor.FindNew(folder).ToList();
        var transcribeOnly = NoteProcessor.FindUntranscribed(folder).Where(f => !noSpeech.Contains(f)).ToList();   // named recordings without a transcript: transcript only, never renamed
        todo.AddRange(transcribeOnly);
        var retitle = NoteProcessor.FindUnnamedOrphanTranscripts(folder).Where(f => !noSpeech.Contains(f)).ToList();   // transcript-only notes: title and date from the text
        todo.AddRange(retitle);
        Log.Info($"Scan of {folder}: {todo.Count} new recording(s)" + (transcribeOnly.Count > 0 ? $" ({transcribeOnly.Count} named without transcript)" : ""));
        if (todo.Count == 0) { SetReady(); ProgressStrip.Visibility = Visibility.Collapsed; return; }

        var api = settings.Api;
        var firstStart = (!api.TranscribeEnabled && !File.Exists(Path.Combine(ModelsDir, "ggml-" + WhisperModels.Get(settings.WhisperModel == "auto" ? WhisperModels.Recommend(Gpu?.VramMb) : settings.WhisperModel).Type + ".bin")))
                         || (settings.UseLlm && !api.TextEnabled && !File.Exists(Path.Combine(ModelsDir, LocalLlm.ModelFile)));
        ShowStrip(firstStart);
        StatusKey = "Working"; SetStatus("");

        await using var svc = CreateServices();
        int errors = 0; string lastError = "";
        curTotal = todo.Count;
        for (int i = 0; i < todo.Count; i++)
        {
            if (autoPaused) { Log.Info($"Paused: {todo.Count - i} recording(s) left for later"); break; }
            curIndex = i + 1; curFile = Path.GetFileName(todo[i]);
            Report(new ProgressInfo(ProgressKind.Transcribing));
            try
            {
                var path = todo[i]; var token = runCts!.Token;
                if (retitle.Contains(path)) await Task.Run(() => svc.Proc.RetitleTranscriptAsync(path, token));
                else if (transcribeOnly.Contains(path)) await Task.Run(() => svc.Proc.RetranscribeAsync(path, token));
                else { await Task.Run(() => svc.Proc.ProcessAsync(path, token)); if (!IsVisible) { hiddenProcessed++; SetBadge(true); } }
            }
            catch (NoSpeechException) { Log.Info("No speech in " + todo[i] + ": no transcript written"); if (transcribeOnly.Contains(todo[i]) || retitle.Contains(todo[i])) noSpeech.Add(todo[i]); }
            catch (OperationCanceledException) when (autoPaused) { Log.Info("Stopped by the user during " + todo[i]); break; }
            catch (Exception ex)
            {
                errors++; lastError = $"{curFile}: {ex.Message}"; MarkFailed();
                Log.Error("Processing failed for " + todo[i], ex);
                if (FindModelLoadFailure(ex) is { } load)
                {
                    // The same model would fail for every remaining recording: stop here with one error; Retry tries again.
                    lastError = load.Message;
                    modelLoadBlocked = true;
                    Log.Info($"Speech model unavailable: stopping this run, {todo.Count - i - 1} recording(s) left for Retry");
                    break;
                }
            }
            RefreshList();
        }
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
            if (renamedTo != null) { if (editedNotes.Remove(name)) editedNotes.Add(renamedTo); unread.Rename(name, renamedTo); RefreshList(); NotesList.SelectedItem = renamedTo; }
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
            if (newName != name && Selected == name)
            {
                renamedTo = newName;   // selected again below, after the list was refreshed
                SetTranscript(newName, result.Text);
            }
            else if (Selected == name) SetTranscript(name, result.Text);
        }
        catch (OperationCanceledException) when (autoPaused) { Log.Info("Re-transcribe stopped by the user: " + audio); }
        catch (Exception ex)
        {
            errors = 1; lastError = Strings.Get("RetranscribeFailed", ex.Message); MarkFailed();
            Log.Error("Re-transcribe failed for " + audio, ex);
        }
        finally
        {
            scanning = false; runCts?.Dispose(); runCts = null;
            if (renamedTo != null) { unread.Rename(name, renamedTo); RefreshList(); NotesList.SelectedItem = renamedTo; }   // the note has a new name now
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
        if (!AudioFolder.IsUsable(folder)) { if (NotesList.ItemsSource is List<string> { Count: > 0 }) NotesList.ItemsSource = new List<string>(); return; }
        // (the unread state is synced below, once the names are known)
        var names = Directory.EnumerateFiles(folder)
            .Where(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Select(f => Path.GetFileNameWithoutExtension(f)).Concat(NoteProcessor.FindOrphanTranscripts(folder)).OrderByDescending(n => n).ToList();
        var dotsChanged = unread.Sync(folder, names);
        if (sel != null && IsVisible && unread.MarkRead(sel)) dotsChanged = true;   // the note on screen is not "new" any more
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
        NotesList.ItemsSource = names;
        if (sel != null && names.Contains(sel)) NotesList.SelectedItem = sel;
        UpdateHeader();
    }

    void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingDots) return;
        var name = Selected;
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
        var m = System.Text.RegularExpressions.Regex.Match(name, @"^(\d{4}-\d{2}-\d{2}) (\d{2})(\d{2})h(?: \(\d+\))? - (.+)$");
        TitleText.Text = m.Success ? m.Groups[4].Value : name;
        var meta = new List<string>();
        if (m.Success) { meta.Add(m.Groups[1].Value); meta.Add($"{m.Groups[2].Value}{m.Groups[3].Value}h"); }
        total = TimeSpan.Zero;
        if (orphan) { UpdateSeekUi(); MetaText.Text = Strings.Get("TranscriptOnly"); return; }
        try
        {
            using var r = new MediaFoundationReader(AudioPath(name));
            total = r.TotalTime;
            meta.Add(AudioTime.Format(r.TotalTime));
        }
        catch { /* duration is optional */ }
        UpdateSeekUi();
        if (m.Success) meta.Add(Strings.Get("Normalized"));
        MetaText.Text = string.Join(" · ", meta);
    }

    /// <param name="keepPosition">true for the Stop/Pause button: Play continues from there; otherwise the position goes back to 0.</param>
    void StopPlayback(bool keepPosition = false)
    {
        var pos = reader?.CurrentTime ?? TimeSpan.Zero;
        player?.Stop(); player?.Dispose(); player = null;
        reader?.Dispose(); reader = null;
        posTimer?.Stop();
        startAt = keepPosition && pos < total ? pos : TimeSpan.Zero;
        PlayBtn.Content = Strings.Get("PlayIcon");
        UpdateSeekUi();
    }

    void Play_Click(object sender, RoutedEventArgs e)
    {
        if (player != null) { StopPlayback(keepPosition: true); return; }
        if (Selected == null) return;
        try
        {
            reader = new MediaFoundationReader(AudioPath(Selected));
            if (startAt > TimeSpan.Zero && startAt < reader.TotalTime - TimeSpan.FromMilliseconds(200)) reader.CurrentTime = startAt;
            var p = player = new WaveOutEvent();
            p.Init(reader);
            // End of file: back to the start. The event also arrives after Stop/Dispose; then it belongs to an old player and must
            // not reset the position the user stopped at (or stop a newer playback).
            p.PlaybackStopped += (_, _) => Dispatcher.Invoke(() => { if (player == p) StopPlayback(); });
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

    TimeSpan CurrentPosition => reader != null ? reader.CurrentTime : startAt;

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
        if (reader != null) { try { reader.CurrentTime = t; } catch (Exception ex) { Log.Error("Seeking failed", ex); } }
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

    void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        SaveTranscript();
        var old = Selected;
        // Named notes: only the title can be changed. Date, time and counter stay, so the note never looks new to the next scan
        // (it would be transcribed, normalized and renamed again, or even deleted when silent).
        var named = NoteNaming.IsAlreadyNamed(old);
        var input = Interaction.InputBox(Strings.Get(named ? "RenameTitlePrompt" : "RenamePrompt"), Strings.Get("Rename"), named ? NoteNaming.TitleOf(old) : old);
        if (string.IsNullOrWhiteSpace(input)) return;
        var name = old;
        try
        {
            var hasAudio = HasAudio(old);
            var audio = hasAudio ? AudioPath(old) : Path.Combine(folder, old + ".txt");   // transcript-only notes: only the .txt
            name = named
                ? NoteNaming.RenamedFor(old, input, Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).OfType<string>()
                    .Where(n => !string.Equals(n, old, StringComparison.OrdinalIgnoreCase)), File.GetCreationTime(audio), File.GetLastWriteTime(audio))
                : NoteNaming.SanitizeTitle(input);
            if (name == old) return;
            StopPlayback();
            var target = Path.Combine(folder, name + Path.GetExtension(audio));
            var txt = Path.Combine(folder, old + ".txt");
            var txtTarget = Path.Combine(folder, name + ".txt");
            // Only the case changes: Windows reports the target as existing, but it is the same file.
            var sameFile = string.Equals(name, old, StringComparison.OrdinalIgnoreCase);
            // Checked before anything moves, so a taken transcript name cannot leave the note half renamed.
            if (!sameFile && (File.Exists(target) || (File.Exists(txt) && File.Exists(txtTarget)))) { MessageBox.Show(Strings.Get("NameExists")); return; }
            if (hasAudio) { File.Move(audio, target); if (File.Exists(txt)) File.Move(txt, txtTarget); }
            else { if (File.Exists(txtTarget) && !sameFile) { MessageBox.Show(Strings.Get("NameExists")); return; } File.Move(txt, txtTarget); }
            if (editedNotes.Remove(old)) editedNotes.Add(name);   // keep asking before Re-transcribe replaces hand edits
            unread.Rename(old, name);
        }
        catch (Exception ex)
        {
            Log.Error("Renaming failed for " + old, ex);
            MessageBox.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        RefreshList();
        NotesList.SelectedItem = name;
        _ = SyncNowAsync();
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        if (MessageBox.Show(Strings.Get("DeleteConfirm", Selected), Strings.Get("Delete"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        StopPlayback();
        transcriptDirty = false;
        try
        {
            if (HasAudio(Selected)) File.Delete(AudioPath(Selected));
            var txt = Path.Combine(folder, Selected + ".txt");
            if (File.Exists(txt)) File.Delete(txt);
        }
        catch (Exception ex)
        {
            // E.g. the file is open in another program.
            Log.Error("Deleting failed for " + Selected, ex);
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
        StopPlayback();
        SetTranscript(null, "");
        await ScanAndProcessAsync();
    }
}
