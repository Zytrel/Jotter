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
        ApplyListWidth(settings.ListWidth);
        SizeChanged += (_, _) => { ListColumn.MaxWidth = MaxListWidth(); if (ListColumn.ActualWidth > MaxListWidth()) ApplyListWidth(MaxListWidth()); };
        NoWhiteFlash.Apply(this);
        IsVisibleChanged += (_, _) => UpdateAnimations();
        StateChanged += (_, _) => UpdateAnimations();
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
        NoteRow.IsUnread = unread.IsUnread;
        NoteRow.IsStarred = IsStarred;
        RefreshRows();
        UpdateListHeader();
    }
    bool refreshingDots;

    /// <summary>Starred notes: protected from deleting; shared through Drive.</summary>
    readonly Stars stars = new();

    bool IsStarred(string name)
    {
        try { return stars.IsStarred(name); }
        catch (Exception ex) { Log.Error("Reading the stars failed", ex); return false; }   // deleting reads them again and fails there
    }

    void Star_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: string name }) return;
        try { stars.Set(name, !stars.IsStarred(name)); }
        catch (Exception ex)
        {
            Log.Error("Saving the star failed for " + name, ex);
            JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        RefreshRows();
        SyncSoon();
    }
    // Transcript and title editing, as in the Android app: an edit is written only by its "Save changes" button (Ctrl+S; Enter in the title).
    // Leaving the note with edits that were not saved asks first (another note, closing, Re-transcribe, Delete, the settings).
    string? shownNote;        // note whose transcript is in the box
    bool transcriptDirty, settingTranscript;
    readonly HashSet<string> editedNotes = new();   // edited by hand in this session: Re-transcribe asks first

    string? unreadableNote;   // the open note, while its transcript could not be read (see NotesList_SelectionChanged)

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

    void SetTranscript(string? note, string text)
    {
        settingTranscript = true; TranscriptBox.Text = text; settingTranscript = false;
        shownNote = note; transcriptDirty = false;
        UpdateSaveButtons();
    }

    void Transcript_Changed(object sender, TextChangedEventArgs e) { if (!settingTranscript && shownNote != null) { transcriptDirty = true; UpdateSaveButtons(); } }
    void TranscriptSave_Click(object sender, RoutedEventArgs e) => SaveTranscript();

    /// <summary>The title box holds another title than the note has. An emptied box does not count: a note cannot lose its title.</summary>
    bool TitleDirty => titleNote != null && TitleBox.Text.Trim() is { Length: > 0 } typed && typed != TitleFor(titleNote);

    /// <summary>Title or transcript hold edits that were not saved.</summary>
    bool EditsPending => transcriptDirty || TitleDirty;

    /// <summary>Each "Save changes" button is there only while its box holds an edit that was not saved.</summary>
    void UpdateSaveButtons()
    {
        TranscriptSaveBtn.Visibility = transcriptDirty ? Visibility.Visible : Visibility.Collapsed;
        var title = TitleDirty ? Visibility.Visible : Visibility.Collapsed;
        if (TitleSaveBtn.Visibility == title) return;
        TitleSaveBtn.Visibility = title;
        FitTitle();
    }

    /// <summary>The button stands right behind the title: the title box is as wide as its text and leaves the button its room.</summary>
    void FitTitle()
    {
        var room = 0.0;
        if (TitleSaveBtn.Visibility == Visibility.Visible)
        {
            TitleSaveBtn.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            room = TitleSaveBtn.DesiredSize.Width;
        }
        TitleBox.MaxWidth = Math.Max(120, TitleRow.ActualWidth - room);
    }

    void TitleRow_SizeChanged(object sender, SizeChangedEventArgs e) => FitTitle();

    /// <summary>
    /// Before the open note is left or replaced: asks whether edits that were not saved may go. True when there are none
    /// or the user gave them up (the boxes then show the saved state again); false to stay and keep editing.
    /// </summary>
    bool LeaveEdits()
    {
        if (!EditsPending) return true;
        var question = transcriptDirty && TitleDirty ? "DiscardEdits" : transcriptDirty ? "DiscardTranscript" : "DiscardTitle";
        if (!JotterMessage.ConfirmDiscard(this, Strings.Get(question)))
        {
            if (transcriptDirty) TranscriptBox.Focus(); else TitleBox.Focus();
            return false;
        }
        if (titleNote != null) TitleBox.Text = TitleFor(titleNote);
        if (transcriptDirty && shownNote != null) SetTranscript(shownNote, ReadTranscript(shownNote) ?? "");
        return true;
    }

    /// <summary>What made each transcript (info window); shared through Drive.</summary>
    readonly TranscriptSources sources = new();
    /// <summary>Notes the local model transcribed while the online service was away; they are done again when it is back.</summary>
    readonly CloudRedoQueue redo = new();

    /// <summary>The key of a transcript file as it is now; null when there is none.</summary>
    static string? SourceKey(string txt)
    {
        try { return File.Exists(txt) ? TranscriptSource.Key(Path.GetFileNameWithoutExtension(txt), TranscriptSources.Md5Of(txt)) : null; }
        catch (IOException) { return null; }
    }

    bool SaveTranscript()
    {
        if (!transcriptDirty || shownNote == null) return true;
        try
        {
            var txt = Path.Combine(folder, shownNote + ".txt");
            // Note deleted or renamed meanwhile: nothing to write to. A transcript-only note has no recording but its .txt exists.
            if (!File.Exists(txt) && !HasAudio(shownNote)) throw new FileNotFoundException(txt);
            var before = SourceKey(txt);
            AtomicFile.WriteAllText(txt, TranscriptBox.Text);
            if (before != null && SourceKey(txt) is { } after) sources.Move(before, after);
            transcriptDirty = false;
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

    string? Selected => NotesList.SelectedItem as string;

    bool HasAudio(string name) => NoteFiles.FindAudio(folder, name) != null;

    string AudioPath(string name) => NoteFiles.FindAudio(folder, name) ?? throw new FileNotFoundException("No recording for " + name);

    string status = "";
    string StatusKey = "Ready";

    /// <summary>Applies the current UI language to all static texts.</summary>
    void ApplyLanguage()
    {
        UpdatePlayButton();
        RetranscribeText.Text = Strings.Get("Retranscribe");
        TranscriptSaveBtn.Content = TitleSaveBtn.Content = Strings.Get("SaveChanges");
        RestoreAudio.ToolTip = Strings.Get("RestoreAudio");
        System.Windows.Automation.AutomationProperties.SetName(RestoreAudio, Strings.Get("RestoreAudio"));
        DeleteBtn.ToolTip = Strings.Get("Delete");
        System.Windows.Automation.AutomationProperties.SetName(DeleteBtn, Strings.Get("Delete"));
        BackBtn.ToolTip = Strings.Get("Back5"); ForwardBtn.ToolTip = Strings.Get("Forward5");
        SpeedBtn.ToolTip = Strings.Get("PlaybackSpeed");
        System.Windows.Automation.AutomationProperties.SetName(SpeedBtn, Strings.Get("PlaybackSpeed"));
        UpdateSpeedButton();
        InfoBtn.ToolTip = Strings.Get("NoteInfo");
        System.Windows.Automation.AutomationProperties.SetName(InfoBtn, Strings.Get("NoteInfo"));
        ListHeader.Text = Strings.Get("ListTitle").ToUpper(System.Globalization.CultureInfo.CurrentUICulture);
        SearchHint.Text = Strings.Get("SearchHint");
        System.Windows.Automation.AutomationProperties.SetName(SearchBox, Strings.Get("SearchHint"));
        System.Windows.Automation.AutomationProperties.SetName(TitleBox, Strings.Get("NoteTitle"));
        System.Windows.Automation.AutomationProperties.SetName(TranscriptBox, Strings.Get("Transcript"));
        NoResults.Text = Strings.Get("NoNotesFound");
        EmptyText.Text = Strings.Get("NoNoteSelected");
        UpdateThemeButton();
        UpdateHeader();
        UpdatePauseUi();
        NotesList_SelectionChanged(null!, null!);
        RebuildRows();
    }

    /// <summary>Auto-transcribe is switched off (saved setting; off on a fresh install). Manual re-transcribe still works.</summary>
    bool autoPaused => !settings.AutoTranscribe;
    /// <summary>Token of the run in progress (scan or manual re-transcribe); switching Auto-transcribe off or "Cancel" cancels it.</summary>
    CancellationTokenSource? runCts;

    // ---- "Cancel" in the progress strip ----
    CancellationTokenSource? updateCts;   // the download of a model update, which is no processing run
    bool cancelRequested;   // "Cancel" was clicked; stays set until the strip is used again
    /// <summary>
    /// Recordings that were waiting when the user cancelled: they do not start again by themselves. "Re-transcribe", the
    /// Auto-transcribe switch or the next start take them up again; recordings that arrive later are processed as usual.
    /// </summary>
    NoSpeechMemory cancelledFiles = new();
    bool manualRun;         // the run in progress was started by "Re-transcribe"
    ProgressKind stripPhase;

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if ((updateCts ?? runCts) is not { } cts || cancelRequested) return;
        cancelRequested = true;
        // A cancelled download must not start again for the recordings that wait for that model. (A cancelled run over the
        // folder notes its own recordings.)
        if (manualRun && stripPhase is ProgressKind.DownloadingWhisper or ProgressKind.DownloadingLlm) SkipWaiting();
        Log.Info("Cancelled by the user: " + PhaseText.Text);
        CancelBtn.IsEnabled = false;   // the model helper can take a few seconds to stop
        PhaseText.Text = Strings.Get("Cancelling");
        Bar.IsIndeterminate = true; HintText.Visibility = Visibility.Collapsed;
        cts.Cancel();
    }

    void SkipWaiting()
    {
        try { foreach (var f in ScanPlan.Build(NoteProcessor.ListFiles(folder), noSpeech).Todo) cancelledFiles.Add(f); }
        catch (Exception ex) { Log.Error("Looking for waiting recordings failed", ex); }
    }

    void CloseStrip()
    {
        CancelBtn.Visibility = Visibility.Collapsed;
        ProgressStrip.Visibility = Visibility.Collapsed;
    }

    void UpdatePauseUi()
    {
        AutoSwitch.Content = Strings.Get("AutoTranscribe");
        AutoSwitch.IsChecked = !autoPaused;
        UpdateHeader();
        if (tray != null) UpdateTray();   // the tray menu has the same toggle
    }

    void Pause_Click(object sender, RoutedEventArgs e) => TogglePause();

    // ---- Width of the note list: the divider moves it, the search box above follows it ----
    const double MinListWidth = 260;

    /// <summary>The list may take at most about half the window, so the name in the middle of the bar keeps its place.</summary>
    double MaxListWidth() => ActualWidth <= 0 ? 1000 : Math.Max(MinListWidth, ActualWidth / 2 - 60);   // before the first layout there is no window width yet

    void ApplyListWidth(double width)
    {
        width = Math.Clamp(width, MinListWidth, MaxListWidth());
        ListColumn.Width = new GridLength(width);
        ListColumn.MaxWidth = MaxListWidth();
        HeaderListColumn.Width = new GridLength(Math.Max(120, width - 16));   // the bar has 16 px padding; the box ends 16 px before the list does
    }

    /// <summary>While dragging (and when the window is resized) the search box above keeps the width of the list.</summary>
    void ListPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        HeaderListColumn.Width = new GridLength(Math.Max(120, ListPanel.ActualWidth - 16));
        UpdateSearchWidth();
    }

    /// <summary>The search box is as wide as the list (16 px margin on both sides).</summary>
    void UpdateSearchWidth()
    {
        SearchBar.BeginAnimation(WidthProperty, null);
        SearchBar.Width = Math.Max(120, ListPanel.ActualWidth - 32);
    }

    void ListSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        ApplyListWidth(ListColumn.ActualWidth);
        settings.ListWidth = Math.Round(ListColumn.ActualWidth);
        try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
    }

    void TogglePause()
    {
        settings.AutoTranscribe = !settings.AutoTranscribe;
        try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        Log.Info(autoPaused ? "Auto-transcribe switched off by the user" : "Auto-transcribe switched on by the user");
        if (autoPaused && scanning) { StatusKey = "Pausing"; SetStatus(""); runCts?.Cancel(); }   // abort at once; nothing half-done is left behind
        cancelledFiles = new();   // the switch is a fresh start either way
        UpdatePauseUi();
        if (!autoPaused) _ = ScanAndProcessAsync();
    }

    /// <summary>Header right side: folder · note count · processing status.</summary>
    void UpdateHeader()
    {
        var driveExpired = settings.Drive.Enabled && settings.Drive.ReauthNeeded && !settings.Drive.SignedIn;
        var driveOn = settings.Drive.Usable || driveExpired;
        if ((DriveCloudHost.Visibility == Visibility.Visible) != driveOn)
        {
            DriveCloudHost.Visibility = driveOn ? Visibility.Visible : Visibility.Collapsed;
            DriveIcons.UpdateLayout();
        }
        bool showError = driveExpired || (!driveSyncing && driveError != null);
        DriveCloud.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, showError ? "Danger" : "StatusOn");
        DriveCloudAlert.Visibility = showError ? Visibility.Visible : Visibility.Collapsed;
        DriveCloudHost.ToolTip = driveSyncing ? Strings.Get("SyncingDrive")
            : driveExpired ? Strings.Get("DriveExpired") : driveError == null ? Strings.Get("DriveOn") : Strings.Get("DriveOff", driveError);
        DriveRefresh.ToolTip = Strings.Get(driveOn ? "DriveRefreshNow" : "RefreshNow");
        FitFolder();
        FolderText.ToolTip = settings.Drive.Usable ? folder + "\n" + settings.Drive.FolderPath : folder;
        SettingsBtn.ToolTip = Strings.Get("Settings");
        System.Windows.Automation.AutomationProperties.SetName(SettingsBtn, Strings.Get("Settings"));
        // The count comes from the last listing of the folder (RefreshList); the header is redrawn far more often than files change.
        var count = AudioFolder.IsUsable(folder) ? recordingCount ??= NoteFiles.CountRecordings(folder) : 0;
        CountText.Text = count.ToString();
        CountText.ToolTip = Strings.Get("NoteCount", count);
        StatusText.Text = status.Length > 0 ? status
            : Strings.Get("Processing") + " " + Strings.Get(autoPaused && !scanning ? "ProcessingOff" : StatusKey);
        UpdateLights();
    }

    /// <summary>The window can be seen: neither hidden in the tray nor minimized. WPF keeps animating a hidden window, which costs CPU.</summary>
    bool Showing => IsVisible && WindowState != WindowState.Minimized;
    bool Animated => Showing && SystemParameters.ClientAreaAnimation;

    /// <summary>Stops the endless animations while nobody can see them and picks them up again when the window comes back.</summary>
    void UpdateAnimations()
    {
        UpdateLights();
        UpdatePlayPulse();
        FollowPlayback();
    }

    bool plannedGpu;   // set when the services are created: the device the local speech model will use
    static bool SmallCard => Gpu?.VramMb < 6000;   // too small for the speech model and the text model together
    volatile Task? cardFreed;      // a replaced text model letting go of the card
    bool timingsChanged;           // measured text model times wait to be saved with the settings
    volatile bool loadTextAhead;   // set there too: the local text model is on the CPU and has a title to make after each transcript
    readonly StatusLights lights = new();

    LightInputs LightState() => new(settings.Api.TranscribeEnabled, settings.Api.TextEnabled, settings.UseLlm, llmCache is { OnGpu: true }, LocalOnGpu());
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
        void Set(System.Windows.Shapes.Ellipse dot, System.Windows.Shapes.Ellipse glow, FrameworkElement x, FrameworkElement host, bool on, bool ready, bool failed, string name, string key, bool off = false)
        {
            // Switched off for the speech model in the settings ("CPU only" / "GPU only"). The AI model for titles and corrections
            // can still work there (e.g. on the CPU while the speech model has a small card): then the light shows it.
            if (on || failed) off = false;
            host.Opacity = off ? 0.4 : 1;
            if (off) ready = false;
            // Idle (ready or not available) = plain gray dot; working = gold and pulsing. Not available is just fainter.
            if (!ready && !off) host.Opacity = 0.55;
            dot.Visibility = glow.Visibility = failed ? Visibility.Collapsed : Visibility.Visible;
            x.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
            FadeLight(dot, glow, on && !failed);
            host.ToolTip = Strings.Get("LightTip", name, Strings.Get(failed ? "LightFailed" : on ? "LightOn" : ready ? "LightReady" : "LightOff"), Strings.Get(key));
        }
        Set(CpuDot, CpuGlow, CpuX, CpuLight, cpu, true, lights.CpuFailed, "CPU", "LightCpuInfo", off: string.Equals(settings.WhisperDevice, "gpu", StringComparison.OrdinalIgnoreCase));
        Set(GpuDot, GpuGlow, GpuX, GpuLight, gpu, Gpu != null, lights.GpuFailed, "GPU", "LightGpuInfo", off: string.Equals(settings.WhisperDevice, "cpu", StringComparison.OrdinalIgnoreCase));
        Set(CloudDot, CloudGlow, CloudX, CloudLight, cloud, settings.Api.TranscribeEnabled || settings.Api.TextEnabled, lights.CloudFailed, Strings.Get("LightCloudName"), "LightCloudInfo");
    }

    /// <summary>
    /// Fades a light between gray (idle) and gold (working, then pulsing). Every fade starts at the opacity shown at that moment, so
    /// the light does not jump when the work ends in the middle of a pulse. Does nothing while the state stays the same. Without
    /// animations (window not visible, or switched off in Windows) a working light is steady gold.
    /// </summary>
    void FadeLight(UIElement idle, FrameworkElement glow, bool working)
    {
        // The tag holds the fade that made the light gold, or false for a steady gold one; null = idle.
        if ((glow.Tag != null) == working && (!working || glow.Tag is DoubleAnimation == Animated)) return;
        double gold = working ? 1 : 0;
        var time = TimeSpan.FromMilliseconds(400);
        var fade = new DoubleAnimation(gold, time);
        glow.Tag = !working ? null : Animated ? fade : false;
        if (!Animated)
        {
            idle.BeginAnimation(OpacityProperty, null); idle.Opacity = 1 - gold;
            glow.BeginAnimation(OpacityProperty, null); glow.Opacity = gold;
            return;
        }
        // Only the latest fade may start the pulse: the work can end (and start again) while it runs.
        if (working) fade.Completed += (_, _) =>
        {
            if (ReferenceEquals(glow.Tag, fade))
                glow.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(550)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        };
        idle.BeginAnimation(OpacityProperty, new DoubleAnimation(1 - gold, time));
        glow.BeginAnimation(OpacityProperty, fade);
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
        FolderText.Text = FolderDisplay.Shorten(folder, p => p, t => avail <= 0 || Width(t) <= avail);   // the folder symbol in front says what it is
    }

    int? recordingCount;   // recordings in the folder at the last listing; null: not known yet

    void SetStatus(string text) { status = text; UpdateHeader(); }
    void SetReady() { status = ""; StatusKey = "Ready"; UpdateHeader(); }

    ITray? tray;
    bool trayTipShown;
    int hiddenProcessed;   // recordings finished while the window was hidden
    System.Windows.Threading.DispatcherTimer? notifyTimer;
    bool exiting;
    bool closed;
    /// <summary>Jotter is ending or its window is gone ("Exit" in the tray, the installer): after a question or a wait, open nothing and start nothing.</summary>
    bool Ending => closed || exiting;

    /// <summary>Stores the Google Drive settings (sign-in token included, DPAPI-encrypted) as soon as the Drive dialog is confirmed.</summary>
    void SaveDriveNow(DriveSettings drive)
    {
        settings.Drive = drive;
        try { settings.Save(); Log.Info($"Google Drive settings saved: enabled={drive.Enabled}, signed in={drive.SignedIn}, folder={drive.FolderPath}"); }
        catch (Exception ex) { Log.Error("Google Drive settings could not be saved", ex); JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    static readonly System.Windows.Media.Geometry SunShape = System.Windows.Media.Geometry.Parse(
        "M11.2,8 A3.2,3.2 0 1 1 4.8,8 A3.2,3.2 0 1 1 11.2,8 M8,0.8 V2.2 M8,13.8 V15.2 M0.8,8 H2.2 M13.8,8 H15.2 M2.9,2.9 L3.9,3.9 M12.1,12.1 L13.1,13.1 M2.9,13.1 L3.9,12.1 M12.1,3.9 L13.1,2.9");
    static readonly System.Windows.Media.Geometry MoonShape = System.Windows.Media.Geometry.Parse("M13.5,9.6 A6,6 0 0 1 6.4,2.5 A6,6 0 1 0 13.5,9.6 Z");

    /// <summary>The button shows where a click leads: the sun in the dark theme, the moon in the light one.</summary>
    void UpdateThemeButton()
    {
        ThemeIcon.Data = Theme.IsDark ? SunShape : MoonShape;
        ThemeBtn.ToolTip = Strings.Get(Theme.IsDark ? "ThemeLight" : "ThemeDark");
        System.Windows.Automation.AutomationProperties.SetName(ThemeBtn, Strings.Get("Theme"));
    }

    /// <summary>Switches between the light and the dark theme and remembers the choice ("Follow system" is left by this).</summary>
    void Theme_Click(object sender, RoutedEventArgs e)
    {
        settings.Theme = Theme.IsDark ? "light" : "dark";
        try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        Theme.Apply(settings.Theme);
        UpdateThemeButton();
        UpdateLights();
    }

    void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings(false);

    /// <summary>The folder symbol and the path: opens the audio folder in Explorer; without a folder, the dialog to choose one.</summary>
    void Folder_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!AudioFolder.IsSet(folder) || !Directory.Exists(folder)) { _ = PickFolderAsync(); return; }
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Opening the audio folder failed", ex); SetStatus(ex.Message); }
    }

    /// <summary>The cloud icon: Settings, straight to the Google Drive dialog.</summary>
    void DriveCloud_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => OpenSettings(true);

    bool settingsOpen;

    void OpenSettings(bool openDrive)
    {
        if (settingsOpen || Ending) return;   // one sheet only, however the request arrives (automation, a queued click)
        if (!LeaveEdits()) return;   // the settings can change the folder under the open note
        var folderBefore = folder;
        var driveBefore = settings.Drive.Usable ? settings.Drive.FolderId : "";   // the Drive dialog saves its settings at once, so the old folder has to be noted before
        var dlg = new SettingsWindow(settings, ModelsDir, ModelUse, update, channel => CheckUpdatesAsync(manual: true, channel), SaveDriveNow, openDrive).OwnedBy(this);
        // The window may delete or replace model files: release the loaded models first (they are loaded again at the next run).
        if (!scanning) DisposeModels();
        // The settings open as a sheet on the right side of this window; the rest is dimmed meanwhile.
        Scrim.Visibility = Visibility.Visible;
        bool? ok;
        settingsOpen = true;
        try { ok = dlg.ShowDialog(); } finally { settingsOpen = false; Scrim.Visibility = Visibility.Collapsed; }
        if (ok != true) return;
        modelLoadBlocked = false;
        redo.Reset();   // maybe another key or model
        var r = dlg.Result;
        var oldFolder = folderBefore;
        settings.Drive = r.Drive;
        var driveChanged = (r.Drive.Usable ? r.Drive.FolderId : "") != driveBefore;   // switched on/off or another Drive folder: sync (import) right away
        var folderChanged = r.Folder != settings.Folder || folder != oldFolder;
        if (folderChanged) recordingCount = null;
        settings.Folder = r.Folder; settings.UiLanguage = r.UiLanguage; settings.SpeechLanguage = r.SpeechLanguage;
        settings.Api = r.Api; settings.Theme = r.Theme; settings.UseLlm = r.UseLlm; settings.CloseAction = r.CloseAction; settings.CloseWhileBusy = r.CloseWhileBusy; settings.ConfirmDelete = r.ConfirmDelete; settings.NormalizeAudio = r.NormalizeAudio; settings.TrimSilence = r.TrimSilence; settings.StartInTray = r.StartInTray;
        settings.BackupOriginals = r.BackupOriginals; settings.OriginalsInDrive = r.OriginalsInDrive; settings.BackupFolder = r.BackupFolder;
        settings.BackupPrune = r.BackupPrune; settings.BackupPruneValue = r.BackupPruneValue; settings.BackupPruneUnit = r.BackupPruneUnit;
        settings.WhisperModel = r.WhisperModel; if (settings.WhisperDevice != r.WhisperDevice) settings.GpuHangs = 0;
        settings.WhisperDevice = r.WhisperDevice; settings.CheckModelUpdates = r.CheckModelUpdates; settings.FallbackMode = r.FallbackMode;
        var declickChanged = settings.DeclickAudio != r.DeclickAudio;
        settings.DeclickAudio = r.DeclickAudio;
        var channelChanged = settings.UpdateChannel != r.UpdateChannel;
        settings.CheckForUpdates = r.CheckForUpdates; settings.AutoUpdate = r.AutoUpdate; settings.UpdateChannel = r.UpdateChannel; settings.UpdatePopup = r.UpdatePopup;
        if (channelChanged) { settings.LastUpdateCheck = DateTime.MinValue; update = null; settings.PendingUpdate = null; }   // another channel: look again
        try { settings.Save(); Log.Info("Settings saved. " + settings.Api.KeySummary()); }
        catch (Exception ex) { Log.Error("Settings could not be saved", ex); JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Strings.Language = settings.UiLanguage;
        PruneTick(null, EventArgs.Empty);   // enabling the option takes effect right away
        Theme.Apply(settings.Theme);
        UpdateTray();
        ApplyLanguage();
        UpdateWatching();
        UpdateDrivePoll();
        _ = UpdateTickAsync();
        // The offers of the open recording were measured with the old switch (what Normalize and Trim would do changes with it).
        if (declickChanged && !folderChanged && !driveChanged && Selected is { } shown) { peaksNote = null; LoadPeaks(shown); }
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
                .. update == null ? Array.Empty<TrayMenuItem>() : [new TrayMenuItem(Strings.Get("TrayUpdate", update.Version), () => Dispatcher.Invoke(() => _ = OfferUpdateAsync(update)))],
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
        try { RefreshList(); }   // shows what arrived (also notes named by the phone) and lights the dot for new ones
        catch (Exception ex) { Log.Error("Looking for new recordings failed", ex); }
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
        ScheduleModelRelease();
        if (settings.CloseAction == "background") _ = ScanAndProcessAsync();   // files that arrived before hiding
        if (!trayTipShown)
        {
            trayTipShown = true;
            tray.ShowHint("Jotter", Strings.Get(settings.CloseAction == "background" ? "TrayHintBackground" : "TrayHint"));
        }
        return true;
    }

    // The audio folder is watched while the app runs, also while the window is hidden. In "inactive" tray mode new recordings only
    // appear in the list (and light the tray dot); transcribing and audio processing wait until the window is opened. New recordings (made,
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
        var wanted = AudioFolder.IsUsable(folder);   // also while hidden in the tray as "inactive": new recordings are noticed, only the processing waits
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
            if (!autoPaused && ProcessingActive && (NoteProcessor.HasPending(folder, noSpeech, failedFiles, cancelledFiles) || (settings.Api.TranscribeEnabled && redo.IsDue(folder)))) _ = ScanAndProcessAsync();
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
        if (quitting || !SaveTranscript()) return;   // nobody can be asked here: an edited transcript is saved rather than lost
        Log.Info("Closing on request (installer)");
        quitting = exiting = true;
        StopWatching();
        runCts?.Cancel();
        for (var i = 0; scanning && i < 200; i++) await Task.Delay(100);
        Close();
        if (quitting) Application.Current.Shutdown();
    }
    /// <summary>Closes the app for good (used after an unexpected error), ignoring the tray option.</summary>
    public void ExitNow() { exiting = true; Close(); }

    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (ListColumn.ActualWidth > 0 && Math.Abs(settings.ListWidth - ListColumn.ActualWidth) > 1) { settings.ListWidth = Math.Round(ListColumn.ActualWidth); try { settings.Save(); } catch { } }
        if (!LeaveEdits())
        {
            e.Cancel = true;
            exiting = quitting = false;
            UpdateWatching();
            return;
        }
        if (exiting || settings.CloseAction == "exit") return;
        if (settings.CloseAction == "tray" && scanning && !ConfirmCloseWhileBusy())
        { e.Cancel = true; return; }   // user wants to wait; paused mode would otherwise hide while work is running
        if (HideToTray()) e.Cancel = true;
    }

    /// <summary>Asks (or uses the remembered answer) whether to move to the tray while recordings are processed. True = move to the tray.</summary>
    bool ConfirmCloseWhileBusy()
    {
        if (settings.CloseWhileBusy is "tray" or "stay") return settings.CloseWhileBusy == "tray";
        var dlg = new ConfirmWindow("Jotter", Strings.Get("CloseWhileBusy"), Strings.Get("CloseBusyTray"), Strings.Get("CloseBusyStay")).OwnedBy(this);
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
        // What was measured about recordings that are gone (waveform, gain, trim) goes with them; independent of the backup setting.
        var folder = settings.Folder;
        if (AudioFolder.IsSet(folder)) _ = Task.Run(() => AudioTools.Store.Prune(folder));
        if (!settings.BackupPrune) return;
        var dir = OriginalBackup.ResolveFolder(settings.BackupFolder, settings.Folder);
        var (audio, value, unit) = (settings.Folder, settings.BackupPruneValue, settings.BackupPruneUnit);
        try
        {
            await Task.Run(() =>
            {
                var keep = stars.CopiesToKeep(audio, AudioTools.History);   // copies of starred notes stay
                if (dir != null) BackupPruner.Prune(dir, audio, value, unit, DateTime.UtcNow, keep: keep);
                // Local versions that lost against a newer one from Google Drive: same period as the backups.
                if (AudioFolder.IsSet(audio)) BackupPruner.Prune(Path.Combine(audio, DriveSync.ReplacedFolder), audio, value, unit, DateTime.UtcNow, transcriptsToo: true, keep: keep);
            });
        }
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
            JotterMessage.Show(Strings.Get("AlphaNotice"), "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
            settings.AlphaNoticeShown = true;
            try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
        }
        if (settings.Drive.Enabled && settings.Drive.ReauthNeeded && !settings.Drive.ReauthNoticed)
        {
            // The stored Google sign-in no longer works (after an update to a new Google client, or it was revoked): ask once for a new one.
            settings.Drive.ReauthNoticed = true;
            try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }
            var signIn = JotterMessage.Show(Strings.Get("DriveReauthNotice"), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes;
            if (Ending) return;
            if (signIn)
            {
                if (!IsVisible) ShowFromTray();   // started in the tray: the settings are a sheet on the window, so show that first
                OpenSettings(true);
            }
        }
        if (Ending) return;   // closed while one of the notices was open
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
        var modelId = PlannedWhisper().Model;
        var type = WhisperModels.Get(modelId).Type;
        var candidates = new List<(string Name, string Url, string Path, ProgressKind Kind)>();
        if (want.Whisper) candidates.Add(($"Whisper {modelId}", WhisperTranscriber.ModelUrlBase + $"ggml-{WhisperTranscriber.Slug(type)}.bin", Path.Combine(ModelsDir, $"ggml-{type}.bin"), ProgressKind.DownloadingWhisper));
        if (want.Llm) candidates.Add(("Qwen2.5 3B", LocalLlm.ModelUrl, Path.Combine(ModelsDir, LocalLlm.ModelFile), ProgressKind.DownloadingLlm));
        foreach (var c in candidates)
        {
            var u = await Task.Run(() => ModelUpdates.CheckAsync(c.Name, c.Url, c.Path, CancellationToken.None));
            if (Ending) return;
            if (u == null) continue;
            var key = Path.GetFileName(c.Path) + "|" + (u.RemoteTag != "" ? u.RemoteTag : u.RemoteBytes.ToString());
            if (settings.IgnoredModelUpdates.Contains(key)) continue;
            Log.Info($"Model update available: {c.Name} ({u.RemoteBytes} bytes)");
            var answer = JotterMessage.Show(this, Strings.Get("ModelUpdateQuestion", c.Name, (u.RemoteBytes / 1_000_000).ToString()), "Jotter", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (Ending) return;
            if (answer == MessageBoxResult.No) { settings.IgnoredModelUpdates.Add(key); try { settings.Save(); } catch { } continue; }
            if (answer != MessageBoxResult.Yes) continue;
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
        }
    }

    // ---- Updates ----

    /// <summary>The newer release found by the last check (also kept in the settings, so the hint survives a restart).</summary>
    UpdateInfo? update;
    System.Windows.Threading.DispatcherTimer? updateTimer;
    bool installingUpdate;

    void StartUpdateChecks()
    {
        // A kept offer counts only while it is still newer than this version (the user may have updated by hand) and fits the channel.
        var kept = settings.PendingUpdate;
        update = kept != null && IsNewer(kept.Tag) && ReleaseChannels.Offers(settings.UpdateChannel, kept) ? kept : null;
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
        await CheckUpdatesAsync(manual: false, settings.UpdateChannel);
    }

    /// <summary>One request to GitHub. Manual checks (the "Check now" button) ignore the daily limit and never open the popup.</summary>
    async Task<UpdateResult> CheckUpdatesAsync(bool manual, string channel)
    {
        var r = await Task.Run(() => UpdateChecker.CheckAsync(VersionInfo.Current, channel, CancellationToken.None));
        if (r.Error != null) { Log.Info("Update check: " + r.Error); return r; }
        // "Check now" with a channel that is not saved (yet): only show the result, never keep or install it.
        if (channel != settings.UpdateChannel) return r;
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
        if (await MaybeAutoUpdateAsync() || Ending) return;
        if (!settings.UpdatePopup || settings.DismissedUpdate == u.Tag) return;
        if (!IsVisible) { tray?.ShowHint("Jotter", Strings.Get("TrayUpdateHint", u.Version)); return; }   // hidden in the tray: no popup out of nowhere
        await OfferUpdateAsync(u);
    }

    /// <summary>With "Install updates automatically" on: installs a found update as soon as nothing is being processed. True when it started.</summary>
    async Task<bool> MaybeAutoUpdateAsync()
    {
        if (update == null || !settings.CheckForUpdates || !settings.AutoUpdate || VersionInfo.IsDebug || scanning || installingUpdate || !UpdateChecker.CanInstall(update)) return false;
        await InstallUpdateAsync(update);
        return installingUpdate;
    }

    async Task OfferUpdateAsync(UpdateInfo u)
    {
        var canInstall = !VersionInfo.IsDebug && UpdateChecker.CanInstall(u);
        var note = VersionInfo.IsDebug ? Strings.Get("UpdateDebugNote") : canInstall ? null : Strings.Get("UpdateNoInstaller");
        var w = new UpdateWindow(u, canInstall, note).OwnedBy(IsVisible ? this : null);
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
            if (!LeaveEdits()) { installingUpdate = false; return; }
            Log.Info("Starting the installer of " + u.Tag);
            UpdateChecker.Installer.Start(path);
            await QuitAsync();
        }
        catch (Exception ex)
        {
            installingUpdate = false;
            Log.Error("Update failed", ex);
            SetReady();
            JotterMessage.Show(this, Strings.Get("UpdateFailed", ex.Message), "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void Window_Closed(object? sender, EventArgs e)
    {
        closed = true; drivePoll?.Stop(); syncSoon?.Stop(); StopWatching(); notifyTimer?.Stop(); releaseTimer?.Stop(); StopPlayback(); tray?.Dispose();
        runCts?.Cancel();   // a run in progress stops instead of taking the ended helper for a crashed one
        updateCts?.Cancel();
        DisposeModels();
    }

    /// <summary>Processes all recordings that are not named yet (runs when the app opens or the folder changes).</summary>
    bool scanningFlag;
    /// <summary>True while a run is in progress. Changing it refreshes the status lights (they show activity only).</summary>
    bool scanning
    {
        get => scanningFlag;
        set
        {
            if (value && !scanningFlag) lights.ResetFailures();   // a new run: forget the failures of the last one
            if (value) ReleaseAudioProbes();   // a run renames and rewrites recordings: nothing of ours may hold them open
            var ended = scanningFlag && !value;
            if (value != scanningFlag) syncOnly = false;   // whoever starts a run says so if it only syncs
            scanningFlag = value;
            if (!value) lights.Activity = null;
            // The end of a run also changes the status text: "off" instead of "idle" when Auto-transcribe was switched off meanwhile.
            if (ended) UpdateHeader(); else UpdateLights();
            if (ended) Dispatcher.BeginInvoke(() => { if (NotesList.ItemsSource is List<string> shown) StartDurationScan(shown); if (Selected is { } open && Wave.Peaks == null && HasAudio(open)) LoadPeaks(open); });
            if (ended) WakeWaitingAction();
            if (ended) ScheduleModelRelease();
        }
    }

    /// <summary>True while the run only syncs with Drive (after every edit, every 2 minutes, at the start and end of a scan).</summary>
    bool syncOnly
    {
        get => syncOnlyFlag;
        set { syncOnlyFlag = value; if (!value) { runWorked = true; WakeWaitingAction(); } }   // real work starts: a waiting action is refused
    }
    bool syncOnlyFlag;
    bool runWorked;    // the run did more than sync (transcribed, renamed, edited): its results go to Drive at its end
    bool syncWanted;   // a change made by hand during a run asked for a sync: the run's closing sync does it
    bool uploadsHeld;  // the sync at the start of a run left new recordings for the closing sync, which has to come then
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
            if (!syncOnly) { SetStatus(Strings.Get("Busy")); return false; }
            actionWaiting = true;
            AudioActions.IsEnabled = RetranscribeBtn.IsEnabled = false;   // shows that the click was taken
            try
            {
                idle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await idle.Task;
            }
            finally
            {
                actionWaiting = false;
                AudioActions.IsEnabled = true;
                RetranscribeBtn.IsEnabled = Selected != null;
            }
        }
        return !quitting;
    }

    async Task ScanAndProcessAsync()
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
        if (modelLoadBlocked) return;   // the model could not be loaded: no new attempt for every folder change, only after Retry or a settings change
        scanning = true;
        syncOnly = true;   // until ScanCoreAsync finds recordings to process
        runWorked = syncWanted = uploadsHeld = false;
        runCts = new CancellationTokenSource();
        string? driveWarning = null;
        try
        {
            driveWarning = await SyncDriveAsync(HoldForRun());   // new recordings from Drive first
            try { await RedoOnlineAsync(); if (!runCts.IsCancellationRequested) await ScanCoreAsync(); syncOnly = true; }   // the scan comes last: its errors stay visible
            catch (Exception ex)
            {
                // E.g. the folder vanished during the run: show it like any other failed run instead of crashing or staying on "working".
                Log.Error("Scan failed", ex);
                ShowStrip(false);
                retryAction = () => _ = ScanAndProcessAsync();
                FinishStrip(1, ex.Message, Array.Empty<string>());
            }
            // Then the results (renamed audio, transcripts, removals) back. Most runs find nothing to do (this also runs every
            // 2 minutes for Drive): a second sync right after the first would only ask Drive for the same list again.
            // After "Cancel" (not after switching Auto-transcribe off or closing), what was finished still goes to Drive.
            if (runCts.IsCancellationRequested && !autoPaused && !quitting && !closed) { runCts.Dispose(); runCts = new CancellationTokenSource(); }
            // A change made by hand during that closing sync gets one more right after it, like in a run that only syncs.
            if (runWorked || syncWanted || uploadsHeld)
                do { syncWanted = false; driveWarning ??= await SyncDriveAsync(); }
                while (syncWanted && driveWarning == null && !quitting && !runCts.IsCancellationRequested);
        }
        finally { scanning = false; runCts.Dispose(); runCts = null; }
        if (driveWarning != null) ShowDriveWarning(driveWarning);
    }

    // ---- Google Drive ----

    /// <summary>
    /// The new recordings that the run starting now will transcribe and name: the sync at its start leaves them here, so that they
    /// go to Drive once, finished, with the closing sync (which then always comes), not first as recorded and then again.
    /// Null when nothing may wait: with audio edits and no backup of the originals, the upload as recorded is what keeps the original.
    /// </summary>
    Func<string, bool>? HoldForRun()
    {
        if (!settings.Drive.Usable || !AudioFolder.IsUsable(folder)) return null;
        var edits = settings.NormalizeAudio || settings.TrimSilence || settings.DeclickAudio;
        if (edits && OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, folder) == null) return null;
        try
        {
            var names = NoteProcessor.FindNew(NoteProcessor.ListFiles(folder))
                .Where(f => !noSpeech.Contains(f) && !failedFiles.Contains(f) && !cancelledFiles.Contains(f))
                .Select(f => Path.GetFileName(f)).ToHashSet(FileNames.Comparer);
            return names.Count == 0 ? null : names.Contains;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }   // the sync says what is wrong with the folder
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
            // Continue from the visible colour when two syncs follow one another.
            var halfCycle = TimeSpan.FromMilliseconds(850);
            var phase = Math.Acos(1 - 2 * DriveCloudPulse.Opacity) / Math.PI; // inverse of sine ease-in-out
            DriveCloudPulse.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, halfCycle)
            {
                BeginTime = -halfCycle * phase,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            });
            StatusKey = "SyncingDrive"; SetStatus("");
            var api = new DriveClient(GoogleAuth.For(d.EffectiveClientId, d.EffectiveClientSecret, d.RefreshToken)) { AudioHistory = AudioTools.History };
            var sync = new DriveSync(api, d.FolderId, folder, audioHistory: AudioTools.History, stars: stars,
                backup: settings.OriginalsInDrive ? OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, folder) : null)   // without it, originals stay on this PC only
                { HoldNew = holdNew };
            // Nothing new on Drive since the last sync: that sync's listing is still right, and Drive is not asked for it again.
            var look = await driveSeen.LookAsync(api, d.FolderId, token);
            var (report, listing) = await Task.Run(() => sync.SyncWithListingAsync(token, look.Known));
            uploadsHeld = report.Held > 0;
            // Another device recorded a new edit status for the open recording (same audio), or its original arrived: show it.
            if (report.Marked + report.Originals > 0 && analyzedNote is { } marked && marked == Selected && NoteFiles.FindAudio(folder, marked) is { } markedPath)
            {
                var edit = await Task.Run(() => ReadAudioEdit(markedPath));
                if (analyzedNote == marked && Selected == marked) { audioEdit = edit; RenderAudioActions(); }
            }
            if (report.Downloaded > 0 && Selected is { } open && HasAudio(open))
            {
                Wave.Peaks = null;
                UpdateAudioLength(open);
            }
            listing ??= await api.ListAsync(d.FolderId, token);   // the sync changed files on Drive: ask once for both steps below
            // Opened-here notes are marked on Drive; notes opened on another device lose their dot here.
            var readElsewhere = await ReadMarks.SyncAsync(api, d.FolderId, unread.Opened, token, listing);
            if (unread.ApplyRead(readElsewhere)) RefreshDots();
            // Off the UI thread: both write their file here for every note they take over (many on the first sync of a full folder).
            await Task.Run(() => sources.SyncAsync(api, listing, token));
            if (await Task.Run(() => stars.SyncAsync(api, listing, token))) RefreshRows();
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
                try { settings.Save(); } catch (Exception se) { Log.Error("Saving the settings failed", se); }
                UpdateHeader();
            }
            return Strings.Get("DriveSyncFailed", ex.Message);
        }
        finally
        {
            driveSyncing = false;
            DriveCloudPulse.BeginAnimation(OpacityProperty, driveError != null ? null :
                new DoubleAnimation(DriveCloudPulse.Opacity, 0, TimeSpan.FromMilliseconds(300))
                {
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                    FillBehavior = FillBehavior.Stop
                });
            // Back to what the line said before: the sync at the end of a run used to leave "working" behind for good.
            StatusKey = statusBefore == "SyncingDrive" ? "Ready" : statusBefore; SetStatus("");
        }
    }

    /// <summary>Syncs right after a manual change (rename, delete, re-transcribe) so that Drive follows; during a run, that run is told to sync at its end.</summary>
    async Task SyncNowAsync()
    {
        if (!settings.Drive.Usable) return;
        if (scanning) { syncWanted = true; return; }
        string? warning;
        try { warning = await SyncRunAsync(); }
        finally { SetReady(); }
        if (warning != null) ShowDriveWarning(warning);
    }

    System.Windows.Threading.DispatcherTimer? syncSoon;

    /// <summary>
    /// Like <see cref="SyncNowAsync"/>, for a change that often comes several times in a row (stars): the sync waits a moment
    /// for the next one, so that they go up together instead of with one sync each.
    /// </summary>
    void SyncSoon()
    {
        if (!settings.Drive.Usable) return;
        if (syncSoon == null)
        {
            syncSoon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            syncSoon.Tick += (_, _) => { syncSoon.Stop(); _ = SyncNowAsync(); };
        }
        syncSoon.Stop(); syncSoon.Start();   // every further change starts the wait again
    }

    /// <summary>
    /// A run that only syncs with Drive. Changes made by hand while it is on the way (<see cref="syncWanted"/>) get one sync together
    /// right after it: they used to wait for the next look at Drive (up to 2 minutes) and stayed behind when the app was closed before.
    /// Call only when no run is active.
    /// </summary>
    async Task<string?> SyncRunAsync()
    {
        scanning = true; syncOnly = true; runCts = new CancellationTokenSource();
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

    /// <summary>False while the window is hidden in the tray as "inactive": new recordings are only detected then, not processed.</summary>
    bool ProcessingActive => IsVisible || settings.CloseAction == "background";

    void DrivePoll_Tick(object? sender, EventArgs e)
    {
        if (!ProcessingActive) { _ = SyncDriveOnlyAsync(); return; }   // hidden as "inactive": fetch new recordings, no processing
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

    int curIndex, curTotal;
    string curFile = "";

    /// <summary>Shows the current phase (and percent) in the progress strip. Safe to call from any thread.</summary>
    readonly PhaseLogFilter phaseLog = new();

    void Report(ProgressInfo p) => Dispatcher.InvokeAsync(() =>
    {
        if (scanning) { lights.Activity = p.Kind; }
        if (cancelRequested) { UpdateLights(); return; }   // the strip says "Cancelling"
        stripPhase = p.Kind;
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
        // Cancel is offered for downloads and for work of the local models, not while the online service transcribes.
        var cancellable = scanning && (updateCts ?? runCts) != null
            && (p.Kind is ProgressKind.DownloadingWhisper or ProgressKind.DownloadingLlm
                || !settings.Api.TranscribeEnabled || lights.TranscribeFellBack || lights.Current(LightState()) is Backend.Cpu or Backend.Gpu);
        CancelBtn.Content = Strings.Get("Cancel");
        CancelBtn.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
        Bar.IsIndeterminate = p.Percent < 0;
        if (p.Percent >= 0) Bar.Value = p.Percent;
        if (phaseLog.ShouldLog(p, PhaseText.Text)) Log.Info("Phase: " + PhaseText.Text);
    });

    static string ModelsDir => Settings.ModelsDir;

    /// <summary>Everything a run needs. Local models load lazily; API backends (if enabled) wrap them and fall back to them with a warning.</summary>
    sealed class Services : IAsyncDisposable
    {
        public NoteProcessor Proc = null!;
        public HostedTranscriber Whisper = null!;
        public HostedLlm? Llm;
        /// <summary>The models take turns on the card: a run makes all transcripts first, then all titles.</summary>
        public bool Collect;
        public readonly List<string> Warnings = [];
        // Whisper and the AI model are shared between runs (see CreateServices) and are not disposed with the run.
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // The loaded models live across runs: loading takes seconds (Whisper) to much longer (AI model), so a run reuses them.
    HostedTranscriber? whisperCache; string? whisperKey;
    HostedLlm? llmCache;
    static readonly HostLauncher Helper = cpuOnly => new HostProcess(System.IO.Path.Combine(AppContext.BaseDirectory, HostProcess.Program), cpuOnly);
    Action<string>? currentWarn;
    bool modelLoadBlocked;

    void DisposeModels()
    {
        var w = whisperCache; var l = llmCache;
        whisperCache = null; whisperKey = null; llmCache = null;
        try { w?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); } catch (Exception ex) { Log.Error("Releasing the speech model failed", ex); }
        try { l?.Dispose(); } catch (Exception ex) { Log.Error("Releasing the AI model failed", ex); }
    }

    // Loaded models hold gigabytes of (video) memory that games and other programs need, so they are released when idle.
    static readonly TimeSpan ModelIdleTime = TimeSpan.FromMinutes(5);
    System.Windows.Threading.DispatcherTimer? releaseTimer;

    /// <summary>Hidden in the tray with nothing to do in the background: no new work is expected, so nothing has to stay loaded.</summary>
    bool ReleaseAtOnce => !IsVisible && settings.CloseAction != "background";

    /// <summary>
    /// Called when a run ends and when the window is hidden. A running countdown is left alone: the Drive syncs every two
    /// minutes are runs too and must not keep the models loaded forever.
    /// </summary>
    void ScheduleModelRelease()
    {
        if (whisperCache == null && llmCache == null) return;
        if (ReleaseAtOnce && !scanning) { ReleaseIdleModels(); return; }
        if (releaseTimer == null)
        {
            releaseTimer = new System.Windows.Threading.DispatcherTimer { Interval = ModelIdleTime };
            releaseTimer.Tick += (_, _) => ReleaseIdleModels();
        }
        if (!releaseTimer.IsEnabled) releaseTimer.Start();
    }

    /// <summary>Frees the models on a worker thread. Never during real work: the timer then fires again later.</summary>
    void ReleaseIdleModels()
    {
        if (scanning && !syncOnly) return;
        releaseTimer?.Stop();
        var w = whisperCache; var l = llmCache;
        if (w == null && l == null) return;
        whisperCache = null; whisperKey = null; llmCache = null;
        Log.Info("Releasing the local models (idle)");
        _ = Task.Run(async () =>
        {
            try { if (w != null) await w.DisposeAsync(); } catch (Exception ex) { Log.Error("Releasing the speech model failed", ex); }
            try { l?.Dispose(); } catch (Exception ex) { Log.Error("Releasing the AI model failed", ex); }
        });
    }

    /// <summary>Asks before the local model replaces a failed online backend. Runs on the UI thread.</summary>
    Task<bool> AskFallback(string task, string error)
    {
        var tcs = new TaskCompletionSource<bool>();
        Dispatcher.InvokeAsync(() =>
        {
            Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            var yes = JotterMessage.Show(this, Strings.Get("FallbackQuestion", Strings.Get(task == "text" ? "FallbackTaskText" : "FallbackTaskTranscription"), error),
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
            var yes = JotterMessage.Show(this, Strings.Get("RepairQuestion", path, reason), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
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

    /// <summary>
    /// The model and device the settings lead to on this PC. <c>CpuModel</c> is the smaller model to fall back to when
    /// "Automatic" has to use the CPU; null when there is no such fallback (a model or device chosen by the user).
    /// </summary>
    (string Model, WhisperDevice Device, string? CpuModel) PlannedWhisper()
    {
        var device = settings.WhisperDevice switch { "gpu" => WhisperDevice.Gpu, "cpu" => WhisperDevice.Cpu, _ => WhisperDevice.Auto };
        if (device == WhisperDevice.Auto && PlatformServices.GpuBackend.PreferCpu(Gpu))
            device = WhisperDevice.Cpu;   // old or small cards: CPU is the reliable default (the user can still force the GPU in the settings)
        if (settings.WhisperModel != "auto") return (settings.WhisperModel, device, null);
        var model = WhisperModels.Recommend(Gpu?.Name, Gpu?.VramMb);
        if (device == WhisperDevice.Cpu) return (WhisperModels.ForCpu(model), device, null);
        var small = WhisperModels.ForCpu(model);
        return (model, device, device == WhisperDevice.Auto && small != model ? small : null);
    }

    /// <summary>For the "Local models" window: the models the current settings use, and whether a run is going on right now.</summary>
    (ISet<string> Used, bool Busy) ModelUse()
    {
        var (model, _, cpuModel) = PlannedWhisper();
        var api = settings.Api;
        return (ModelManager.Used(model, cpuModel, settings.UseLlm, api.TranscribeEnabled, api.TextEnabled, settings.FallbackMode), scanning);
    }

    void CloudFailed(bool text) => Dispatcher.InvokeAsync(() => { lights.MarkCloudFailed(text); UpdateLights(); });

    /// <param name="onlineOnly">No local speech model in place of the online service, and no questions (<see cref="RedoOnlineAsync"/>).</param>
    /// <param name="waiting">How many notes of this run get a title: with many, "Automatic" may put the text model on a small card.</param>
    Services CreateServices(bool onlineOnly = false, int waiting = 1)
    {
        releaseTimer?.Stop();   // the models are about to be used: the idle time starts again after this run
        var s = new Services();
        void Warn(string w) { lock (s.Warnings) if (!s.Warnings.Contains(w)) s.Warnings.Add(w); }
        currentWarn = Warn;
        var (modelId, device, cpuModel) = PlannedWhisper();
        var autoDevice = settings.WhisperDevice == "auto";
        if (autoDevice && device == WhisperDevice.Cpu)
        {
            Log.Info("Graphics card is old or has less than 6 GB: using the CPU for transcription (setting 'Graphics card only' overrides this)");
        }
        Log.Info($"Whisper model: {modelId} (setting '{settings.WhisperModel}'), device setting: {device}, GPU: {(Gpu == null ? "unknown" : Gpu.Name + ", " + Gpu.VramMb + " MB")}");
        plannedGpu = device != WhisperDevice.Cpu;
        var key = $"{modelId}|{device}|{settings.SpeechLanguage}|{cpuModel}";
        if (whisperCache != null && (whisperKey != key || whisperCache.Failed))
        {
            Log.Info(whisperKey != key ? "Speech model settings changed: loading the model again" : "The last attempt to load the speech model failed: trying again");
            var old = whisperCache; whisperCache = null;
            _ = old.DisposeAsync();
        }
        if (whisperCache == null)
        {
            whisperKey = key;
            whisperCache = new HostedTranscriber(Helper, ModelsDir, settings.SpeechLanguage, WhisperModels.Get(modelId).Type, Report, AskRepair, device,
                cpuModel: cpuModel == null ? null : WhisperModels.Get(cpuModel).Type,
                onRun: () => { if (loadTextAhead) llmCache?.Preload(); },
                makeRoom: async () =>
                {
                    if (cardFreed is { } freed) await freed;
                    if (SmallCard && llmCache is { UsesGpu: true } l) await l.UnloadAsync();
                },
                onGpuFailed: (_, hung) =>
                {
                    Dispatcher.InvokeAsync(() => { lights.MarkGpuFailed(); UpdateLights(); });
                    // Only a hang is remembered across starts. A load error or full video memory (e.g. a game is running) is often
                    // temporary: the loaded CPU model stays for this session, and the next start tries the card again.
                    if (!hung) return;
                    // "Automatic" is kept after a first hang (this transcriber stays on the CPU, the next start tries the card
                    // again). A card that hangs twice in a row would make every start wait, so then the CPU is remembered.
                    if (autoDevice && settings.GpuHangs == 0)
                    {
                        Dispatcher.InvokeAsync(() => { settings.GpuHangs = 1; try { settings.Save(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } });
                        return;
                    }
                    currentWarn?.Invoke(Strings.Get("GpuFellBack"));
                    var next = settings.WhisperModel == "auto" ? WhisperModels.ForCpu(modelId) : modelId;
                    whisperKey = $"{next}|{WhisperDevice.Cpu}|{settings.SpeechLanguage}|";   // it runs on the CPU now: no reload because of the changed setting
                    // Called on the transcription thread: the settings are changed and saved on the UI thread, which saves them too
                    // (two writers of the same file would collide).
                    Dispatcher.InvokeAsync(() => { settings.WhisperDevice = "cpu"; settings.GpuHangs = 0; try { settings.Save(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } });
                });
        }
        s.Whisper = whisperCache;
        // Speech and title model do not fit into a small card together (turbo plus title model ran several times slower on 4 GB).
        // They can take turns on it, but loading the title model onto the card takes long (35 s on a GTX 970, each time):
        // - "Graphics card only": turns, because nothing may run on the CPU; a run first makes all transcripts, then all titles.
        // - "Automatic": the title model on the CPU next to the loaded speech model, unless so many notes wait that turns
        //   are faster by the times measured on this PC.
        var strict = settings.WhisperDevice == "gpu";
        var bothLocal = settings.UseLlm && !settings.Api.TextEnabled && !settings.Api.TranscribeEnabled;   // both steps really run here
        var turns = SmallCard && (device == WhisperDevice.Gpu || device == WhisperDevice.Auto && bothLocal && !onlineOnly && CardTimings.CardPays(settings, waiting));
        var llmOnGpu = device == WhisperDevice.Cpu || !SmallCard || turns;
        s.Collect = turns && bothLocal;
        if (turns) Log.Info($"Small graphics card: the speech model and the AI model take turns on it ({waiting} note(s) in this run)");
        if (llmCache != null && (!settings.UseLlm || llmCache.Failed || llmCache.UsesGpu != llmOnGpu || llmCache.GpuOnly != (strict && llmOnGpu)))
        {
            // The old one may hold the card: the speech model waits until it has let go (see makeRoom above).
            var old = llmCache; llmCache = null;
            cardFreed = Task.Run(async () => { try { await old.UnloadAsync(); } catch (Exception ex) { Log.Error("Releasing the AI model failed", ex); } finally { old.Dispose(); } });
        }
        if (settings.UseLlm) llmCache ??= new HostedLlm(Helper, ModelsDir, Report, AskRepair, llmOnGpu,
            makeRoom: async () => { if (SmallCard && whisperCache is { UsingGpu: true } w) await w.UnloadAsync(); },
            gpuOnly: strict,
            onNoCard: why => { Log.Info("No AI title: " + why); currentWarn?.Invoke(Strings.Get("TitleNoCard")); },
            onTimed: (onCard, withLoading, seconds) => Dispatcher.InvokeAsync(() => { CardTimings.Note(settings, onCard, withLoading, seconds); timingsChanged = true; }));
        // The title model on the CPU is loaded while the card still transcribes. Not when an online service makes the titles
        // (the local model only stands in for it then), and not on the card, where the two would load at the same time.
        loadTextAhead = settings.UseLlm && !llmOnGpu && !settings.Api.TextEnabled;
        s.Llm = llmCache;
        var api = settings.Api;
        Log.Info(api.TranscribeEnabled ? $"Transcription backend: online ({api.TranscribeProvider}); local {modelId} on {device} is used only as fallback (mode {settings.FallbackMode})" : $"Transcription backend: local {modelId} on {device}");
        var policy = new FallbackPolicy(settings.FallbackMode switch
        {
            "always" => (_, _) => Task.FromResult(true),
            "never" => (_, _) => Task.FromResult(false),
            _ when onlineOnly => (_, _) => Task.FromResult(true),   // only titles and corrections are left to stand in for
            _ => AskFallback
        });

        // The transcriber that really ran (the cloud or the local fallback) is noted for the transcript it made.
        TranscriptSource? used = null;
        Exception? serviceError = null;   // why the local model stood in
        // The model and the device of the run itself, not of the settings: the helper may have gone over to the CPU.
        void UsedLocal(TranscriptSource x) => used = x with { Model = WhisperTranscriber.Slug(s.Whisper.ActiveModel), Provider = s.Whisper.UsingGpu ? "GPU" : "CPU" };
        ITranscriber local = new TrackedTranscriber(s.Whisper, new(false, "", modelId), UsedLocal);
        ITranscriber transcriber = local;
        // Used in place of the cloud service: noted as such, so that it can be told from a local transcript by choice.
        var fallback = new TrackedTranscriber(s.Whisper, new(false, "", modelId, Fallback: true), UsedLocal);
        if (api.TranscribeEnabled)
        {
            try
            {
                var ep = api.ToEndpoint(api.TranscribeProvider, true);
                var cloud = new TrackedTranscriber(ApiTranscriber.Create(ep, settings.SpeechLanguage, report: Report),
                    new(true, Jotter.Core.ApiProviders.Get(api.TranscribeProvider).Name, ep.Model), x => { used = x; redo.ServiceWorks(); });
                transcriber = onlineOnly ? cloud : new FallbackTranscriber(cloud, fallback, w => { CloudFailed(false); Warn(w); }, policy, ex => serviceError = ex);
            }
            catch (Exception ex) when (!onlineOnly) { transcriber = fallback; Log.Error("API transcription is not usable", ex); CloudFailed(false); Warn("API transcription is not usable (" + ex.Message + "). Using local Whisper."); }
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
        s.Proc = new NoteProcessor(PlatformServices.CreateAudioTools(settings.DeclickAudio), transcriber, titles, corrector, Report, OriginalBackup.FromSettings(settings.BackupOriginals, settings.BackupFolder, settings.Folder))
            {
                Normalize = settings.NormalizeAudio, Trim = settings.TrimSilence, Stars = stars,
                // A transcript that waits for its title (collected run) keeps its own source: "used" is the one of the recording heard last.
                HeardWith = () => used?.Encode(),
                FinishingWith = source => { if (TranscriptSource.Decode(source) is { } by) used = by; },
                TranscriptWritten = (txt, titled) =>
                {
                    if (used is not { } by || SourceKey(txt) is not { } key) return;
                    sources.Set(key, by, dirty: true);
                    if (by.Fallback && serviceError != null && CloudFailures.Of(serviceError).Passes()) redo.Add(txt, key, titled);
                },
            };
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
        cancelRequested = false; CancelBtn.Visibility = Visibility.Collapsed; CancelBtn.IsEnabled = true;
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
        CancelBtn.Visibility = Visibility.Collapsed;
        if (errors > 0 || warnings.Count > 0)
        {
            PhaseText.Foreground = System.Windows.Media.Brushes.IndianRed;
            PhaseText.Text = errors > 0 ? Strings.Get("DoneWithErrors", errors, lastError) : Strings.Get("DoneWithWarnings", warnings[^1]);
            LogHyperlink.Inlines.Clear(); LogHyperlink.Inlines.Add(Strings.Get("OpenLogLink"));
            LogLink.Visibility = Visibility.Visible; PhaseText.Cursor = System.Windows.Input.Cursors.Hand;
            if (errors > 0 && retryAction != null) { RetryBtn.Content = Strings.Get("Retry"); RetryBtn.Visibility = Visibility.Visible; }
            PhaseText.ToolTip = Strings.Get("OpenLogLink");
        }
        else CloseStrip();
        SetReady();
    }

    readonly NoSpeechMemory noSpeech = new(NoSpeechMemory.DefaultFile);   // recordings without speech that stay (named or starred): not transcribed again on every scan or start
    readonly NoSpeechMemory failedFiles = new();   // failed files: a folder change alone does not start a run for them
    readonly HeardStore heardStore = new(HeardStore.DefaultFile);   // transcripts of a collected run that still wait for their title: not made again after Stop, a close or a crash

    async Task ScanCoreAsync()
    {
        UpdateHeader();
        if (!AudioFolder.IsSet(folder)) { SetStatus(Strings.Get("FolderNotSet")); return; }
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); return; }
        RefreshList();
        var files = NoteProcessor.ListFiles(folder);   // one listing for all three kinds of work
        var plan = ScanPlan.Build(files, noSpeech, cancelledFiles);
        var todo = plan.Todo; var transcribeOnly = plan.TranscribeOnly;
        if (todo.Count == 0) { SetReady(); ProgressStrip.Visibility = Visibility.Collapsed; return; }
        syncOnly = false;   // real work from here on: a clicked action is refused, not queued

        var api = settings.Api;
        var firstStart = (!api.TranscribeEnabled && !File.Exists(Path.Combine(ModelsDir, "ggml-" + WhisperModels.Get(PlannedWhisper().Model).Type + ".bin")))
                         || (settings.UseLlm && !api.TextEnabled && !File.Exists(Path.Combine(ModelsDir, LocalLlm.ModelFile)));
        ShowStrip(firstStart);
        StatusKey = "Working"; SetStatus("");

        await using var svc = CreateServices(waiting: todo.Count - transcribeOnly.Count);
        heardStore.Prune();
        curTotal = todo.Count;
        var token = runCts!.Token;
        var result = await NoteRunner.RunAsync(plan, svc.Proc, noSpeech, failedFiles, () => autoPaused || token.IsCancellationRequested || quitting || closed, token,
            onStart: (index, total, path) => { curIndex = index; curFile = Path.GetFileName(path); Report(new ProgressInfo(ProgressKind.Transcribing)); },
            onNewProcessed: _ => { if (!IsVisible) { hiddenProcessed++; SetBadge(true); } },
            onError: _ => MarkFailed(),
            afterEach: RefreshList,
            collect: svc.Collect,
            onFinishStart: (index, total, path) => { curIndex = index; curFile = Path.GetFileName(path); Report(new ProgressInfo(ProgressKind.Titling)); },
            kept: heardStore);
        int errors = result.Errors; string lastError = result.LastError;
        if (timingsChanged) { timingsChanged = false; try { settings.Save(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } }
        if (result.ModelLoadBlocked) modelLoadBlocked = true;
        // The card did its work: an earlier hang was a single one.
        if (settings.GpuHangs > 0 && whisperCache is { UsingGpu: true }) { settings.GpuHangs = 0; try { settings.Save(); } catch (Exception ex) { Log.Error("Saving settings failed", ex); } }
        RefreshList();   // a run that stopped early has not redrawn its last file
        if (autoPaused || token.IsCancellationRequested)
        {
            if (!autoPaused) foreach (var path in todo.Where(File.Exists)) cancelledFiles.Add(path);   // the finished ones are renamed or have their text
            CloseStrip(); SetReady(); return;
        }
        // Failed recordings keep their old name, so a new scan picks up exactly those (plus anything new).
        if (errors > 0) retryAction = () => _ = ScanAndProcessAsync();
        FinishStrip(errors, lastError, svc.Warnings);
    }

    /// <summary>
    /// Transcribes the notes again that the local model did only because the online service was away. Part of an automatic run, so
    /// it never happens with Auto-transcribe off. Failures only go to the log: the note has its local transcript.
    /// </summary>
    async Task RedoOnlineAsync()
    {
        if (autoPaused || quitting || !ProcessingActive || !settings.Api.TranscribeEnabled || !AudioFolder.IsUsable(folder)
            || playback != null || OwnedWindows.Count > 0 || !redo.IsDue(folder)) return;
        var dir = folder;
        var todo = (await Task.Run(() => redo.Take(dir, sources))).Where(w => !InUse(w, starting: true) && !cancelledFiles.Contains(w.AudioPath)).ToList();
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
        // An edit another device made since the sync at the start of this run would lose against the new transcript ("the newer
        // one wins"), so Drive is asked once more right before a note is replaced. Runs on the worker thread.
        var d = settings.Drive; var token = runCts!.Token;
        var drive = d.Usable ? new DriveSync(new DriveClient(GoogleAuth.For(d.EffectiveClientId, d.EffectiveClientSecret, d.RefreshToken)), d.FolderId, dir) : null;
        bool ChangedElsewhere(CloudRedoQueue.Work w)
        {
            if (drive == null) return false;
            try { if (!drive.ChangedOnDriveAsync(w.TranscriptPath, token).GetAwaiter().GetResult()) return false; }
            catch (Exception ex) when (!token.IsCancellationRequested) { Log.Info("Drive could not be asked before transcribing again; going on: " + ex.Message); return false; }
            Log.Info("Left for the next sync, the note was changed on another device: " + w.TranscriptPath);
            return true;
        }
        string? locked = null;   // the open note, while it is being replaced
        void Unlock() { if (locked != null && Selected == locked) NotesList_SelectionChanged(null!, null!); locked = null; }
        await using (svc)
        {
            try
            {
                await CloudRedo.RunAsync(redo, todo, svc.Proc, () => autoPaused || token.IsCancellationRequested || quitting || closed, token,
                    mayReplace: w => !ChangedElsewhere(w) && Dispatcher.Invoke(() =>
                    {
                        if (InUse(w, starting: false)) return false;
                        var name = Path.GetFileNameWithoutExtension(w.AudioPath);
                        if (Selected == name)
                        {
                            locked = name;
                            TranscriptBox.IsReadOnly = TitleBox.IsReadOnly = true;
                            PlayBtn.IsEnabled = RetranscribeBtn.IsEnabled = DeleteBtn.IsEnabled = false;
                        }
                        return true;
                    }),
                    onStart: (index, total, path) =>
                    {
                        Unlock();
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
                            if (open) NotesList.SelectedItem = newName;
                        }
                        locked = open ? newName : null;
                        Unlock();
                    });
            }
            finally
            {
                if (token.IsCancellationRequested && !autoPaused) foreach (var w in todo.Where(w => File.Exists(w.AudioPath))) cancelledFiles.Add(w.AudioPath);
                Unlock(); CloseStrip(); SetReady();
            }
        }
    }

    /// <summary>Is the user working on this note? Then it must not be replaced. Before the start, a cursor in one of its boxes counts too.</summary>
    bool InUse(CloudRedoQueue.Work w, bool starting)
    {
        var name = Path.GetFileNameWithoutExtension(w.AudioPath);
        if (Selected != name && shownNote != name) return false;
        return transcriptDirty || playback != null || (titleNote == name && TitleBox.Text.Trim() != TitleFor(name))
            || (starting && (TranscriptBox.IsKeyboardFocusWithin || TitleBox.IsKeyboardFocusWithin));
    }

    /// <summary>Creates the transcript of the selected note again, with a new title: the recording and its transcript are renamed to match.</summary>
    async void Retranscribe_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } name || !LeaveEdits()) return;
        if (editedNotes.Contains(name) && JotterMessage.Show(this, Strings.Get("EditedRetranscribe"), "Jotter", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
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
        manualRun = true;
        StopPlayback();
        PlayBtn.IsEnabled = RetranscribeBtn.IsEnabled = DeleteBtn.IsEnabled = false; TitleBox.IsReadOnly = true;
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
        catch (OperationCanceledException) when (cancelRequested || autoPaused || quitting || closed) { Log.Info("Re-transcribe stopped: " + audio); }
        catch (Exception ex)
        {
            errors = 1; lastError = Strings.Get("RetranscribeFailed", ex.Message); MarkFailed();
            Log.Error("Re-transcribe failed for " + audio, ex);
        }
        finally
        {
            scanning = false; runCts?.Dispose(); runCts = null;
            manualRun = false;
            if (renamedTo != null)
            {
                var wasSelected = Selected == name;
                unread.Rename(name, renamedTo); RefreshList();
                if (wasSelected) NotesList.SelectedItem = renamedTo;   // the note has a new name now
            }
            NotesList_SelectionChanged(null!, null!);
        }
        if (cancelRequested) warnings.Clear();   // nothing to report about work the user stopped
        if (errors > 0) retryAction = () => _ = RetranscribeAsync(name);
        FinishStrip(errors, lastError, warnings);
        _ = SyncNowAsync();
    }

    // The list shows the notes that pass the search box and the "Unread" filter; allNames is everything in the folder.
    List<string> allNames = new();
    string listedFolder = "";
    readonly Dictionary<string, (DateTime Written, string Text)> searchTexts = new();   // transcripts read for the search, by note name

    void RefreshList()
    {
        var sel = Selected;
        if (!AudioFolder.IsUsable(folder))
        {
            recordingCount = null; allNames = new();
            if (NotesList.ItemsSource is List<string> { Count: > 0 }) SetNotes(new List<string>());
            UpdateListHeader();
            return;
        }
        if (listedFolder != folder) { listedFolder = folder; NoteRow.Durations.Clear(); searchTexts.Clear(); }   // same names in another folder are other notes
        // (the unread state is synced below, once the names are known)
        var files = NoteProcessor.ListFiles(folder);
        recordingCount = files.Count(NoteFiles.IsAudio);
        allNames = NoteFiles.Names(files);
        var unreadBefore = unread.Count;
        var dotsChanged = unread.Sync(folder, allNames);
        if (!IsVisible && unread.Count > unreadBefore) SetBadge(true);   // new notes while hidden in the tray
        if (sel != null && IsVisible && unread.MarkRead(sel)) dotsChanged = true;   // the note on screen is not "new" any more
        var statuses = ScanPlan.Build(files, noSpeech).Statuses(failedFiles);
        if (statuses.Count != NoteRow.Statuses.Count || statuses.Except(NoteRow.Statuses).Any()) dotsChanged = true;   // the rows are redrawn
        NoteRow.Statuses = statuses;
        var names = Filtered(allNames, keep: sel);
        if (NotesList.ItemsSource is List<string> current && current.SequenceEqual(names))
        {
            if (dotsChanged) RefreshDots();
            // Same notes as shown: re-setting the list would stop playback and reload the transcript (caret jumps) after every
            // processed file. Only pick up a transcript that was written meanwhile for the shown note.
            if (sel != null && shownNote == sel && !transcriptDirty && ReadTranscript(sel) is { } text)
            {
                if (text != TranscriptBox.Text) SetTranscript(sel, text);
                if (unreadableNote == sel) { unreadableNote = null; TranscriptBox.IsReadOnly = false; }   // it can be read now
            }
            UpdateHeader();
            UpdateListHeader();
            StartDurationScan(names);
            return;
        }
        NoteRow.IsUnread = unread.IsUnread;
        NoteRow.IsStarred = IsStarred;
        SetNotes(names);
        if (sel != null && names.Contains(sel)) NotesList.SelectedItem = sel;
        UpdateHeader();
        UpdateListHeader();
        StartDurationScan(names);
    }

    /// <summary>Shows these notes, grouped by day (today, yesterday, earlier).</summary>
    void SetNotes(List<string> names)
    {
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(names);
        if (view.GroupDescriptions.Count == 0) view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(null, NoteRow.Group));
        // A list that is at the top stays there, so new recordings are in view; a list scrolled further down is left alone.
        var scroller = ScrollerOf(NotesList);
        var atTop = scroller is { VerticalOffset: < 1 };
        // Replacing ItemsSource clears the selection. With edits that were not saved the page stays as it is meanwhile:
        // a look at the folder must neither ask about them nor take them away (RefreshList selects the note again).
        var keepPage = EditsPending;
        if (keepPage) refreshingDots = true;
        try { NotesList.ItemsSource = names; }
        finally { if (keepPage) refreshingDots = false; }
        if (atTop) scroller!.ScrollToTop();
    }

    static ScrollViewer? ScrollerOf(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? ScrollerOf(child)) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// The notes that match the search text (in the title or in the transcript) and, with the filter on, are unread. The note
    /// that is open stays listed even when it was just read, so it does not vanish under the cursor.
    /// </summary>
    List<string> Filtered(List<string> names, string? keep)
    {
        // Every word must be found (in the title or the transcript); case and accents do not matter (see NoteSearch). The
        // redesign had replaced this with one plain substring, so "kleingeld automat" or "munze" found nothing.
        var terms = NoteSearch.Terms(SearchBox.Text);
        var unreadOnly = UnreadFilter.IsChecked == true;
        if (terms.Length == 0 && !unreadOnly) return names;
        return names.Where(n => (!unreadOnly || unread.IsUnread(n) || n == keep) && NoteSearch.Matches(n, () => TranscriptOf(n), terms)).ToList();
    }

    /// <summary>The transcript of a note for the search: the text box for the shown note (it may hold unsaved edits), otherwise the .txt, read again only when it changed.</summary>
    string TranscriptOf(string name)
    {
        if (name == shownNote) return TranscriptBox.Text;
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

    /// <summary>Applies the search box and the "Unread" filter to the notes that are already known (no new look at the folder).</summary>
    /// <param name="keepOpen">false when the user switches the filter: it then shows the unread notes only, also when the open note is not one of them.</param>
    void ApplyFilter(bool keepOpen = true)
    {
        var sel = Selected;
        var names = Filtered(allNames, keep: keepOpen ? sel : null);
        if (NotesList.ItemsSource is not List<string> current || !current.SequenceEqual(names))
        {
            SetNotes(names);
            if (sel != null && names.Contains(sel)) NotesList.SelectedItem = sel;
        }
        UpdateListHeader();
    }

    void SearchClear_Click(object sender, RoutedEventArgs e) { SearchBox.Clear(); SearchBox.Focus(); }

    System.Windows.Threading.DispatcherTimer? searchTimer;

    void Search_Changed(object sender, TextChangedEventArgs e)
    {
        var empty = SearchBox.Text.Length == 0;
        SearchHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SearchClearBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (!IsLoaded) return;
        // A short pause while typing, so a long list is not filtered (and its transcripts read) after every key.
        searchTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(150), System.Windows.Threading.DispatcherPriority.Input,
            (_, _) => { searchTimer!.Stop(); ApplyFilter(); }, Dispatcher) { IsEnabled = false };
        searchTimer.Stop();
        if (empty) ApplyFilter(); else searchTimer.Start();
    }

    void Search_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && SearchBox.Text.Length > 0) { e.Handled = true; SearchBox.Clear(); }
        else if (e.Key is System.Windows.Input.Key.Down or System.Windows.Input.Key.Enter)
        {
            // On to the results: the selected note, or the first one.
            e.Handled = true;
            searchTimer?.Stop(); ApplyFilter();
            if (NotesList.Items.Count > 0 && NotesList.SelectedIndex < 0) NotesList.SelectedIndex = 0;
            NotesList.Focus();
        }
    }

    /// <summary>Ctrl+F: to the search box (lost in the redesign).</summary>
    void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
        if (e.Key == System.Windows.Input.Key.S)
        {
            // Ctrl+S: what the two "Save changes" buttons do.
            e.Handled = true;
            if (TitleDirty) CommitRename();
            SaveTranscript();
            return;
        }
        if (e.Key != System.Windows.Input.Key.F) return;
        e.Handled = true;
        SearchBox.Focus(); SearchBox.SelectAll();
    }

    // The open note is always read. It only stays in the filtered list when it was opened from that list (see Filtered),
    // not when the filter is switched on over it: "Unread 0" used to show the open note all the same.
    void UnreadFilter_Click(object sender, RoutedEventArgs e) => ApplyFilter(keepOpen: false);

    /// <summary>"Unread 3" on the filter, and the "nothing found" text when a search or the filter leaves the list empty.</summary>
    void UpdateListHeader()
    {
        UnreadFilter.Content = Strings.Get("UnreadCount", allNames.Count(unread.IsUnread));
        var filtering = SearchBox.Text.Trim().Length > 0 || UnreadFilter.IsChecked == true;
        NoResults.Visibility = filtering && NotesList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
    void StartDurationScan(List<string> names)
    {
        if (scanning || driveSyncing || durationTask is { IsCompleted: false }) return;
        var todo = names.Where(n => NoteNaming.IsAlreadyNamed(n) && !NoteRow.Durations.ContainsKey(n)).ToList();
        if (todo.Count == 0) return;
        var dir = folder; var token = probes.Token;
        durationTask = Task.Run(() =>
        {
            int done = 0;
            foreach (var n in todo)
            {
                if (token.IsCancellationRequested) return;
                try { NoteRow.Durations[n] = NoteFiles.FindAudio(dir, n) is { } path ? PlatformServices.AudioPlayer.Duration(path) : TimeSpan.Zero; }
                catch { NoteRow.Durations[n] = TimeSpan.Zero; }   // unreadable: the entry simply shows no length
                if (++done % 40 == 0) Dispatcher.BeginInvoke(RefreshRows);
            }
            Dispatcher.BeginInvoke(RefreshRows);
        });
    }

    /// <summary>
    /// Redraws the list entries that are on screen, in place. Items.Refresh() would build every entry anew: the list jerks, a
    /// star that is only there while the mouse is over its entry goes away, and the scroll position can move.
    /// Entries outside the screen are built with the current values when they scroll into view.
    /// </summary>
    void RefreshRows()
    {
        refreshingDots = true;
        try
        {
            foreach (var row in RowsOf(NotesList))
            {
                // The entry is its name (a string), drawn through converters: handing the name over again makes them all ask again.
                var name = row.Content;
                row.Content = null;
                row.Content = name;
            }
        }
        finally { refreshingDots = false; }
    }

    /// <summary>Builds every list entry and the group headings anew (their language changed).</summary>
    void RebuildRows()
    {
        NoteRow.IsUnread = unread.IsUnread;
        NoteRow.IsStarred = IsStarred;
        refreshingDots = true;
        try { NotesList.Items.Refresh(); } finally { refreshingDots = false; }
        UpdateListHeader();
    }

    static IEnumerable<ListBoxItem> RowsOf(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is ListBoxItem row) yield return row;
            else foreach (var inner in RowsOf(child)) yield return inner;
        }
    }

    // Keep the visible analysis separate from the probe in flight. Sync can cancel a
    // probe without invalidating the controls for the recording already on screen.
    string? titleNote;
    string? analyzedNote;
    AudioTools.Analysis? analysis;
    AudioEditHistory.Edit? audioEdit;

    void LoadPeaks(string? name)
    {
        if (name == peaksNote && name != null) return;
        peaksNote = null;
        if (name == null || analyzedNote != name)
        {
            analyzedNote = null;
            analysis = null;
            audioEdit = null;
            Wave.Peaks = null;
            AudioActions.Visibility = Visibility.Collapsed;
        }
        if (name == null || scanning) return;
        string path;
        try { path = AudioPath(name); } catch { return; }
        peaksNote = name;
        var token = probes.Token;
        var declick = settings.DeclickAudio;   // the offers must match what an edit will do
        peaksTask = Task.Run(() =>
        {
            try
            {
                var a = AudioTools.Analyze(path, 400, () => token.IsCancellationRequested || peaksNote != name, declick, findThumps: true);
                if (a == null || token.IsCancellationRequested) return;
                var edit = ReadAudioEdit(path);
                Dispatcher.BeginInvoke(() =>
                {
                    if (token.IsCancellationRequested || peaksNote != name || Selected != name) return;
                    ShowAnalysis(name, a, edit);
                });
            }
            catch (Exception ex) { Log.Error("Reading the waveform failed for " + name, ex); }
        });
    }

    static AudioEditHistory.Edit? ReadAudioEdit(string path)
    {
        try { return Loudness.CanNormalize(path) ? AudioTools.History.Read(path) : null; }
        catch (Exception ex) { Log.Error("Reading audio history failed for " + path, ex); return null; }
    }

    void ShowAnalysis(string name, AudioTools.Analysis a, AudioEditHistory.Edit? edit)
    {
        analyzedNote = name;
        Wave.Peaks = a.Peaks;
        analysis = a;
        audioEdit = edit;
        RenderAudioActions();
    }

    void RenderAudioActions()
    {
        if (analysis is not { } a || analyzedNote is not { } name || name != Selected) return;
        if (NoteFiles.FindAudio(folder, name) is not { } path || !Loudness.CanNormalize(path))
        {
            AudioActions.Visibility = Visibility.Collapsed;
            return;
        }
        AudioText.Inlines.Clear();
        void ActionText(string key, bool done, AudioAction action)
        {
            AudioText.Inlines.Add(new System.Windows.Documents.Run("  ·  "));
            var text = new System.Windows.Documents.Run(Strings.Get(key));
            if (done) { AudioText.Inlines.Add(text); return; }
            var link = new System.Windows.Documents.Hyperlink(text) { TextDecorations = null, Cursor = System.Windows.Input.Cursors.Hand };
            link.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
            link.Click += (_, _) => _ = EditAudioAsync(name, action);
            AudioText.Inlines.Add(link);
        }
        if (audioEdit?.Declicked == true) ActionText("Declicked", true, AudioAction.Declick);
        else if (a.Thumps > 0) ActionText("DeclickNow", false, AudioAction.Declick);
        var normalized = IsNormalized(audioEdit, a);
        ActionText(normalized ? "Normalized" : "NormalizeNow", normalized, AudioAction.Normalize);
        if (audioEdit?.Trimmed == true) ActionText("Trimmed", true, AudioAction.Trim);
        else if (a.Keep != null) ActionText("TrimNow", false, AudioAction.Trim);
        RestoreAudio.Visibility = audioEdit is { Original: not null, Any: true }
            ? Visibility.Visible : Visibility.Collapsed;
        AudioActions.Visibility = Visibility.Visible;
    }

    void RestoreAudio_Click(object sender, RoutedEventArgs e)
    {
        if (analyzedNote is { } name) _ = EditAudioAsync(name, AudioAction.Restore);
    }

    enum AudioAction { Declick, Normalize, Trim, Restore }

    /// <summary>Once Jotter keeps a receipt for the file (after an edit or a restore), only the receipt counts:
    /// a trim changes the loudness the analysis measures, and a restored original must offer both actions.
    /// Without one, a recording already at the target loudness counts as normalized.</summary>
    static bool IsNormalized(AudioEditHistory.Edit? edit, AudioTools.Analysis a) =>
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
            JotterMessage.Show(this, Strings.Get("EditBackup", backup?.Folder ?? ""), "Jotter", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        if (scanning && !await ReadyForActionAsync() || name != Selected || dir != folder || audioEdit != edit) return;
        scanning = true;
        StopPlayback();
        AudioActions.IsEnabled = false;
        PlayBtn.IsEnabled = false;
        Wave.Working = true;   // the bars move like a wave until the edit is done
        StatusKey = "Working"; SetStatus("");   // the status line used to say "idle" during a clicked edit
        try
        {
            var updated = await Task.Run(() =>
            {
                if (action == AudioAction.Restore) AudioTools.History.Restore(path, edit!);
                else
                {
                    if (AudioTools.History.Read(path) != edit) throw new IOException(Strings.Get("AudioChanged"));
                    if (!markOnly)
                    {
                        var copy = unsaved ? backup?.Backup(path) : null;
                        new AudioTools { Declick = declick }.EditInPlace(path, action == AudioAction.Normalize, action == AudioAction.Trim, copy);
                    }
                    // Also when the audio stayed the same (nothing to change): the action is done.
                    AudioTools.History.Mark(path, normalized: markNormalized, declicked: declick, touch: markOnly);
                }
                return (Analysis: AudioTools.Analyze(path, 400, () => false, declickSetting, findThumps: true)!, Edit: ReadAudioEdit(path));
            });
            if (dir == folder)
            {
                NoteRow.Durations.TryRemove(name, out _);
                if (Selected == name)
                {
                    // Refresh audio only. Re-selecting the note would also replace the
                    // editable transcript and hide both actions during re-analysis.
                    UpdateAudioLength(name);
                    ShowAnalysis(name, updated.Analysis, updated.Edit);
                    RefreshRows();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Audio edit failed for " + path, ex);
            SetStatus(ex.Message);
            if (dir == folder && Selected == name) Wave.Peaks = null;
            return;
        }
        finally
        {
            AudioActions.IsEnabled = true;
            PlayBtn.IsEnabled = Selected is { } selected && HasAudio(selected);
            scanning = false;
            Wave.Working = false;
            StatusKey = "Ready"; UpdateHeader();   // an error text set in the catch above stays
        }
        if (dir == folder) await SyncNowAsync();
    }

    /// <summary>The info window of the open note. What is not known (no recording, unreadable stream) is left out.</summary>
    async void Info_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } name) return;
        var dir = folder;
        InfoBtn.IsEnabled = false;
        try
        {
            var processing = ProcessingLine(name);
            var drive = settings.Drive.Usable ? settings.Drive.FolderId : null;
            var rows = await Task.Run(() => InfoRows(dir, name, processing, drive));
            if (Selected == name && dir == folder) new NoteInfoWindow(rows).OwnedBy(this).ShowDialog();
        }
        catch (Exception ex)
        {
            Log.Error("Reading note info failed for " + name, ex);
            JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { InfoBtn.IsEnabled = Selected != null; }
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
            try { duration = PlatformServices.AudioPlayer.Duration(audio); } catch (Exception ex) { Log.Error("Reading the length failed for " + audio, ex); }
            try { stream = AudioProperties.Read(audio); } catch (Exception ex) { Log.Error("Reading the audio format failed for " + audio, ex); }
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
        Add("InfoRecorded", NoteNaming.Parts(name) is { } p ? $"{p.Date} {p.Time[..2]}:{p.Time[2..]}" : null);
        var txt = Path.Combine(dir, name + ".txt");
        if (SourceKey(txt) is { } key && sources.Get(key).Source is { } by)
            Add("InfoTranscription", $"{Strings.Get(by.Cloud ? "InfoCloud" : by.Fallback ? "InfoFallback" : "InfoLocal")} · {by.Details}");
        Add("InfoProcessing", processing ?? HistoryLine(audio));
        if (driveFolder != null)
        {
            var sync = new DriveSync(null!, driveFolder, dir);
            var files = new[] { audio, File.Exists(txt) ? txt : null }.OfType<string>().ToList();
            Add("InfoSync", files.Select(sync.ProblemOf).FirstOrDefault(p => p != null) is { } problem
                ? $"{Strings.Get("InfoSyncFailed")} · {Strings.Get(problem == DriveSync.NameProblem ? "InfoSyncName" : "InfoSyncFile")}"
                : Strings.Get(files.All(sync.IsSynced) ? "InfoSynced" : "InfoNotSynced"));
        }
        return rows;
    }

    /// <summary>What was done to the open note's audio, as its status line says it; null while it is not measured.</summary>
    string? ProcessingLine(string name) => analyzedNote == name && analysis is { } a
        ? DoneLine(audioEdit?.Declicked == true, IsNormalized(audioEdit, a), audioEdit?.Trimmed == true) : null;

    static string? HistoryLine(string? audio) => audio != null && ReadAudioEdit(audio) is { } e ? DoneLine(e.Declicked, e.Normalized, e.Trimmed) : null;

    static string? DoneLine(bool declicked, bool normalized, bool trimmed)
    {
        var done = new[] { declicked ? "Declicked" : null, normalized ? "Normalized" : null, trimmed ? "Trimmed" : null }.OfType<string>().Select(k => Strings.Get(k));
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
            total = PlatformServices.AudioPlayer.Duration(AudioPath(name));
            NoteRow.Durations[name] = total;
            meta.Add(AudioTime.Format(total));
        }
        catch { /* duration is optional */ }
        UpdateSeekUi();
        MetaText.Text = string.Join("  ·  ", meta);
    }

    bool askingToLeave;

    void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (refreshingDots) return;
        var name = Selected;
        // The same note again (the list was rebuilt, or it was renamed) keeps what is typed in its boxes.
        var keepEdits = name != null && name == shownNote && EditsPending;
        if (!keepEdits && EditsPending)
        {
            // Another note with edits that were not saved: stay on this one and ask. The question comes after this
            // click is over; a window opened inside it leaves the list selecting whatever the mouse moves over.
            refreshingDots = true;
            try { NotesList.SelectedItem = shownNote; }
            finally { refreshingDots = false; }
            if (askingToLeave) return;
            askingToLeave = true;
            Dispatcher.BeginInvoke(() =>
            {
                bool leave;
                try { leave = LeaveEdits(); }
                finally { askingToLeave = false; }
                if (leave && (name == null || NotesList.Items.Contains(name))) NotesList.SelectedItem = name;
            });
            return;
        }
        if (name != null && IsVisible && unread.MarkRead(name)) RefreshDots();   // opening a note clears its dot
        StopPlayback();   // position and length belong to the selected note
        var orphan = name != null && !HasAudio(name);   // transcript without a recording: read-only, can only be deleted
        PlayBtn.IsEnabled = BackBtn.IsEnabled = ForwardBtn.IsEnabled = SpeedBtn.IsEnabled = name != null && !orphan;
        RetranscribeBtn.IsEnabled = name != null;   // for transcript-only notes: title from the text
        DeleteBtn.IsEnabled = InfoBtn.IsEnabled = name != null;
        TranscriptBox.IsReadOnly = false;
        TitleBox.IsReadOnly = false;
        NotePage.Visibility = name == null ? Visibility.Collapsed : Visibility.Visible;
        EmptyPage.Visibility = name == null ? Visibility.Visible : Visibility.Collapsed;
        titleNote = name;
        if (name == null) { TitleBox.Text = MetaText.Text = ""; SetTranscript(null, ""); unreadableNote = null; total = TimeSpan.Zero; LoadPeaks(null); UpdateSeekUi(); return; }
        if (!keepEdits)
        {
            var text = ReadTranscript(name);
            SetTranscript(name, text ?? "");
            unreadableNote = text == null ? name : null;
            // A transcript that cannot be read right now stays closed for typing: an edit would replace the text that is in the file.
            if (text == null) { TranscriptBox.IsReadOnly = true; SetStatus(Strings.Get("TranscriptReadFailed")); }

            // "2026-12-03 0505 (2) - Title": show the title, then date · time · duration · normalized.
            TitleBox.Text = TitleFor(name);
        }
        total = TimeSpan.Zero;
        if (orphan) { LoadPeaks(null); UpdateSeekUi(); MetaText.Text = Strings.Get("TranscriptOnly"); return; }
        UpdateAudioLength(name);
        LoadPeaks(name);
        RenderAudioActions();
    }

    /// <param name="keepPosition">true for the Pause button: Play continues from there; otherwise the position goes back to 0.</param>
    void StopPlayback(bool keepPosition = false)
    {
        var pos = playback?.Position ?? TimeSpan.Zero;
        playback?.Stop(); playback?.Dispose(); playback = null;
        posTimer?.Stop();
        System.Windows.Media.CompositionTarget.Rendering -= Wave_Frame;
        startAt = keepPosition && pos < total ? pos : TimeSpan.Zero;
        UpdatePlayButton();
        UpdateSeekUi();
    }

    static readonly System.Windows.Media.Geometry PlayShape = System.Windows.Media.Geometry.Parse("M1,0 L15,9 L1,18 Z");
    static readonly System.Windows.Media.Geometry PauseShape = System.Windows.Media.Geometry.Parse("M0,0 H5 V18 H0 Z M9,0 H14 V18 H9 Z");

    void UpdatePlayButton()
    {
        var playing = playback != null;
        PlayIcon.Data = playing ? PauseShape : PlayShape;
        PlayIcon.Margin = new Thickness(playing ? 0 : 3, 0, 0, 0);   // the triangle looks centered a little to the right
        UpdatePlayPulse();
        PlayBtn.ToolTip = Strings.Get(playing ? "Pause" : "Play");
        System.Windows.Automation.AutomationProperties.SetName(PlayBtn, Strings.Get(playing ? "Pause" : "Play"));
    }

    void UpdatePlayPulse() => PlayBtn.Tag = playback != null && Animated ? "Playing" : null;   // runs the pulse ring of the button

    /// <summary>Moves the waveform with every frame while a recording plays and the window can be seen.</summary>
    void FollowPlayback()
    {
        System.Windows.Media.CompositionTarget.Rendering -= Wave_Frame;
        if (playback != null && Showing) System.Windows.Media.CompositionTarget.Rendering += Wave_Frame;
    }

    void Play_Click(object sender, RoutedEventArgs e)
    {
        if (playback != null) { StopPlayback(keepPosition: true); return; }
        StartPlayback();
    }

    void StartPlayback()
    {
        if (Selected == null) return;
        try
        {
            var p = playback = PlatformServices.AudioPlayer.Open(AudioPath(Selected), Speeds[speedIndex]);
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
            JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        UpdatePlayButton();
        posTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        posTimer.Tick -= PosTimer_Tick; posTimer.Tick += PosTimer_Tick; posTimer.Start();
        FollowPlayback();
        UpdateSeekUi();
    }

    // Playback speed: the button steps through these; the pitch stays the same.
    static readonly double[] Speeds = [1, 1.25, 1.5, 2];
    int speedIndex;

    void UpdateSpeedButton() => SpeedBtn.Content = Speeds[speedIndex].ToString("0.##", System.Globalization.CultureInfo.CurrentUICulture) + "×";

    void Speed_Click(object sender, RoutedEventArgs e)
    {
        speedIndex = (speedIndex + 1) % Speeds.Length;
        UpdateSpeedButton();
        if (playback == null) return;
        StopPlayback(keepPosition: true);   // continue at the same place with the new speed
        StartPlayback();
    }

    void Back5_Click(object sender, RoutedEventArgs e) => Skip(-5);
    void Forward5_Click(object sender, RoutedEventArgs e) => Skip(5);

    void Skip(double seconds)
    {
        if (total <= TimeSpan.Zero) return;
        var t = CurrentPosition + TimeSpan.FromSeconds(seconds);
        var last = total - TimeSpan.FromMilliseconds(300);
        SeekTo(t < TimeSpan.Zero ? TimeSpan.Zero : t > last ? (last > TimeSpan.Zero ? last : TimeSpan.Zero) : t);
    }

    void PosTimer_Tick(object? sender, EventArgs e) { if (!dragging) UpdateSeekUi(); }

    /// <summary>The played part of the waveform follows every frame while playing; the time text keeps the slower timer.</summary>
    void Wave_Frame(object? sender, EventArgs e)
    {
        if (playback == null || dragging || total <= TimeSpan.Zero) return;
        Wave.Progress = AudioTime.Fraction(playback.Position, total);
    }

    TimeSpan CurrentPosition => playback?.Position ?? startAt;

    /// <summary>Refreshes elapsed time, total length and the played part of the waveform.</summary>
    void UpdateSeekUi(TimeSpan? overridePos = null)
    {
        var pos = overridePos ?? CurrentPosition;
        var has = total > TimeSpan.Zero;
        SeekBar.IsEnabled = has; SeekBar.Opacity = has ? 1 : 0.4;
        PosText.Text = AudioTime.Format(has ? pos : TimeSpan.Zero);
        TotalText.Text = AudioTime.Format(total);
        Wave.Progress = has ? AudioTime.Fraction(pos, total) : 0;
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

    // ---- Renaming: the title above the transcript is a text box. Enter or "Save changes" behind it renames the note, Esc cancels. ----

    /// <summary>What the title box shows for a note: its title, or the whole name when it has no date part (see NoteFiles.RenameTarget).</summary>
    static string TitleFor(string name) => NoteNaming.IsAlreadyNamed(name) ? NoteNaming.TitleOf(name) : name;

    void TitleBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; CommitRename(); TranscriptBox.Focus(); }
        else if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; if (titleNote != null) TitleBox.Text = TitleFor(titleNote); NotesList.Focus(); }
    }

    /// <summary>Leaving the box saves nothing. Only an emptied title gets its text back.</summary>
    void TitleBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (titleNote != null && TitleBox.Text.Trim().Length == 0) TitleBox.Text = TitleFor(titleNote);
    }

    void Title_Changed(object sender, TextChangedEventArgs e) => UpdateSaveButtons();
    void TitleSave_Click(object sender, RoutedEventArgs e) => CommitRename();

    /// <summary>F2 in the list: straight to the title.</summary>
    void NotesList_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F2 && Selected != null) { e.Handled = true; BeginRename(); }
    }

    void NotesList_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject d) return;
        for (; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            {
                if (d is System.Windows.Controls.Primitives.ButtonBase) return;   // two quick clicks on the star
                if (d is ListBoxItem) { e.Handled = true; BeginRename(); return; }
            }
    }

    void BeginRename()
    {
        if (Selected == null || TitleBox.IsReadOnly) return;
        TitleBox.Focus(); TitleBox.SelectAll();
    }

    bool renaming;

    void CommitRename()
    {
        var old = titleNote;
        if (old == null || renaming || TitleBox.IsReadOnly) return;
        var input = TitleBox.Text.Trim();
        if (input.Length == 0 || input == TitleFor(old)) { TitleBox.Text = TitleFor(old); return; }   // nothing changed, or emptied: keep the name
        renaming = true;   // the list refresh below moves the focus; that must not commit a second time
        var name = old;
        try
        {
            var target = NoteFiles.RenameTarget(folder, old, input);
            if (target != old)
            {
                StopPlayback(); ReleaseAudioProbes();
                if (!NoteFiles.Rename(folder, old, target)) JotterMessage.Show(this, Strings.Get("NameExists"));
                else
                {
                    name = target;
                    if (shownNote == old) shownNote = name;   // an edited transcript stays in its box and is saved under the new name
                    if (titleNote == old) titleNote = name;
                    stars.Move(old, name);
                    if (editedNotes.Remove(old)) editedNotes.Add(name);   // keep asking before Re-transcribe replaces hand edits
                    unread.Rename(old, name);
                    if (NoteRow.Durations.TryRemove(old, out var length)) NoteRow.Durations[name] = length;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Renaming failed for " + old, ex);
            JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { renaming = false; }
        if (titleNote == old || titleNote == name) TitleBox.Text = TitleFor(name);   // before the list is rebuilt: the title is not an open edit any more
        var wasSelected = Selected == old;
        RefreshList();
        if (wasSelected) NotesList.SelectedItem = name;   // otherwise the user already went on to another note
        if (titleNote == old || titleNote == name) TitleBox.Text = TitleFor(name);
        _ = SyncNowAsync();
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } name) DeleteNote(name);
    }

    /// <summary>The bin of a list entry: deletes that note, which need not be the open one.</summary>
    void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: string name }) return;
        if (name == Selected && !DeleteBtn.IsEnabled) return;   // the open note is being re-transcribed or replaced right now
        DeleteNote(name);
    }

    /// <summary>Deletes a note after the usual question. The name is kept: the list can be refreshed while the question is open.</summary>
    void DeleteNote(string name)
    {
        try
        {
            if (stars.IsStarred(name)) { JotterMessage.Show(this, Strings.Get("StarredDelete")); return; }
        }
        catch (Exception ex)
        {
            Log.Error("Reading the stars failed", ex);
            JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (name == shownNote && !LeaveEdits()) return;   // only the open note has edits to lose
        if (settings.ConfirmDelete)
        {
            var dlg = new ConfirmWindow(Strings.Get("Delete"), Strings.Get("DeleteConfirm", name), Strings.Get("DeleteYes"), Strings.Get("Cancel")).OwnedBy(this);
            if (dlg.ShowDialog() != true) return;
            if (dlg.DontAskAgain)   // only a confirmed delete is remembered; "Cancel" never turns deleting into a no-op
            {
                settings.ConfirmDelete = false;
                try { settings.Save(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
            }
        }
        StopPlayback(); ReleaseAudioProbes();   // the list is set anew below, which ends playback of any note
        try
        {
            NoteFiles.Delete(folder, name, stars);
            if (shownNote == name) transcriptDirty = false;   // only now: if deleting fails, the edits are still saved
        }
        catch (Exception ex)
        {
            // E.g. the file is open in another program.
            Log.Error("Deleting failed for " + name, ex);
            JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        if (!LeaveEdits()) return;
        settings.Folder = dlg.FolderName;
        try { settings.Save(); } catch (Exception ex) { Log.Error("Saving the settings failed", ex); }   // the folder is used all the same; it is asked for again at the next start
        recordingCount = null;
        StopPlayback();
        SetTranscript(null, "");
        UpdateWatching();
        await ScanAndProcessAsync();
    }
}
