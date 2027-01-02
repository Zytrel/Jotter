using Avalonia.Platform.Storage;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The main window on Linux, drawn with Avalonia: the same window as Jotter.App/MainWindow.xaml.cs, member by member. It only shows and passes on: what Jotter does is in <see cref="MainPresenter"/> (Jotter.Desktop),
/// which tells this window what to show through <see cref="IMainView"/>.
/// </summary>
public partial class MainWindow : Window, IMainView
{
    readonly MainPresenter presenter;

    /// <param name="settings">The settings the app has loaded at its start (for the theme); the window does not read the file a second time.</param>
    /// <param name="platform">Tests: stand-ins for parts of the computer (the model helper, the tray). The app leaves it out.</param>
    /// <param name="dataDir">Tests: where this window keeps its own files, away from the user's. The app leaves it out.</param>
    public MainWindow(Settings settings, IDesktopPlatform? platform = null, string? dataDir = null)
    {
        presenter = new MainPresenter(this, platform ?? PlatformServices.Linux, new AvaloniaUiThread(), settings, dataDir);   // before the controls: their events go to it
        Look.UseLook(settings.Look);
        InitializeComponent();
        RefreshSign.RenderTransform = new RotateTransform();
        ApplyLook();
        ApplyListWidth(presenter.ListWidth);
        SizeChanged += (_, _) => { ListColumn.MaxWidth = MaxListWidth(); if (ListColumn.ActualWidth > MaxListWidth()) ApplyListWidth(MaxListWidth()); };
        Marks.Attach(TranscriptBox);
        Heard.Attach(TranscriptBox);
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty || e.Property == WindowStateProperty) UpdateAnimations(); };
        Opened += Window_Opened;
        Closing += Window_Closing;
        Closed += Window_Closed;
        // Ahead of the control that has the focus, as on Windows.
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
        SearchBox.AddHandler(KeyDownEvent, Search_KeyDown, RoutingStrategies.Tunnel);
        TitleBox.AddHandler(KeyDownEvent, TitleBox_KeyDown, RoutingStrategies.Tunnel);
        NotesList.AddHandler(KeyDownEvent, NotesList_KeyDown, RoutingStrategies.Tunnel);
        SearchBox.OnText(Search_Changed);
        TitleBox.OnText(() => presenter.TitleChanged());
        TranscriptBox.OnText(() => presenter.TranscriptChanged());
        TitleBox.LostFocus += (_, _) => presenter.TitleLostFocus();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, Window_DragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, Window_Drop, RoutingStrategies.Bubble, handledEventsToo: true);
        presenter.Init();
    }

    // ---- What the app asks for from outside the window (App.xaml.cs) ----

    public void ShowFromTray() => presenter.ShowFromTray();
    /// <summary>Asked to end from outside (the installer): cancels a run, waits for it to finish cleanly and closes.</summary>
    public Task QuitAsync() => presenter.QuitAsync();
    /// <summary>Closes the app for good (used after an unexpected error), ignoring the tray option.</summary>
    public void ExitNow() => presenter.ExitNow();

    // ---- The window ----

    bool IMainView.IsVisible => IsVisible;
    bool IMainView.HasOpenDialog => OwnedWindows.Count > 0 || SheetHost.IsVisible;

    void IMainView.ShowWindow(bool activate)
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (activate) Activate();
    }

    void IMainView.HideWindow() => Hide();
    void IMainView.CloseWindow() => Close();
    void IMainView.ShutdownApp() => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();

    bool loaded;
    async void Window_Opened(object? sender, EventArgs e)
    {
        if (loaded) return;   // it opens again when it comes back from the tray
        loaded = true;
        await presenter.LoadedAsync();
    }

    void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (closeAnswered) return;
        if (closePending) { e.Cancel = true; return; }   // a recording is being saved: the window closes by itself then
        if (ListColumn.ActualWidth > 0 && Math.Abs(presenter.ListWidth - ListColumn.ActualWidth) > 1) presenter.SaveListWidth(ListColumn.ActualWidth);
        var mayClose = presenter.ClosingAsync();
        // Without a question the answer is there already; one that has to be asked first closes the window afterwards.
        if (mayClose.IsCompleted) { e.Cancel = !mayClose.GetAwaiter().GetResult(); return; }
        e.Cancel = true;
        _ = CloseAfterAsync(mayClose);
    }

    bool closeAnswered, closePending;

    async Task CloseAfterAsync(Task<bool> mayClose)
    {
        closePending = true;
        try { if (!await mayClose) return; } finally { closePending = false; }
        closeAnswered = true;
        try { Close(); } finally { closeAnswered = false; }
    }

    void Window_Closed(object? sender, EventArgs e) => presenter.Closed();

    /// <summary>Applies the current UI language to all static texts.</summary>
    void IMainView.ApplyLanguage()
    {
        rebuildRows = true;
        header = null;   // the next header is drawn in any case: it carries texts of its own (settings button, "no folder")
        UpdatePlayButton();
        RetranscribeText.Text = Strings.Get("Retranscribe");
        TranscriptSaveBtn.Content = TitleSaveBtn.Content = Strings.Get("SaveChanges");
        RestoreAudio.Tip(Strings.Get("RestoreAudio"));
        AutomationProperties.SetName(RestoreAudio, Strings.Get("RestoreAudio"));
        DeleteBtn.Tip(Strings.Get("Delete"));
        AutomationProperties.SetName(DeleteBtn, Strings.Get("Delete"));
        BackBtn.Tip(Strings.Get("Back5")); ForwardBtn.Tip(Strings.Get("Forward5"));
        SpeedBtn.Tip(Strings.Get("PlaybackSpeed"));
        AutomationProperties.SetName(SpeedBtn, Strings.Get("PlaybackSpeed"));
        UpdateSpeedButton();
        InfoBtn.Tip(Strings.Get("NoteInfo"));
        AutomationProperties.SetName(InfoBtn, Strings.Get("NoteInfo"));
        ListHeader.Text = Strings.Get("ListTitle").ToUpper(System.Globalization.CultureInfo.CurrentUICulture);
        SearchHint.Text = Strings.Get("SearchHint");
        AutomationProperties.SetName(SearchBox, Strings.Get("SearchHint"));
        AutomationProperties.SetName(TitleBox, Strings.Get("NoteTitle"));
        AutomationProperties.SetName(TranscriptBox, Strings.Get("Transcript"));
        AutomationProperties.SetName(DraftBox, Strings.Get("Transcript"));
        DraftNote.Text = Strings.Get("DraftNote");
        StarFilter.Tip(Strings.Get("StarredOnly"));
        AutomationProperties.SetName(StarFilter, Strings.Get("StarredOnly"));
        NoResults.Text = Strings.Get(listReading ? "ListReading" : "NoNotesFound");
        EmptyText.Text = Strings.Get("NoNoteSelected");
        BarUndo.Content = Strings.Get("Undo");
        Name(AddAudioBtn, "AddAudio"); Name(RecordBtn, "StartRecording"); Name(RecordDiscardBtn, "DiscardChanges"); Name(RecordStopBtn, "StopRecording");
        void Name(Button button, string key)
        {
            button.Tip(Strings.Get(key));
            AutomationProperties.SetName(button, Strings.Get(key));
        }
        ApplyLookLanguage();
        if (recordingShown is { } r) ShowRecording(r);
        UpdateThemeButton();
    }

    void IMainView.ApplyTheme(string theme, string look, AppColors? colors)
    {
        Look.Apply(theme, look, colors);
        ApplyLook();
        UpdateThemeButton();
    }

    static readonly Geometry SunShape = Geometry.Parse(
        "M11.2,8 A3.2,3.2 0 1 1 4.8,8 A3.2,3.2 0 1 1 11.2,8 M8,0.8 V2.2 M8,13.8 V15.2 M0.8,8 H2.2 M13.8,8 H15.2 M2.9,2.9 L3.9,3.9 M12.1,12.1 L13.1,13.1 M2.9,13.1 L3.9,12.1 M12.1,3.9 L13.1,2.9");
    static readonly Geometry MoonShape = Geometry.Parse("M13.5,9.6 A6,6 0 0 1 6.4,2.5 A6,6 0 1 0 13.5,9.6 Z");

    /// <summary>The button shows where a click leads: the sun in the dark theme, the moon in the light one.</summary>
    void UpdateThemeButton()
    {
        ThemeIcon.Data = Look.IsDark ? SunShape : MoonShape;
        ThemeBtn.Tip(SettingsForm.ThemeName(presenter.NextTheme(Look.SystemIsDark)));
        AutomationProperties.SetName(ThemeBtn, Strings.Get("Theme"));
    }

    /// <summary>Switches between light and dark; a theme in colors comes back with the next click.</summary>
    void Theme_Click(object? sender, RoutedEventArgs e) => presenter.SwitchTheme(Look.SystemIsDark);

    async void Settings_Click(object? sender, RoutedEventArgs e) => await presenter.OpenSettingsAsync(false);

    /// <summary>The folder symbol and the path: opens the audio folder in Explorer; without a folder, the dialog to choose one.</summary>
    void Folder_Click(object? sender, PointerReleasedEventArgs e) { if (e.InitialPressMouseButton == MouseButton.Left) presenter.OpenFolder(); }

    /// <summary>The cloud icon: Settings, straight to the Google Drive dialog.</summary>
    async void DriveCloud_Click(object? sender, PointerReleasedEventArgs e) { if (e.InitialPressMouseButton == MouseButton.Left) await presenter.OpenSettingsAsync(true); }

    /// <summary>Ctrl+S: what the two "Save changes" buttons do. Ctrl+F: to the search box.</summary>
    async void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || recordingShown != null || SheetHost.IsVisible) return;
        if (e.Key == Key.S) { e.Handled = true; await presenter.SaveEditsAsync(); return; }
        if (e.Key != Key.F) return;
        e.Handled = true;
        SearchBox.Focus(); SearchBox.SelectAll();
    }

    /// <summary>The window can be seen: neither hidden in the tray nor minimized. </summary>
    bool Showing => IsVisible && WindowState != WindowState.Minimized;
    bool Animated => Showing && Motion.Enabled;

    /// <summary>Stops the endless animations while nobody can see them and picks them up again when the window comes back.</summary>
    void UpdateAnimations()
    {
        if (lights is { } l) ShowLights(l.Cpu, l.Gpu, l.Cloud);
        UpdatePlayPulse();
        UpdateRecordPulse();
        FollowPlayback();
    }

    // ---- Width of the note list: the divider moves it, the search box above follows it ----
    const double MinListWidth = 260;

    /// <summary>The list may take at most about half the window, so the name in the middle of the bar keeps its place.</summary>
    double MaxListWidth() => Bounds.Width <= 0 ? 1000 : Math.Max(MinListWidth, (Bounds.Width + 16) / 2 - 60);   // before the first layout there is no window width yet

    internal ColumnDefinition ListColumn => BodyGrid.ColumnDefinitions[0];
    ColumnDefinition HeaderListColumn => HeaderGrid.ColumnDefinitions[0];

    void ApplyListWidth(double width)
    {
        width = Math.Clamp(width, MinListWidth, MaxListWidth());
        ListColumn.Width = new GridLength(width);
        ListColumn.MaxWidth = MaxListWidth();
        HeaderListColumn.Width = new GridLength(Math.Max(120, width - 16));   // the bar has 16 px padding; the box ends 16 px before the list does
    }

    /// <summary>While dragging (and when the window is resized) the search box above keeps the width of the list.</summary>
    void ListPanel_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        HeaderListColumn.Width = new GridLength(Math.Max(120, ListPanel.Bounds.Width - 16));
        UpdateSearchWidth();
    }

    /// <summary>The search box is as wide as the list (16 px margin on both sides).</summary>
    void UpdateSearchWidth()
    {
        SearchBar.Width = Math.Max(120, ListPanel.Bounds.Width - 32);
    }

    void ListSplitter_DragCompleted(object? sender, VectorEventArgs e)
    {
        ApplyListWidth(ListColumn.ActualWidth);
        presenter.SaveListWidth(ListColumn.ActualWidth);
    }

    // ---- Header ----

    HeaderState? header;

    void IMainView.ShowHeader(HeaderState h)
    {
        if (h == header) return;   // asked for far more often than anything changes; measuring the folder text is the costly part
        header = h;
        if ((DriveCloudHost.IsVisible) != h.DriveShown)
        {
            DriveCloudHost.IsVisible = h.DriveShown;
            DriveIcons.UpdateLayout();
        }
        DriveCloud.Follow(Sign.StrokeProperty, h.DriveFailed ? "Danger" : "StatusOn");
        DriveCloudAlert.IsVisible = h.DriveFailed;
        DriveCloudHost.Tip(h.DriveTip);
        DriveRefresh.Tip(h.RefreshTip);
        FitFolder();
        FolderText.Tip(h.FolderTip);
        SettingsBtn.Tip(Strings.Get("Settings"));
        AutomationProperties.SetName(SettingsBtn, Strings.Get("Settings"));
        CountText.Text = h.Count.ToString();
        CountText.Tip(h.CountTip);
        FitListHead();
        StatusText.Text = h.Status;
    }

    void FolderHost_SizeChanged(object? sender, SizeChangedEventArgs e) => FitFolder();

    /// <summary>Shows the complete folder path when it fits; otherwise cuts the beginning ("...\parent\folder") as far as needed.</summary>
    void FitFolder()
    {
        if (header?.Folder is not { } folder) { FolderText.Text = Strings.Get("FolderNone"); return; }
        double avail = FolderHost.Bounds.Width - DriveIcons.Bounds.Width;
        FolderText.Text = FolderDisplay.Shorten(folder, p => p, t => avail <= 0 || TextWidth(FolderText, t) <= avail);   // the folder symbol in front says what it is
    }

    /// <summary>How wide the text would be in this TextBlock.</summary>
    static double TextWidth(TextBlock block, string? text) => new FormattedText(text ?? "", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(block.FontFamily, block.FontStyle, block.FontWeight), block.FontSize, Brushes.Black).Width;

    int unreadCount;

    /// <summary>
    /// The head of the list in the look "Classic": where heading and filters do not fit side by side, "Unread 3" becomes its
    /// dot and the number; where that is not enough, the heading goes and leaves the number of recordings.
    /// </summary>
    void FitListHead()
    {
        const double PillAround = 8 + 2 + 20 + 13;   // around the text of "Unread": margin, outline, padding, dot
        string full = Strings.Get("UnreadCount", unreadCount), number = unreadCount.ToString();
        double room = ListHead.Bounds.Width - AddAudioBtn.DesiredSize.Width - LongFilter.DesiredSize.Width - StarFilter.DesiredSize.Width - PillAround;
        double heading = TextWidth(ListHeader, ListHeader.Text) + 8 + TextWidth(CountText, CountText.Text) + 2;   // 2: rounding
        bool fits(string unread) => ListHead.Bounds.Width <= 0 || heading + TextWidth(UnreadText, unread) <= room;
        bool wide = fits(full), withHeading = wide || fits(number);
        UnreadText.Text = wide ? full : number;
        UnreadFilter.Tip(wide ? null : full);
        ListHeader.IsVisible = withHeading;
        CountText.Margin = new Thickness(withHeading ? 8 : 0, 0, 0, 0);
    }

    void ListHead_SizeChanged(object? sender, SizeChangedEventArgs e) => FitListHead();

    (LightView Cpu, LightView Gpu, LightView Cloud)? lights;

    void IMainView.ShowLights(LightView cpu, LightView gpu, LightView cloud) => ShowLights(cpu, gpu, cloud);

    void ShowLights(LightView cpu, LightView gpu, LightView cloud)
    {
        lights = (cpu, gpu, cloud);
        void Set(Ellipse dot, Ellipse glow, Control x, Control host, LightView light)
        {
            // Idle (ready or not available) = plain gray dot; working = gold and pulsing. Not available is just fainter, switched off fainter still.
            host.Opacity = light.Off ? 0.4 : light.Ready ? 1 : 0.55;
            dot.IsVisible = glow.IsVisible = !light.Failed;
            x.IsVisible = light.Failed;
            FadeLight(dot, glow, light.Working);
            host.Tip(light.Tip);
        }
        Set(CpuDot, CpuGlow, CpuX, CpuLight, cpu);
        Set(GpuDot, GpuGlow, GpuX, GpuLight, gpu);
        Set(CloudDot, CloudGlow, CloudX, CloudLight, cloud);
    }

    /// <summary>
    /// Fades a light between gray (idle) and gold (working, then pulsing). Every fade starts at the opacity shown at that moment, so
    /// the light does not jump when the work ends in the middle of a pulse. Does nothing while the state stays the same. Without
    /// animations (window not visible, or switched off in Windows) a working light is steady gold.
    /// </summary>
    void FadeLight(Control idle, Control glow, bool working)
    {
        // The tag holds the fade that made the light gold, or false for a steady gold one; null = idle.
        if ((glow.Tag != null) == working && (!working || (glow.Tag is not false) == Animated)) return;
        double gold = working ? 1 : 0;
        var time = TimeSpan.FromMilliseconds(400);
        var fade = new object();
        glow.Tag = !working ? null : Animated ? fade : false;
        Motion.To(idle, OpacityProperty, 1 - gold, time, Animated, Motion.Even);
        Motion.To(glow, OpacityProperty, gold, time, Animated, Motion.Even, done: () =>
        {
            // Only the latest fade may start the pulse: the work can end (and start again) while it runs.
            if (ReferenceEquals(glow.Tag, fade)) Breathe(glow);
        });
    }

    /// <summary>Between full and a third, again and again, until the next move of its opacity.</summary>
    static void Breathe(Control control) =>
        Motion.Run(control, OpacityProperty, TimeSpan.FromMilliseconds(1100), t => control.Opacity = 1 - 0.65 * (1 - Math.Abs(1 - 2 * t)), forever: true);

    void IMainView.ShowAutoTranscribe(bool on)
    {
        AutoSwitch.Content = Strings.Get("AutoTranscribe");
        AutoSwitch.IsChecked = on;
    }

    void Pause_Click(object? sender, RoutedEventArgs e) => presenter.TogglePause();

    void IMainView.ShowDriveSyncing(bool syncing, bool failed)
    {
        if (syncing)
        {
            // Continue from the visible colour when two syncs follow one another.
            var phase = Math.Acos(1 - 2 * Math.Clamp(DriveCloudPulse.Opacity, 0, 1)) / Math.PI;   // inverse of sine ease-in-out
            Motion.Run(DriveCloudPulse, OpacityProperty, TimeSpan.FromMilliseconds(1700), t => DriveCloudPulse.Opacity = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t), forever: true, startAt: phase / 2);
            return;
        }
        Motion.To(DriveCloudPulse, OpacityProperty, 0, TimeSpan.FromMilliseconds(300), animate: !failed, ease: Motion.EaseInOut);
    }

    async void DriveRefresh_Click(object? sender, RoutedEventArgs e)
    {
        if (!presenter.BeginManualRefresh()) return;   // recordings are being processed; that run syncs at its start and end
        const double turnMs = 850;
        var turn = (RotateTransform)RefreshSign.RenderTransform!;
        Motion.Run(RefreshSign, turn, TimeSpan.FromMilliseconds(turnMs), t => turn.Angle = 360 * t, forever: true, startAt: turn.Angle % 360 / 360);
        try { await presenter.RefreshNowAsync(); }
        finally
        {
            // Finish the turn even when a local refresh completes synchronously.
            double current = turn.Angle % 360;
            Motion.Run(RefreshSign, turn, TimeSpan.FromMilliseconds(turnMs * (360 - current) / 360), t => turn.Angle = current + (360 - current) * t, done: () => turn.Angle = 0);
        }
    }

    // ---- The progress strip ----

    void IMainView.StripOpen(string? hint)
    {
        RetryBtn.IsVisible = false;
        LogLink.IsVisible = false; PhaseText.Cursor = null; PhaseText.Tip(null);
        CancelBtn.IsVisible = false; CancelBtn.IsEnabled = true;
        HintText.Text = hint ?? "";
        HintText.IsVisible = hint != null;
        PhaseText.Follow(TextBlock.ForegroundProperty, "Text");   // follows a change of the theme during the run
        Bar.IsVisible = true; Bar.IsIndeterminate = true; Bar.Value = 0;
        ProgressStrip.IsVisible = true;
    }

    void IMainView.StripProgress(string text, int percent, bool cancellable)
    {
        PhaseText.Text = text;
        CancelBtn.Content = Strings.Get("Cancel");
        CancelBtn.IsVisible = cancellable;
        Bar.IsIndeterminate = percent < 0;
        if (percent >= 0) Bar.Value = percent;
    }

    void IMainView.StripCancelling(string text)
    {
        CancelBtn.IsEnabled = false;
        PhaseText.Text = text;
        Bar.IsIndeterminate = true; HintText.IsVisible = false;
    }

    void IMainView.StripDone(string? problem, bool retry)
    {
        Bar.IsVisible = false;
        HintText.Text = ""; HintText.IsVisible = false;
        CancelBtn.IsVisible = false;
        if (problem == null) { CloseStrip(); return; }
        PhaseText.Follow(TextBlock.ForegroundProperty, "Danger");
        PhaseText.Text = problem;
        LogLink.Content = new TextBlock { Text = Strings.Get("OpenLogLink"), TextDecorations = TextDecorations.Underline };
        LogLink.IsVisible = true; PhaseText.Cursor = new Cursor(StandardCursorType.Hand);
        if (retry) { RetryBtn.Content = Strings.Get("Retry"); RetryBtn.IsVisible = true; }
        PhaseText.Tip(Strings.Get("OpenLogLink"));
    }

    void IMainView.StripClose() => CloseStrip();
    void IMainView.StripRetryTaken() => RetryBtn.IsVisible = false;

    void CloseStrip()
    {
        CancelBtn.IsVisible = false;
        ProgressStrip.IsVisible = false;
    }

    void Cancel_Click(object? sender, RoutedEventArgs e) => presenter.Cancel();
    void Retry_Click(object? sender, RoutedEventArgs e) => presenter.Retry();
    void OpenLog_Click(object? sender, RoutedEventArgs e) => LogOpener.Open();

    void PhaseText_Click(object? sender, PointerReleasedEventArgs e)
    {
        if (LogLink.IsVisible) LogOpener.Open();   // error/warning texts open the log when clicked
    }

    // ---- The list ----

    string? IMainView.SelectedNote { get => NotesList.SelectedItem as string; set => NotesList.SelectedItem = value; }
    string IMainView.SearchText => SearchBox.TextOf();
    bool IMainView.UnreadOnly => UnreadFilter.IsChecked == true;
    bool IMainView.StarredOnly => StarFilter.IsChecked == true;

    // What the list shows. Its entries are changed one by one: handing the list box a new list builds every entry anew, takes the
    // selection away and closes the open note for a moment, which showed as a flicker.
    System.Collections.ObjectModel.ObservableCollection<string>? shown;
    (DateTime Day, string Language) shownOn;   // what the headings were made for
    const int MostSingleChanges = 50;          // more at once (another folder, a search): a new list is quicker

    /// <summary>Shows these notes, grouped by day (today, yesterday, earlier). Entries that stay are not touched.</summary>
    void IMainView.SetNotes(List<string> names)
    {
        // A list that is at the top stays there, so new recordings are in view; a list scrolled further down is left alone.
        var scroller = Scrolling.Of(NotesList);
        var atTop = scroller is { Offset.Y: < 1 };
        if (!ChangeNotes(names)) ReplaceNotes(new(names));
        NotesList.Place();
        if (atTop) scroller!.ScrollToHome();
    }

    /// <summary>Takes out and puts in single entries. False when the list has to be built anew.</summary>
    bool ChangeNotes(List<string> names)
    {
        if (shown == null || shownOn != (DateTime.Today, Strings.Language)) return false;   // after midnight "Today" is "Yesterday"
        var (had, wanted) = (shown.ToHashSet(), names.ToHashSet());
        if (had.Count(n => !wanted.Contains(n)) + wanted.Count(n => !had.Contains(n)) > MostSingleChanges) return false;
        if (!shown.Where(wanted.Contains).SequenceEqual(names.Where(had.Contains))) return false;   // another order
        // The open note goes: the page is told before the list changes, not in the middle of it.
        if (NotesList.SelectedItem is string open && !wanted.Contains(open)) NotesList.SelectedItem = null;
        for (var i = shown.Count - 1; i >= 0; i--) if (!wanted.Contains(shown[i])) shown.RemoveAt(i);
        for (var i = 0; i < names.Count; i++) if (!had.Contains(names[i])) shown.Insert(i, names[i]);
        return true;
    }

    void ReplaceNotes(System.Collections.ObjectModel.ObservableCollection<string> names)
    {
        shown = names;
        shownOn = (DateTime.Today, Strings.Language);
        NotesList.ItemsSource = names;
    }

    /// <summary>
    /// Redraws the list entries that are on screen, in place. Building every entry anew would let the list jerk, a star that is only
    /// there while the mouse is over its entry would go away, and the scroll position could move.
    /// Entries outside the screen are built with the current values when they scroll into view.
    /// </summary>
    void IMainView.RefreshRows()
    {
        UpdateNoteStar();
        if (rebuildRows) { rebuildRows = false; RebuildRows(); return; }
        foreach (var row in NotesList.Rows)
            foreach (var part in row.GetVisualDescendants().OfType<Control>().Where(c => c.Name == "PART_ContentPresenter" && c.TemplatedParent == row))
            {
                // The entry is its name (a string), drawn through converters: handing the name over again makes them all ask again.
                part.DataContext = null;
                part.DataContext = row.Content;
            }
    }
    bool rebuildRows;   // the language changed: the group headings change too, so the next redraw builds the list anew

    /// <summary>Builds all entries anew; the open note stays chosen.</summary>
    void RebuildRows()
    {
        if (shown == null) return;
        var (open, at) = (NotesList.SelectedItem, Scrolling.Of(NotesList)?.Offset);
        rebuilding = true;
        try
        {
            NotesList.ItemsSource = null;
            NotesList.ItemsSource = shown;
            shownOn = (DateTime.Today, Strings.Language);
            NotesList.SelectedItem = open;
        }
        finally { rebuilding = false; }
        if (at is { } offset) { NotesList.UpdateLayout(); if (Scrolling.Of(NotesList) is { } scroller) scroller.Offset = offset; }
    }
    bool rebuilding;

    bool listReading;
    DispatcherTimer? readingTimer;

    void IMainView.ShowListHeader(int unread, bool nothingFound, bool reading)
    {
        unreadCount = unread;
        UnreadChip.Content = Strings.Get("UnreadCount", unread);
        AutomationProperties.SetName(UnreadFilter, Strings.Get("UnreadCount", unread));
        FitListHead();
        if (reading && listReading) return;   // "Working" shows already, or soon
        listReading = reading;
        readingTimer?.Stop();
        NoResults.Text = Strings.Get(reading ? "ListReading" : "NoNotesFound");
        NoResults.IsVisible = nothingFound;
        if (!reading) return;
        // Only after a moment, so that a quick read does not flash "Working".
        if (readingTimer == null)
        {
            readingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            readingTimer.Tick += (_, _) => { readingTimer.Stop(); NoResults.IsVisible = true; };
        }
        readingTimer.Start();
    }

    void NotesList_SelectionChanged(object? sender, SelectionChangedEventArgs e) { if (rebuilding) return; presenter.SelectionChanged(); UpdateNoteStar(); }

    async void Star_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: string name }) await presenter.ToggleStarAsync(name);
    }

    void SearchClear_Click(object? sender, RoutedEventArgs e) { SearchBox.Clear(); SearchBox.Focus(); }

    DispatcherTimer? searchTimer;

    void Search_Changed()
    {
        var empty = SearchBox.TextOf().Length == 0;
        SearchHint.IsVisible = empty;
        SearchClearBtn.IsVisible = !(empty);
        if (!IsLoaded) return;
        // A short pause while typing, so a long list is not filtered (and its transcripts read) after every key.
        if (searchTimer == null)
        {
            searchTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(150) };
            searchTimer.Tick += (_, _) => { searchTimer.Stop(); presenter.ApplyFilter(); };
        }
        searchTimer.Stop();
        if (empty) presenter.ApplyFilter(); else searchTimer.Start();
    }

    void Search_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && SearchBox.TextOf().Length > 0) { e.Handled = true; SearchBox.Clear(); }
        else if (e.Key is Key.Down or Key.Enter)
        {
            // On to the results: the selected note, or the first one.
            e.Handled = true;
            searchTimer?.Stop(); presenter.ApplyFilter();
            if (NotesList.ItemCount > 0 && NotesList.SelectedIndex < 0) NotesList.SelectedIndex = 0;
            NotesList.Focus();
        }
    }

    // The open note is always read. It only stays in the filtered list when it was opened from that list, not when the filter
    // is switched on over it: "Unread 0" used to show the open note all the same.
    void ListFilter_Click(object? sender, RoutedEventArgs e) => Chip_Click(sender, e);

    // ---- The open note ----

    bool IMainView.NoteOpen
    {
        set
        {
            NotePage.IsVisible = value;
            EmptyPage.IsVisible = !(value);
        }
    }

    string IMainView.TitleText { get => TitleBox.TextOf(); set => TitleBox.Text = value; }
    bool IMainView.TitleReadOnly { get => TitleBox.IsReadOnly; set => TitleBox.IsReadOnly = value; }
    string IMainView.TranscriptText { get => TranscriptBox.TextOf(); set => TranscriptBox.Text = value; }
    double IMainView.DraftOffset => Scrolling.Of(DraftBox)?.Offset.Y ?? 0;

    void IMainView.ScrollTranscriptTo(double offset)
    {
        TranscriptBox.UpdateLayout();   // the text may have been set a moment ago
        ScrollTo(TranscriptBox, offset);
    }

    static void ScrollTo(TextBox box, double offset) { if (Scrolling.Of(box) is { } scroller) scroller.Offset = new Vector(0, offset); }

    void IMainView.ShowDraft(string? text)
    {
        if (text == null) DraftBox.Clear();
        else if (text != DraftBox.TextOf())
        {
            // Usually more text behind the same one: what is marked and the place being read stay.
            var (offset, start, end) = (Scrolling.Of(DraftBox)?.Offset.Y ?? 0, DraftBox.SelectionStart, DraftBox.SelectionEnd);
            DraftBox.Text = text;
            (DraftBox.SelectionStart, DraftBox.SelectionEnd) = (Math.Min(start, text.Length), Math.Min(end, text.Length));
            DraftBox.UpdateLayout();
            ScrollTo(DraftBox, offset);
        }
        DraftBox.IsVisible = DraftNote.IsVisible = text != null;
        foreach (var c in new Control[] { TranscriptBox, Marks, Heard }) c.Opacity = text != null ? 0 : 1;   // unseen, not taken away: its scroll position stays
        TranscriptBox.IsHitTestVisible = TranscriptBox.Focusable = text == null;
    }

    bool IMainView.TranscriptReadOnly { set => TranscriptBox.IsReadOnly = value; }
    bool IMainView.EditingText => TranscriptBox.IsFocused || TitleBox.IsFocused;
    void IMainView.FocusTranscript() => TranscriptBox.Focus();
    void IMainView.FocusTitle() => TitleBox.Focus();
    string IMainView.MetaText { set => MetaText.Text = value; }
    bool IMainView.CanPlay { set => PlayBtn.IsEnabled = value; }
    bool IMainView.CanSkip { set => BackBtn.IsEnabled = ForwardBtn.IsEnabled = SpeedBtn.IsEnabled = value; }
    bool IMainView.CanRetranscribe { set => RetranscribeBtn.IsEnabled = value; }
    bool IMainView.CanDelete { set => DeleteBtn.IsEnabled = value; }
    bool IMainView.CanInfo { set => InfoBtn.IsEnabled = value; }
    float[]? IMainView.WavePeaks { get => Wave.Peaks; set => Wave.Peaks = value; }
    IReadOnlyList<(double Start, double End)> IMainView.WavePauses { set => Wave.Pauses = value; }
    bool IMainView.WaveWorking { set => Wave.Working = value; }
    bool IMainView.AudioActionsEnabled { set => AudioActions.IsEnabled = AudioChips.IsEnabled = value; }

    void IMainView.HideAudioActions() { audioLine = null; audioExpected = audioRoomKept = false; ShowAudioLine(); }

    void IMainView.ExpectAudioActions() { audioLine = null; audioExpected = audioRoomKept = true; ShowAudioLine(); }

    void IMainView.ShowAudioActions(IReadOnlyList<AudioActionItem> items, bool canRestore) { audioLine = (items, canRestore); audioExpected = false; ShowAudioLine(); }

    void RestoreAudio_Click(object? sender, RoutedEventArgs e) => presenter.RestoreAudio();
    void TranscriptSave_Click(object? sender, RoutedEventArgs e) => presenter.SaveTranscriptEdit();
    async void Retranscribe_Click(object? sender, RoutedEventArgs e) => await presenter.RetranscribeSelectedAsync();
    async void Info_Click(object? sender, RoutedEventArgs e) => await presenter.ShowInfoAsync();
    async void Delete_Click(object? sender, RoutedEventArgs e) => await presenter.DeleteSelectedAsync();

    /// <summary>The bin of a list entry.</summary>
    async void RowDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: string name }) await presenter.DeleteRowAsync(name);
    }

    // ---- The bar over the list ("deleted", with "Undo") and adding audio files ----

    void IMainView.ShowBar(string? text, bool undo)
    {
        if (text != null) BarText.Text = text;
        BarText.Tip(text);
        BarUndo.IsVisible = undo;
        MessageBar.IsVisible = text != null;
    }

    void BarUndo_Click(object? sender, RoutedEventArgs e) => presenter.UndoDelete();
    async void AddAudio_Click(object? sender, RoutedEventArgs e) => await presenter.AddAudioAsync();

    /// <summary>Files dragged into the window. Dragged text still goes to the text boxes.</summary>
    void Window_DragOver(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(DataFormat.File)) return;
        e.DragEffects = presenter.CanAddAudio && !SheetHost.IsVisible ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object? sender, DragEventArgs e)
    {
        if (SheetHost.IsVisible || e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() is not { Length: > 0 } files) return;
        e.Handled = true;
        // Not inside the drop: the program the files come from waits until it is over, and a question may follow.
        Dispatcher.UIThread.Post(async () => await presenter.AddAudioAsync(files));
    }

    // ---- Renaming: the title above the transcript is a text box. Enter or "Save changes" behind it renames the note, Esc cancels. ----

    async void TitleBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await presenter.CommitRenameAsync(); TranscriptBox.Focus(); }
        else if (e.Key == Key.Escape) { e.Handled = true; presenter.ResetTitle(); NotesList.Focus(); }
    }

    async void TitleSave_Click(object? sender, RoutedEventArgs e) => await presenter.CommitRenameAsync();

    bool IMainView.TranscriptSaveVisible { set => TranscriptSaveBtn.IsVisible = value; }
    bool IMainView.TitleSaveVisible
    {
        set
        {
            if (TitleSaveBtn.IsVisible == value) return;
            TitleSaveBtn.IsVisible = value;
            FitTitle();
        }
    }

    /// <summary>The button stands right behind the title: the title box is as wide as its text and leaves the button its room.</summary>
    void FitTitle()
    {
        var room = 0.0;
        if (TitleSaveBtn.IsVisible)
        {
            TitleSaveBtn.Measure(Size.Infinity);
            room = TitleSaveBtn.DesiredSize.Width;
        }
        if (modern) { NoteTools.Measure(Size.Infinity); room += NoteTools.DesiredSize.Width; }
        TitleBox.MaxWidth = Math.Max(120, TitleRow.Bounds.Width - room);
    }

    void TitleRow_SizeChanged(object? sender, SizeChangedEventArgs e) => FitTitle();

    /// <summary>F2 in the list: straight to the title. Ctrl+Z: brings back the note that was just deleted.</summary>
    void NotesList_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; presenter.UndoDelete(); return; }
        if (e.Key == Key.F2 && NotesList.SelectedItem != null) { e.Handled = true; BeginRename(); return; }
        // Chosen with the keys, an entry must not end up behind the record button. (Not for clicks: the list would move under the mouse.)
        if (e.Key is Key.Down or Key.PageDown or Key.End)
            Dispatcher.UIThread.Post(ClearOfRecordButton, DispatcherPriority.Input);
    }

    void ClearOfRecordButton()
    {
        if (RecordBtn.IsVisible && NotesList.SelectedItem != null && NotesList.Rows.FirstOrDefault(r => r.IsSelected) is { } row)
            row.BringIntoView(new Rect(0, 0, row.Bounds.Width, row.Bounds.Height + NoteListBox.RecordRoom));
    }

    void NotesList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        for (var v = e.Source as Visual; v != null; v = v.GetVisualParent())
        {
            if (v is Button) return;   // two quick clicks on the star
            if (v is ListBoxItem) { e.Handled = true; BeginRename(); return; }
        }
    }

    void BeginRename()
    {
        if (NotesList.SelectedItem == null || TitleBox.IsReadOnly) return;
        TitleBox.Focus(); TitleBox.SelectAll();
    }

    // ---- Playback ----

    bool playing;
    double speed = 1;

    void IMainView.ShowPlaying(bool playing)
    {
        this.playing = playing;
        UpdatePlayButton();
        FollowPlayback();
    }

    static readonly Geometry PlayShape = Geometry.Parse("M1,0 L15,9 L1,18 Z");
    static readonly Geometry PauseShape = Geometry.Parse("M0,0 H5 V18 H0 Z M9,0 H14 V18 H9 Z");

    void UpdatePlayButton()
    {
        PlayIcon.Data = playing ? PauseShape : PlayShape;
        PlayIcon.Margin = new Thickness(playing ? 0 : 3, 0, 0, 0);   // the triangle looks centered a little to the right
        UpdatePlayPulse();
        PlayBtn.Tip(Strings.Get(playing ? "Pause" : "Play"));
        AutomationProperties.SetName(PlayBtn, Strings.Get(playing ? "Pause" : "Play"));
    }

    void UpdatePlayPulse() => PlayBtn.Classes.Set("playing", playing && Animated);   // runs the pulse ring of the button

    /// <summary>Moves the waveform with every frame while a recording plays and the window can be seen; the time text keeps the slower timer.</summary>
    void FollowPlayback()
    {
        if (following || !playing || !Showing) return;
        following = true;
        RequestAnimationFrame(WaveFrame);
    }
    bool following;

    void WaveFrame(TimeSpan now)
    {
        following = playing && Showing;
        if (!following) return;
        if (presenter.PlayingFraction is { } played) Wave.Progress = played;
        RequestAnimationFrame(WaveFrame);
    }

    void Play_Click(object? sender, RoutedEventArgs e) => presenter.PlayPause();
    void Back5_Click(object? sender, RoutedEventArgs e) => presenter.Skip(-5);
    void Forward5_Click(object? sender, RoutedEventArgs e) => presenter.Skip(5);
    void Speed_Click(object? sender, RoutedEventArgs e) => presenter.NextSpeed();

    void IMainView.ShowSpeed(double speed) { this.speed = speed; UpdateSpeedButton(); }

    void IMainView.ShowHeard(TextPassage? passage) => Heard.Show(passage);

    void UpdateSpeedButton() => SpeedBtn.Content = speed.ToString("0.##", System.Globalization.CultureInfo.CurrentUICulture) + "×";

    /// <summary>Elapsed time, total length and the played part of the waveform.</summary>
    void IMainView.ShowSeek(TimeSpan pos, TimeSpan total)
    {
        var has = total > TimeSpan.Zero;
        SeekBar.IsEnabled = has; SeekBar.Opacity = has ? 1 : 0.4;
        PosText.Text = AudioTime.Format(has ? pos : TimeSpan.Zero);
        TotalText.Text = AudioTime.Format(total);
        Wave.Progress = has ? AudioTime.Fraction(pos, total) : 0;
    }

    void SeekBar_SizeChanged(object? sender, SizeChangedEventArgs e) => presenter.RefreshSeek();

    TimeSpan SeekTime(PointerEventArgs e) => AudioTime.FromBar(e.GetPosition(SeekBar).X, SeekBar.Bounds.Width, presenter.Total);

    void SeekBar_Down(object? sender, PointerPressedEventArgs e)
    {
        if (presenter.Total <= TimeSpan.Zero || !e.GetCurrentPoint(SeekBar).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(SeekBar);
        presenter.SeekDrag(SeekTime(e));   // preview while dragging
        e.Handled = true;
    }

    void SeekBar_Move(object? sender, PointerEventArgs e)
    {
        if (presenter.Dragging) presenter.SeekDrag(SeekTime(e));
    }

    /// <summary>Jumps to the clicked place; works while playing and while stopped (Play then starts there).</summary>
    void SeekBar_Up(object? sender, PointerReleasedEventArgs e)
    {
        if (!presenter.Dragging) return;
        e.Pointer.Capture(null);
        presenter.SeekDrop(SeekTime(e));
    }

    // ---- Recording ----

    RecordingView? recordingShown;

    async void Record_Click(object? sender, RoutedEventArgs e) => await presenter.StartRecordingAsync();
    void RecordPause_Click(object? sender, RoutedEventArgs e) => presenter.TogglePauseRecording();
    async void RecordStop_Click(object? sender, RoutedEventArgs e) => await presenter.StopRecordingAsync();
    async void RecordDiscard_Click(object? sender, RoutedEventArgs e) => await presenter.DiscardRecordingAsync();

    // Its opacity belongs to the recording page (ShowRecording), so both can change independently.
    void IMainView.ShowMicrophone(bool connected) => RecordBtn.IsVisible = NotesList.HasRecordButton = connected;

    void IMainView.ShowRecording(RecordingView? recording) => ShowRecording(recording);

    internal static readonly Geometry MicShape = Geometry.Parse(
        "M12,14 C13.66,14 14.99,12.66 14.99,11 L15,5 C15,3.34 13.66,2 12,2 C10.34,2 9,3.34 9,5 V11 C9,12.66 10.34,14 12,14 Z M17.3,11 C17.3,14 14.76,16.1 12,16.1 C9.24,16.1 6.7,14 6.7,11 H5 C5,14.41 7.72,17.23 11,17.72 V21 H13 V17.72 C16.28,17.24 19,14.42 19,11 Z");

    void ShowRecording(RecordingView? recording)
    {
        var (was, on) = (recordingShown != null, recording != null);
        recordingShown = recording;
        if (recording is { } r)
        {
            var running = r.State == RecordingState.Running;
            RecordName.Text = r.Name;
            RecordState.Text = Strings.Get(r.State switch { RecordingState.Paused => "RecordingPaused", RecordingState.Saving => "RecordingSaving", _ => "Recording" });
            RecordDot.Follow(Shape.FillProperty, running ? "Secondary" : "Wave");
            RecordWarning.Text = r.Warning ?? "";
            RecordPauseIcon.Data = r.State == RecordingState.Paused ? MicShape : PauseShape;
            RecordPauseBtn.Tip(Strings.Get(r.State == RecordingState.Paused ? "Resume" : "Pause"));
            RecordPauseBtn.Name(Strings.Get(r.State == RecordingState.Paused ? "Resume" : "Pause"));
            RecordDiscardBtn.IsEnabled = RecordPauseBtn.IsEnabled = RecordStopBtn.IsEnabled = r.State != RecordingState.Saving;
        }
        UpdateRecordPulse();
        if (was == on) return;
        // The page fades in over the open note, the list steps back and takes no clicks; the record button fades out.
        if (on) { RecordLevels.Show([], 0, false); RecordPage.IsVisible = true; }
        ListContent.IsHitTestVisible = RecordBtn.IsHitTestVisible = RecordBtn.Focusable = !on;   // the bar stays: "Undo" is for this moment only
        RecordPage.IsHitTestVisible = on;
        KeyboardNavigation.SetTabNavigation(ListContent, on ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        Motion.To(RecordPage, OpacityProperty, on ? 1 : 0, RecordFade, Showing);
        Motion.To(ListContent, OpacityProperty, on ? 0.4 : 1, RecordFade, Showing);
        Motion.To(RecordBtn, OpacityProperty, on ? 0 : 1, RecordFade, Showing);
        if (on) { RecordPauseBtn.Focus(); return; }
        if (!Animated) { RecordPage.IsVisible = false; return; }
        DispatcherTimer.RunOnce(() => { if (recordingShown == null) RecordPage.IsVisible = false; }, RecordFade);
    }

    static readonly TimeSpan RecordFade = TimeSpan.FromMilliseconds(260);

    /// <summary>The ring of the pause button and the dot breathe while the microphone is live and the window can be seen.</summary>
    void UpdateRecordPulse()
    {
        var on = recordingShown?.State == RecordingState.Running && Animated;
        if (RecordPauseBtn.Classes.Contains("playing") == on) return;
        RecordPauseBtn.Classes.Set("playing", on);
        if (on) { Breathe(RecordDot); return; }
        Motion.Stop(RecordDot, OpacityProperty);
        RecordDot.Opacity = 1;
    }

    void IMainView.ShowRecordingLevel(string time, float[] levels, int levelCount, string storageLeft)
    {
        if (!Showing) return;
        RecordTime.Text = time;
        RecordStorage.Text = storageLeft;
        RecordLevels.Show(levels, levelCount, Animated);
    }

    // ---- Questions and dialogs ----

    Task<Answer> IMainView.AskAsync(string text, Ask buttons, string title, bool owned) => JotterMessage.AskAsync(owned ? this : null, text, title, buttons);

    Task<bool> IMainView.ShowGeminiCreditAsync(string? question) => new GeminiCreditWindow(question).ShowAsync(this);

    Task<bool> IMainView.ConfirmDiscardAsync(string error) => JotterMessage.ConfirmDiscardAsync(this, error);

    async Task<(bool Yes, bool DontAskAgain)> IMainView.ConfirmAsync(string title, string text, string yes, string no, bool remember)
    {
        var dlg = new ConfirmWindow(title, text, yes, no, remember);
        var answer = await dlg.ShowAsync(this);
        return (answer, dlg.DontAskAgain);
    }

    async Task<(UpdateChoice Choice, bool DontShowAgain)> IMainView.OfferUpdateAsync(UpdateInfo update, bool canInstall, string? note)
    {
        var w = new UpdateWindow(update, canInstall, note);
        await w.ShowAsync(this);
        return (w.Choice, w.DontShowAgain);
    }

    Task IMainView.ShowNoteInfoAsync(IReadOnlyList<(string Label, string Value)> rows) => new NoteInfoWindow(rows).ShowAsync(this);

    /// <summary>The settings while they are open.</summary>
    internal SettingsSheet? Sheet { get; private set; }

    async Task<Settings?> IMainView.EditSettingsAsync(SettingsRequest r)
    {
        // The settings open as a sheet on the right side of this window; the rest is dimmed meanwhile.
        var sheet = Sheet = new SettingsSheet(r.Current, r.ModelsDir, r.ModelUse, r.Update, r.CheckNow, r.DriveSaved, r.OpenDrive, r.OpenOnline, r.Benchmark);
        var before = FocusManager?.GetFocusedElement();
        SheetHost.Children.Add(sheet);
        Scrim.IsVisible = SheetHost.IsVisible = true;
        try { return await sheet.Done ? sheet.Result : null; }
        finally
        {
            Scrim.IsVisible = SheetHost.IsVisible = false;
            SheetHost.Children.Clear();
            Sheet = null;
            (before as InputElement)?.Focus();
        }
    }

    Task<string?> IMainView.PickFolderAsync(string? startIn) => Pick.FolderAsync(this, startIn);

    Task<IReadOnlyList<string>> IMainView.PickAudioAsync() => Pick.AudioAsync(this);

    async Task<WelcomeChoice?> IMainView.WelcomeAsync(string folder)
    {
        var dlg = new WelcomeWindow(folder);
        return await dlg.ShowAsync(this) ? dlg.Choice : null;
    }
}
