using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// Settings dialog with a menu on the left (general, files, tuning, transcription, online services with the
/// provider access below it). Works on a copy until OK is pressed. The window only lays out the controls; what they offer and
/// how they become settings is in <see cref="SettingsForm"/>.
/// </summary>
public partial class SettingsWindow : Window
{
    readonly SettingsForm form;
    public Settings Result => form.Result;

    readonly string modelsDir;
    readonly Func<(ISet<string> Used, bool Busy)> modelUse;
    readonly RunBenchmark? benchmark;
    readonly Action<DriveSettings>? driveSaved;
    readonly Button folderBrowse = new();
    readonly TextBlock cacheBadge = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), IsHitTestVisible = false };

    readonly ComboBox UiBox = new(), ThemeBox = new(), CloseBusyBox = new() { MinWidth = 220 }, SpeechBox = new(), ModelBox = new(), DeviceBox = new(), PruneUnitBox = new() { Width = 100 };
    readonly ComboBox MicrophoneBox = new(), QualityBox = new(), SampleRateBox = new(), BitRateBox = new();
    readonly CheckBox AutoBox = new(), CloseBox = new(), ActiveBox = new(), TrayStartBox = new(), BackupBox = new(), OriginalsInDriveBox = new(), PruneBox = new(), UpdateBox = new(), StrongerBox = new(), LlmBox = new(), ConfirmDeleteBox = new(), NormalizeBox = new(), TrimBox = new(), DeclickBox = new(), DenoiseBox = new(), SkipSilenceBox = new();
    readonly TextBox FolderBox = new() { IsReadOnly = true }, BackupFolderBox = new() { IsReadOnly = true };
    readonly TextBox PruneValueBox = new() { Width = 54, MaxLength = 4, TextAlignment = TextAlignment.Right, Margin = new Thickness(8, 0, 8, 0) };
    readonly CheckBox DeleteOldBox = new();
    readonly TextBox DeleteOldValueBox = new() { Width = 54, MaxLength = 4, TextAlignment = TextAlignment.Right, Margin = new Thickness(8, 0, 8, 0) };
    readonly ComboBox DeleteOldUnitBox = new() { Width = 100 };
    readonly StackPanel deleteOldPanel = new() { ClipToBounds = true, Margin = new Thickness(SettingsLayout.Indent, 0, 0, 0) };
    readonly TextBlock deleteOldNote = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 6) };
    DockPanel? backupFolderRow;
    TextBlock pruneWarning = null!, apiHint = null!, llmHint = null!;
    readonly ApiPage api;
    int accessPageIndex;

    readonly Func<string, Task<UpdateResult>>? checkNow;
    readonly UpdateInfo? available;
    readonly CheckBox UpdateCheckBox = new(), AutoUpdateBox = new(), PopupBox = new();
    readonly ComboBox ChannelBox = new() { MinWidth = 120 };
    TextBlock updateStatus = null!;
    Button updatePageBtn = null!;
    string? updatePageUrl;

    public SettingsWindow(Settings current, string modelsDir = "", Func<(ISet<string> Used, bool Busy)>? modelUse = null, UpdateInfo? available = null, Func<string, Task<UpdateResult>>? checkNow = null, Action<DriveSettings>? driveSaved = null, bool openDrive = false, bool openOnline = false, RunBenchmark? benchmark = null)
    {
        form = new SettingsForm(current);
        this.driveSaved = driveSaved;
        this.available = available; this.checkNow = checkNow;
        this.modelsDir = modelsDir;
        this.benchmark = benchmark;
        this.modelUse = modelUse ?? (() => (new HashSet<string>(), false));
        InitializeComponent();
        if (Theme.IsModern) ApplyModern();
        NoWhiteFlash.Apply(this);
        Loaded += (_, _) => DockToOwner();
        Title = Strings.Get("Settings");
        HeadText.Text = Title;
        CloseBtn.ToolTip = Strings.Get("SettingsClose");
        System.Windows.Automation.AutomationProperties.SetName(CloseBtn, Strings.Get("SettingsClose"));
        LogLink.Inlines.Add(Strings.Get("OpenLog"));
        VersionText.Text = Strings.Get("VersionLabel", VersionInfo.Text);
        VersionText.ToolTip = VersionText.Text;
        OkBtn.Content = Strings.Get("Ok");
        CancelBtn.Content = Strings.Get("Cancel");
        ToolTipService.SetShowDuration(Pages, 40000);

        api = new ApiPage(Result.Api, Result.FallbackMode);
        AddPage("PageGeneral", GeneralPage());
        AddPage("PageFiles", FilesPage());
        filesPageIndex = Nav.Items.Count - 1;
        AddPage("PageTuning", TuningPage());
        AddPage("PageTranscription", TranscriptionPage());
        AddPage("PageOnline", api);
        var onlinePageIndex = Nav.Items.Count - 1;
        AddPage("PageAccess", api.Access, sub: true);
        accessPageIndex = Nav.Items.Count - 1;
        AddPage("PageUpdates", UpdatesPage(), heading: "NavOther");
        AddPage("PageAbout", AboutPage.About());
        var aboutPageIndex = Nav.Items.Count - 1;
        AddPage("ReleaseNotes", AboutPage.ReleaseNotesPage());
        // The version in the corner leads to the About page.
        VersionText.Cursor = System.Windows.Input.Cursors.Hand;
        VersionText.MouseLeftButtonUp += (_, _) => ShowPage(aboutPageIndex);
        api.TranscribeChanged += UpdateApiHint;
        api.Changed += UpdateSublines;
        api.Changed += UpdateLlmHint;
        UpdateApiHint();
        UpdateLlmHint();
        UpdateSublines();
        UpdateEnabled();
        Nav.SelectedIndex = 0;
        if (openOnline) ShowPage(onlinePageIndex);
        if (openDrive)
        {
            // Opened from the cloud icon: straight to the Google Drive dialog (its button is on the files page).
            ShowPage(filesPageIndex);
            ContentRendered += (_, _) => { if (!driveOpened) { driveOpened = true; Drive_Click(this, new RoutedEventArgs()); } };
        }
    }

    /// <summary>
    /// The settings are a sheet on the right side of the main window: as high as its content, at its right edge. Without a
    /// visible owner (opened while the main window is hidden) the window keeps its own size in the middle of the screen.
    /// Runs when the window loads: the handle exists since the constructor (NoWhiteFlash), before the owner is known.
    /// </summary>
    void DockToOwner()
    {
        try
        {
            if (Owner is not { IsVisible: true } owner || owner.WindowState == WindowState.Minimized) return;
            if (owner.Content is not FrameworkElement root || PresentationSource.FromVisual(root)?.CompositionTarget is not { } target) return;
            if (root.ActualWidth < 300 || root.ActualHeight < 300) return;
            var corner = target.TransformFromDevice.Transform(root.PointToScreen(new Point(0, 0)));
            Width = Math.Min(Width, root.ActualWidth);
            Height = root.ActualHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = corner.X + root.ActualWidth - Width;
            Top = corner.Y;
        }
        catch (Exception ex) { Log.Error("Placing the settings sheet failed", ex); }
    }

    void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    int filesPageIndex;
    Panel? closeBusyRow;
    TextBlock? closeBusyLabel;
    bool driveOpened;

    void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (ListBoxItem item in Nav.Items) ((FrameworkElement)item.Tag).Visibility = item.IsSelected ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
    }

    /// <summary>Opens a page by its position in the menu.</summary>
    public void ShowPage(int index) => Nav.SelectedIndex = index;

    StackPanel GeneralPage()
    {
        var page = new StackPanel();
        page.Group(Strings.Get("GroupAppearance"));
        Fill(UiBox, SettingsForm.UiLanguages, Result.UiLanguage);
        page.Row(Strings.Get("UiLanguage"), UiBox);
        Fill(ThemeBox, SettingsForm.Themes, Result.Theme);
        page.Row(Strings.Get("Theme"), ThemeBox);
        page.Row(Strings.Get("Look"), LookChoice());

        page.Group(Strings.Get("GroupPlayer"));
        page.Check(SkipSilenceBox, Strings.Get("SkipSilence"), Strings.Get("SkipSilenceTip"));
        SkipSilenceBox.IsChecked = Result.SkipSilence;

        page.Group(Strings.Get("GroupStartTray"));
        page.Check(AutoBox, Strings.Get("RunAtStartup"));
        page.Check(CloseBox, Strings.Get("CloseToTray"));
        page.Check(ActiveBox, Strings.Get("TrayActive"), Strings.Get("Tip.TrayActive"), indent: SettingsLayout.Indent);
        Fill(CloseBusyBox, SettingsForm.CloseWhileBusyChoices, Result.CloseWhileBusy);
        closeBusyRow = Theme.IsModern ? new DockPanel() : new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(SettingsLayout.Indent, 4, 0, 4) };
        closeBusyLabel = new TextBlock { Text = Strings.Get("CloseBusySetting"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        if (Theme.IsModern)
        {
            closeBusyLabel.TextWrapping = TextWrapping.Wrap;
            DockPanel.SetDock(CloseBusyBox, Dock.Right);
            closeBusyRow.Children.Add(CloseBusyBox); closeBusyRow.Children.Add(closeBusyLabel);
        }
        else { closeBusyRow.Children.Add(closeBusyLabel); closeBusyRow.Children.Add(CloseBusyBox); }
        page.Own(closeBusyRow, SettingsLayout.Indent);
        page.Check(TrayStartBox, Strings.Get("StartInTray"), indent: SettingsLayout.Indent);
        AutoBox.IsChecked = PlatformServices.Autostart.IsEnabled();
        CloseBox.IsChecked = form.CloseToTray;
        ActiveBox.IsChecked = form.TrayActive;
        TrayStartBox.IsChecked = Result.StartInTray;
        CloseBox.Click += (_, _) => UpdateEnabled();
        ActiveBox.Click += (_, _) => UpdateEnabled();

        return page;
    }

    StackPanel UpdatesPage()
    {
        var page = new StackPanel();
        page.Group(Strings.Get("PageUpdates"));
        page.Check(UpdateCheckBox, Strings.Get("CheckForUpdates"));
        Fill(ChannelBox, SettingsForm.Channels, Result.UpdateChannel);
        var channelHelp = UiHelp.Icon([("Release", Strings.Get("ChannelReleaseTip")), ("Beta", Strings.Get("ChannelBetaTip")), ("Alpha", Strings.Get("ChannelAlphaTip"))]);
        page.Choice(ChannelBox, Strings.Get("UpdateChannel"), channelHelp, SettingsLayout.Indent);
        page.Check(AutoUpdateBox, Strings.Get("AutoUpdate"), indent: SettingsLayout.Indent);
        page.Check(PopupBox, Strings.Get("UpdatePopup"), indent: SettingsLayout.Indent);
        UpdateCheckBox.IsChecked = Result.CheckForUpdates;
        AutoUpdateBox.IsChecked = form.AutoUpdate;
        PopupBox.IsChecked = Result.UpdatePopup;
        UpdateCheckBox.Click += (_, _) => UpdateEnabled();
        var now = new Button { Content = Strings.Get("CheckNow"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
        updatePageBtn = new Button { Content = Strings.Get("UpdateOpenPage"), Padding = new Thickness(8, 2, 8, 2), Visibility = Visibility.Collapsed };
        updatePageBtn.Click += (_, _) => OpenUpdatePage();
        now.Click += async (_, _) => await CheckNowAsync(now);
        now.IsEnabled = checkNow != null;
        page.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { now, updatePageBtn } });
        updateStatus = page.Note("", "Accent");
        if (VersionInfo.IsDebug) page.Note(Strings.Get("UpdateDebugNote"));   // visible, not a tooltip: this build only reports updates
        ShowUpdate(available);
        return page;
    }

    void ShowUpdate(UpdateInfo? u)
    {
        updatePageUrl = u?.PageUrl;
        updateStatus.Foreground = SettingsLayout.Res("Accent");
        updateStatus.Text = u == null ? "" : Strings.Get("UpdateAvailable", u.Version);
        updatePageBtn.Visibility = u == null ? Visibility.Collapsed : Visibility.Visible;
    }

    void OpenUpdatePage()
    {
        if (updatePageUrl == null) return;
        try { PlatformServices.Windows.OpenUrl(updatePageUrl); }
        catch (Exception ex) { Log.Error("Could not open the release page", ex); }
    }

    async Task CheckNowAsync(Button b)
    {
        b.IsEnabled = false;
        updateStatus.Text = Strings.Get("UpdateChecking");
        try
        {
            var (text, failed, update) = SettingsForm.UpdateStatus(await checkNow!(Pick(ChannelBox)));
            ShowUpdate(update);
            if (failed) updateStatus.Foreground = SettingsLayout.Res("Danger");   // errors in red
            updateStatus.Text = text;
        }
        finally { b.IsEnabled = true; }
    }

    StackPanel FilesPage()
    {
        var page = new StackPanel();
        page.Group(Strings.Get("AudioFolder"));
        ShowFolder();
        folderBrowse.Content = Strings.Get("Browse");
        folderBrowse.Click += Browse_Click;
        cacheBadge.Text = Strings.Get("CacheOnly"); cacheBadge.Foreground = SettingsLayout.Res("Muted");
        page.Own(SettingsLayout.WithButton(new Grid { Children = { FolderBox, cacheBadge } }, folderBrowse));
        UpdateCacheBadge();
        var drive = new Button { Content = Strings.Get("DriveButton"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 6, 0, 0) };
        drive.Click += Drive_Click;
        page.Own(drive);
        page.Check(ConfirmDeleteBox, Strings.Get("ConfirmDelete"));
        ConfirmDeleteBox.IsChecked = Result.ConfirmDelete;

        // "Delete old recordings": the period and what happens to them fade in under the switch.
        page.Check(DeleteOldBox, Strings.Get("DeleteOld"));
        DeleteOldBox.IsChecked = Result.DeleteOld;
        DeleteOldValueBox.Text = Result.DeleteOldValue.ToString();
        Fill(DeleteOldUnitBox, SettingsForm.DeleteOldUnits, Result.DeleteOldUnit);
        System.Windows.Automation.AutomationProperties.SetName(DeleteOldValueBox, Strings.Get("DeleteOldThan"));
        System.Windows.Automation.AutomationProperties.SetName(DeleteOldUnitBox, Strings.Get("DeleteOldThan"));
        deleteOldNote.Foreground = SettingsLayout.Res("Danger");
        deleteOldPanel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 2),
            Children = { new TextBlock { Text = Strings.Get("DeleteOldThan"), VerticalAlignment = VerticalAlignment.Center }, DeleteOldValueBox, DeleteOldUnitBox }
        });
        deleteOldPanel.Children.Add(deleteOldNote);
        page.Children.Add(deleteOldPanel);
        ShowDeleteOld(animate: false);
        DeleteOldBox.Click += (_, _) => ShowDeleteOld(animate: true);
        // 1 day to 3 years: a larger number is brought back as soon as the field is left or the unit changes.
        DeleteOldValueBox.LostFocus += (_, _) => ClampDeleteOld();
        DeleteOldUnitBox.SelectionChanged += (_, _) => ClampDeleteOld();

        page.Group(Strings.Get("GroupBackup"));
        page.Check(BackupBox, Strings.Get("BackupOriginals"), Strings.Get("BackupOriginalsTip"));
        var backupBrowse = new Button { Content = Strings.Get("Browse") };
        backupBrowse.Click += BackupBrowse_Click;
        backupFolderRow = SettingsLayout.WithButton(BackupFolderBox, backupBrowse);
        backupFolderRow.Margin = new Thickness(SettingsLayout.Indent, 3, 0, 3);
        page.Own(backupFolderRow, SettingsLayout.Indent);
        page.Check(OriginalsInDriveBox, Strings.Get("OriginalsInDrive"), Strings.Get("OriginalsInDriveTip"), SettingsLayout.Indent);

        PruneBox.Content = Theme.IsModern ? new TextBlock { Text = Strings.Get("PruneBackups"), TextWrapping = TextWrapping.Wrap, MaxWidth = 190 } : Strings.Get("PruneBackups");
        PruneBox.VerticalAlignment = VerticalAlignment.Center;
        PruneValueBox.Text = Result.BackupPruneValue.ToString();
        Fill(PruneUnitBox, SettingsForm.PruneUnits, Result.BackupPruneUnit);
        page.Own(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(SettingsLayout.Indent, 4, 0, 2), Children = { PruneBox, PruneValueBox, PruneUnitBox } }, SettingsLayout.Indent);
        pruneWarning = page.Note(Strings.Get("PruneWarning"), "Danger", SettingsLayout.Indent);

        BackupBox.IsChecked = Result.BackupOriginals;
        OriginalsInDriveBox.IsChecked = Result.OriginalsInDrive;
        PruneBox.IsChecked = Result.BackupPrune;
        BackupBox.Click += (_, _) => UpdateEnabled();
        PruneBox.Click += (_, _) => UpdateEnabled();
        BackupFolderBox.Text = form.BackupFolderText;
        return page;
    }

    /// <summary>How recordings are made on this PC, and what happens to every new one.</summary>
    StackPanel TuningPage()
    {
        var page = new StackPanel();
        page.Group(Strings.Get("GroupRecording"));
        Fill(MicrophoneBox, form.SavedMicrophones, Result.Microphone);
        _ = LoadMicrophones();
        page.Row(Strings.Get("Microphone"), MicrophoneBox);
        page.Row(Strings.Get("SoundQuality"), QualityBox, Strings.Get("Tip.SoundQuality"));
        Fill(SampleRateBox, SettingsForm.SampleRates, Result.RecordSampleRate.ToString());
        page.Row(Strings.Get("SampleRate"), SampleRateBox);
        Fill(BitRateBox, SettingsForm.BitRates, Result.RecordBitRate.ToString());
        page.Row(Strings.Get("BitRate"), BitRateBox);
        sizeNote = page.Note("", "Accent");
        ShowQuality();
        // The level sets both values below it; changing one of them by hand shows "Custom".
        QualityBox.SelectionChanged += (_, _) =>
        {
            if (showingQuality || QualityBox.SelectedItem == null) return;
            var level = RecordingFormat.Levels.FirstOrDefault(l => l.Id == Pick(QualityBox));
            if (level.Id == null) return;
            showingQuality = true;
            Select(SampleRateBox, level.SampleRate.ToString()); Select(BitRateBox, level.BitRate.ToString());
            showingQuality = false;
            ShowQuality();
        };
        SampleRateBox.SelectionChanged += (_, _) => ShowQuality();
        BitRateBox.SelectionChanged += (_, _) => ShowQuality();

        page.Group(Strings.Get("GroupProcessing"));
        page.Check(DenoiseBox, Strings.Get("DenoiseAudio"), Strings.Get("DenoiseAudioTip"));
        DenoiseBox.IsChecked = Result.DenoiseAudio;
        page.Check(DeclickBox, Strings.Get("DeclickAudio"), Strings.Get("DeclickAudioTip"));
        DeclickBox.IsChecked = Result.DeclickAudio;
        page.Check(TrimBox, Strings.Get("TrimSilence"));
        TrimBox.IsChecked = Result.TrimSilence;
        page.Check(NormalizeBox, Strings.Get("NormalizeAudio"));
        NormalizeBox.IsChecked = Result.NormalizeAudio;
        return page;
    }

    /// <summary>Fills the microphone list once the system has answered; what was chosen in the meantime stays chosen.</summary>
    async Task LoadMicrophones()
    {
        var items = await form.LoadMicrophonesAsync(PlatformServices.Windows.Recorder);
        var chosen = Pick(MicrophoneBox);
        MicrophoneBox.Items.Clear();
        Fill(MicrophoneBox, items, chosen);
    }

    bool showingQuality;
    TextBlock sizeNote = null!;

    /// <summary>The level that fits the two values, and what an hour takes with them.</summary>
    void ShowQuality()
    {
        if (showingQuality) return;
        showingQuality = true;
        var level = RecordingFormat.LevelOf(int.Parse(Pick(SampleRateBox)), int.Parse(Pick(BitRateBox)));
        QualityBox.Items.Clear();
        Fill(QualityBox, SettingsForm.SoundLevels(level), level);
        showingQuality = false;
        sizeNote.Text = SettingsForm.SizeNote(int.Parse(Pick(BitRateBox)));
    }

    static void Select(ComboBox box, string code) => box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == code);

    StackPanel TranscriptionPage()
    {
        var page = new StackPanel();
        var gpu = PlatformServices.Gpu.Detect();

        page.Group(Strings.Get("GroupSpeech"));
        Fill(SpeechBox, SettingsForm.SpeechLanguages, Result.SpeechLanguage);
        page.Row(Strings.Get("SpeechLanguage"), SpeechBox);
        Fill(ModelBox, SettingsForm.SpeechModels, Result.WhisperModel);
        page.Row(Strings.Get("WhisperModel"), ModelBox, Strings.Get("Tip.WhisperModel"));
        page.Note(SettingsForm.HardwareNote(gpu), indent: SettingsLayout.LabelWidth);
        Fill(DeviceBox, SettingsForm.Devices, Result.WhisperDevice);
        page.Row(Strings.Get("WhisperDevice"), DeviceBox, Strings.Get("Tip.WhisperDevice"));
        page.Check(StrongerBox, Strings.Get("RetranscribeStronger"), Strings.Get("Tip.RetranscribeStronger"));
        StrongerBox.IsChecked = Result.RetranscribeStronger;
        apiHint = page.Note("", "Accent");

        page.Group(Strings.Get("GroupModels"));
        page.Check(LlmBox, Strings.Get("UseLlm"));
        LlmBox.IsChecked = Result.UseLlm;
        llmHint = page.Note("", "Accent");
        page.Check(UpdateBox, Strings.Get("CheckModelUpdates"));
        UpdateBox.IsChecked = Result.CheckModelUpdates;
        var models = new Button { Content = Strings.Get("ModelsButton") };
        models.Click += (_, _) => new ModelsWindow(modelsDir, modelUse).OwnedBy(this).ShowDialog();
        var measure = new Button { Content = Strings.Get("BenchmarkButton"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = benchmark != null };
        measure.Click += (_, _) => new BenchmarkWindow(new BenchmarkForm(modelsDir, gpu, Pick(DeviceBox), benchmark!), modelsDir, modelUse).OwnedBy(this).ShowDialog();
        page.Own(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0), Children = { models, measure } });
        return page;
    }

    static void Fill(ComboBox box, (string Code, string Label)[] items, string selected)
    {
        foreach (var (code, label) in items)
        {
            var item = new ComboBoxItem { Content = label, Tag = code };
            box.Items.Add(item);
            if (code == selected) box.SelectedItem = item;
        }
        if (box.SelectedItem == null) box.SelectedIndex = 0;
    }

    static string Pick(ComboBox box) => (string)((ComboBoxItem)box.SelectedItem).Tag;

    /// <summary>Greys out what depends on a switched-off option.</summary>
    void UpdateEnabled()
    {
        var on = SettingsForm.Enabled(CloseBox.IsChecked == true, ActiveBox.IsChecked == true, UpdateCheckBox.IsChecked == true, BackupBox.IsChecked == true, PruneBox.IsChecked == true);
        ActiveBox.IsEnabled = TrayStartBox.IsEnabled = on.TrayOptions;
        if (closeBusyRow != null)
        {
            closeBusyRow.IsEnabled = on.CloseWhileBusy;
            closeBusyLabel!.Opacity = closeBusyRow.IsEnabled ? 1 : 0.4;   // greyed like the check boxes (their theme style dims to 0.4)
        }
        ChannelBox.IsEnabled = PopupBox.IsEnabled = on.UpdateOptions;
        AutoUpdateBox.IsEnabled = on.AutoUpdate;
        if (backupFolderRow == null) return;
        backupFolderRow.IsEnabled = OriginalsInDriveBox.IsEnabled = on.BackupOptions;
        PruneValueBox.IsEnabled = PruneUnitBox.IsEnabled = on.PruneOptions;
        pruneWarning.Visibility = on.PruneOptions ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Shows or hides the period and the note under "Delete old recordings", softly. The note says what happens with the options
    /// as they are right now (with Google Drive: on all devices), so this is also called when the Drive settings changed.
    /// </summary>
    void ShowDeleteOld(bool animate)
    {
        deleteOldNote.Text = form.DeleteOldNote;
        var on = DeleteOldBox.IsChecked == true;
        deleteOldPanel.IsEnabled = on;   // hidden controls take no keyboard focus
        if (!animate)
        {
            deleteOldPanel.BeginAnimation(MaxHeightProperty, null); deleteOldPanel.BeginAnimation(OpacityProperty, null);
            deleteOldPanel.MaxHeight = on ? double.PositiveInfinity : 0;
            deleteOldPanel.Opacity = on ? 1 : 0;
            return;
        }
        if (double.IsInfinity(deleteOldPanel.MaxHeight)) deleteOldPanel.MaxHeight = deleteOldPanel.ActualHeight;   // a move needs a real height to start from
        var height = 0.0;
        if (on)
        {
            var room = new Size(deleteOldPanel.ActualWidth > 0 ? deleteOldPanel.ActualWidth : 460, double.PositiveInfinity);
            foreach (UIElement child in deleteOldPanel.Children) { child.Measure(room); height += child.DesiredSize.Height; }
        }
        SoftMove.To(deleteOldPanel, MaxHeightProperty, height, SoftMove.Time);
        SoftMove.To(deleteOldPanel, OpacityProperty, on ? 1 : 0, SoftMove.Time);
    }

    void ClampDeleteOld()
    {
        if (DeleteOldUnitBox.SelectedItem == null) return;
        if (SettingsForm.DeleteOldPeriod(DeleteOldValueBox.Text, Pick(DeleteOldUnitBox)) is { } n && n.ToString() != DeleteOldValueBox.Text.Trim()) DeleteOldValueBox.Text = n.ToString();
    }

    void BackupBrowse_Click(object sender, RoutedEventArgs e)
    {
        var start = OriginalBackup.ResolveFolder(Result.BackupFolder, Result.Folder);
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = start != null && Directory.Exists(start) ? start : null };
        if (dlg.ShowDialog(this) == true) { Result.BackupFolder = dlg.FolderName; BackupFolderBox.Text = form.BackupFolderText; }
    }

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(Result.Folder) ? Result.Folder : null };
        if (dlg.ShowDialog(this) == true) { Result.Folder = dlg.FolderName; ShowFolder(); }
    }

    /// <summary>With an online backend switched on, the local model/device settings only apply to the fallback; say so.</summary>
    void UpdateApiHint()
    {
        var provider = api.TranscribeProvider;
        apiHint.Visibility = provider == null ? Visibility.Collapsed : Visibility.Visible;
        StrongerBox.IsEnabled = provider == null || api.SendsLongOnly;   // with everything online, the local model only stands in
        if (provider != null) apiHint.Text = Strings.Get(api.SendsLongOnly ? "ApiLongOnlyHint" : "ApiOverridesLocal", ApiProviders.Get(provider).Name);
    }

    /// <summary>With titles and corrections from an online service, the local AI has nothing to decide: greyed out with the reason, its value stays.</summary>
    void UpdateLlmHint()
    {
        var provider = api.TextProvider;
        LlmBox.IsEnabled = provider == null;
        llmHint.Text = provider == null ? "" : ApiForm.LocalAiNote(provider, LlmBox.IsChecked == true, api.FallbackMode);
        llmHint.Visibility = provider == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A long path is shortened in the middle ("C:\Users\…\Audio Notes") so its end stays readable; the tooltip has all of it.</summary>
    void ShowFolder()
    {
        var path = Result.Folder;
        FolderBox.Text = SettingsForm.ShortPath(path);
        FolderBox.ToolTip = path.Length > 0 ? path : null;
        UpdateSublines();
    }

    /// <summary>A small "Cache only" mark inside the audio folder field while Google Drive is on.</summary>
    void UpdateCacheBadge()
    {
        cacheBadge.Visibility = Result.Drive.Usable ? Visibility.Visible : Visibility.Collapsed;
        FolderBox.Padding = new Thickness(6, 3, Result.Drive.Usable ? 90 : 6, 3);
    }

    void Drive_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new DriveSettingsWindow(Result.Drive, Result.Folder).OwnedBy(this);
        if (dlg.ShowDialog() != true) return;
        Result.Drive = dlg.Result;
        UpdateCacheBadge();
        ShowDeleteOld(animate: true);   // with Drive the old recordings go on all devices: the note says so
        driveSaved?.Invoke(dlg.Result.Clone());   // saved at once: the sign-in must not be lost if this window is cancelled
    }

    void Log_Click(object sender, RoutedEventArgs e) => LogOpener.Open();

    void Ok_Click(object sender, RoutedEventArgs e)
    {
        // First the page that can refuse (missing key, no consent to send data): nothing else has been changed then.
        if (!api.TryApply(this, () => ShowPage(accessPageIndex))) return;
        Result.Api = api.Result;
        Result.FallbackMode = api.FallbackMode;
        form.Apply(new SettingsChoices(
            UiLanguage: Pick(UiBox), Theme: Pick(ThemeBox), Look: PickedLook,
            CloseToTray: CloseBox.IsChecked == true, TrayActive: ActiveBox.IsChecked == true, StartInTray: TrayStartBox.IsChecked == true, CloseWhileBusy: Pick(CloseBusyBox),
            ConfirmDelete: ConfirmDeleteBox.IsChecked == true,
            NormalizeAudio: NormalizeBox.IsChecked == true, TrimSilence: TrimBox.IsChecked == true, DeclickAudio: DeclickBox.IsChecked == true, DenoiseAudio: DenoiseBox.IsChecked == true, SkipSilence: SkipSilenceBox.IsChecked == true,
            BackupOriginals: BackupBox.IsChecked == true, OriginalsInDrive: OriginalsInDriveBox.IsChecked == true,
            BackupPrune: PruneBox.IsChecked == true, BackupPruneValue: PruneValueBox.Text, BackupPruneUnit: Pick(PruneUnitBox),
            DeleteOld: DeleteOldBox.IsChecked == true, DeleteOldValue: DeleteOldValueBox.Text, DeleteOldUnit: Pick(DeleteOldUnitBox),
            SpeechLanguage: Pick(SpeechBox), WhisperModel: Pick(ModelBox), WhisperDevice: Pick(DeviceBox), RetranscribeStronger: StrongerBox.IsChecked == true,
            UseLlm: LlmBox.IsChecked == true, CheckModelUpdates: UpdateBox.IsChecked == true,
            CheckForUpdates: UpdateCheckBox.IsChecked == true, UpdateChannel: Pick(ChannelBox),
            AutoUpdate: AutoUpdateBox.IsChecked == true, UpdatePopup: PopupBox.IsChecked == true,
            Microphone: Pick(MicrophoneBox), RecordSampleRate: int.Parse(Pick(SampleRateBox)), RecordBitRate: int.Parse(Pick(BitRateBox))));
        try { PlatformServices.Autostart.Set(AutoBox.IsChecked == true); }
        catch (Exception ex) { Log.Error("Run at startup could not be changed", ex); JotterMessage.Show(this, ex.Message, "Jotter", MessageBoxButton.OK); }
        DialogResult = true;
    }
}
