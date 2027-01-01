using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using RotateTransform = System.Windows.Media.RotateTransform;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The main window on Windows. It only shows and passes on: what Jotter does is in <see cref="MainPresenter"/> (Jotter.Desktop),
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
        presenter = new MainPresenter(this, platform ?? PlatformServices.Windows, new WpfUiThread(Dispatcher), settings, dataDir);   // before the controls: their events go to it
        Theme.UseLook(settings.Look);
        InitializeComponent();
        ApplyLook();
        ApplyListWidth(presenter.ListWidth);
        SizeChanged += (_, _) => { ListColumn.MaxWidth = MaxListWidth(); if (ListColumn.ActualWidth > MaxListWidth()) ApplyListWidth(MaxListWidth()); };
        NoWhiteFlash.Apply(this);
        Marks.Attach(TranscriptBox);
        Heard.Attach(TranscriptBox);
        IsVisibleChanged += (_, _) => UpdateAnimations();
        StateChanged += (_, _) => UpdateAnimations();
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
    bool IMainView.HasOpenDialog => OwnedWindows.Count > 0;

    void IMainView.ShowWindow(bool activate)
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (activate) Activate();
    }

    void IMainView.HideWindow() => Hide();
    void IMainView.CloseWindow() => Close();
    void IMainView.ShutdownApp() => Application.Current.Shutdown();

    async void Window_Loaded(object sender, RoutedEventArgs e) => await presenter.LoadedAsync();

    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (closeAnswered) return;
        if (closePending) { e.Cancel = true; return; }   // a recording is being saved: the window closes by itself then
        if (ListColumn.ActualWidth > 0 && Math.Abs(presenter.ListWidth - ListColumn.ActualWidth) > 1) presenter.SaveListWidth(ListColumn.ActualWidth);
        var mayClose = presenter.ClosingAsync();
        // The questions of this window block until they are answered, so the answer is there already.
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
        System.Windows.Automation.AutomationProperties.SetName(DraftBox, Strings.Get("Transcript"));
        DraftNote.Text = Strings.Get("DraftNote");
        StarFilter.ToolTip = Strings.Get("StarredOnly");
        System.Windows.Automation.AutomationProperties.SetName(StarFilter, Strings.Get("StarredOnly"));
        NoResults.Text = Strings.Get(listReading ? "ListReading" : "NoNotesFound");
        EmptyText.Text = Strings.Get("NoNoteSelected");
        BarUndo.Content = Strings.Get("Undo");
        Name(AddAudioBtn, "AddAudio"); Name(RecordBtn, "StartRecording"); Name(RecordDiscardBtn, "DiscardChanges"); Name(RecordStopBtn, "StopRecording");
        void Name(Button button, string key)
        {
            button.ToolTip = Strings.Get(key);
            System.Windows.Automation.AutomationProperties.SetName(button, Strings.Get(key));
        }
        ApplyLookLanguage();
        if (recordingShown is { } r) ShowRecording(r);
        UpdateThemeButton();
    }

    void IMainView.ApplyTheme(string theme, string look, AppColors? colors)
    {
        Theme.Apply(theme, look, colors);
        ApplyLook();
        UpdateThemeButton();
    }

    static readonly System.Windows.Media.Geometry SunShape = System.Windows.Media.Geometry.Parse(
        "M11.2,8 A3.2,3.2 0 1 1 4.8,8 A3.2,3.2 0 1 1 11.2,8 M8,0.8 V2.2 M8,13.8 V15.2 M0.8,8 H2.2 M13.8,8 H15.2 M2.9,2.9 L3.9,3.9 M12.1,12.1 L13.1,13.1 M2.9,13.1 L3.9,12.1 M12.1,3.9 L13.1,2.9");
    static readonly System.Windows.Media.Geometry MoonShape = System.Windows.Media.Geometry.Parse("M13.5,9.6 A6,6 0 0 1 6.4,2.5 A6,6 0 1 0 13.5,9.6 Z");

    /// <summary>The button shows where a click leads: the sun in the dark theme, the moon in the light one.</summary>
    void UpdateThemeButton()
    {
        ThemeIcon.Data = Theme.IsDark ? SunShape : MoonShape;
        ThemeBtn.ToolTip = SettingsForm.ThemeName(presenter.NextTheme(Theme.SystemIsDark));
        System.Windows.Automation.AutomationProperties.SetName(ThemeBtn, Strings.Get("Theme"));
    }

    /// <summary>Switches between light and dark; a theme in colors comes back with the next click.</summary>
    void Theme_Click(object sender, RoutedEventArgs e) => presenter.SwitchTheme(Theme.SystemIsDark);

    async void Settings_Click(object sender, RoutedEventArgs e) => await presenter.OpenSettingsAsync(false);

    /// <summary>The folder symbol and the path: opens the audio folder in Explorer; without a folder, the dialog to choose one.</summary>
    void Folder_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => presenter.OpenFolder();

    /// <summary>The cloud icon: Settings, straight to the Google Drive dialog.</summary>
    async void DriveCloud_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => await presenter.OpenSettingsAsync(true);

    /// <summary>Ctrl+S: what the two "Save changes" buttons do. Ctrl+F: to the search box.</summary>
    async void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control || recordingShown != null) return;
        if (e.Key == System.Windows.Input.Key.S) { e.Handled = true; await presenter.SaveEditsAsync(); return; }
        if (e.Key != System.Windows.Input.Key.F) return;
        e.Handled = true;
        SearchBox.Focus(); SearchBox.SelectAll();
    }

    /// <summary>The window can be seen: neither hidden in the tray nor minimized. WPF keeps animating a hidden window, which costs CPU.</summary>
    bool Showing => IsVisible && WindowState != WindowState.Minimized;
    bool Animated => Showing && SystemParameters.ClientAreaAnimation;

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
        presenter.SaveListWidth(ListColumn.ActualWidth);
    }

    // ---- Header ----

    HeaderState? header;

    void IMainView.ShowHeader(HeaderState h)
    {
        if (h == header) return;   // asked for far more often than anything changes; measuring the folder text is the costly part
        header = h;
        if ((DriveCloudHost.Visibility == Visibility.Visible) != h.DriveShown)
        {
            DriveCloudHost.Visibility = h.DriveShown ? Visibility.Visible : Visibility.Collapsed;
            DriveIcons.UpdateLayout();
        }
        DriveCloud.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, h.DriveFailed ? "Danger" : "StatusOn");
        DriveCloudAlert.Visibility = h.DriveFailed ? Visibility.Visible : Visibility.Collapsed;
        DriveCloudHost.ToolTip = h.DriveTip;
        DriveRefresh.ToolTip = h.RefreshTip;
        FitFolder();
        FolderText.ToolTip = h.FolderTip;
        SettingsBtn.ToolTip = Strings.Get("Settings");
        System.Windows.Automation.AutomationProperties.SetName(SettingsBtn, Strings.Get("Settings"));
        CountText.Text = h.Count.ToString();
        CountText.ToolTip = h.CountTip;
        FitListHead();
        StatusText.Text = h.Status;
    }

    void FolderHost_SizeChanged(object sender, SizeChangedEventArgs e) => FitFolder();

    /// <summary>Shows the complete folder path when it fits; otherwise cuts the beginning ("...\parent\folder") as far as needed.</summary>
    void FitFolder()
    {
        if (header?.Folder is not { } folder) { FolderText.Text = Strings.Get("FolderNone"); return; }
        double avail = FolderHost.ActualWidth - DriveIcons.ActualWidth;
        FolderText.Text = FolderDisplay.Shorten(folder, p => p, t => avail <= 0 || TextWidth(FolderText, t) <= avail);   // the folder symbol in front says what it is
    }

    /// <summary>How wide the text would be in this TextBlock.</summary>
    double TextWidth(TextBlock block, string text) => new System.Windows.Media.FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new System.Windows.Media.Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), block.FontSize,
        System.Windows.Media.Brushes.Black, System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip).Width;

    int unreadCount;

    /// <summary>
    /// The head of the list in the look "Classic": where heading and filters do not fit side by side, "Unread 3" becomes its
    /// dot and the number; where that is not enough, the heading goes and leaves the number of recordings.
    /// </summary>
    void FitListHead()
    {
        const double PillAround = 8 + 2 + 20 + 13;   // around the text of "Unread": margin, outline, padding, dot
        string full = Strings.Get("UnreadCount", unreadCount), number = unreadCount.ToString();
        double room = ListHead.ActualWidth - AddAudioBtn.DesiredSize.Width - LongFilter.DesiredSize.Width - StarFilter.DesiredSize.Width - PillAround;
        double heading = TextWidth(ListHeader, ListHeader.Text) + 8 + TextWidth(CountText, CountText.Text) + 2;   // 2: rounding
        bool fits(string unread) => ListHead.ActualWidth <= 0 || heading + TextWidth(UnreadText, unread) <= room;
        bool wide = fits(full), withHeading = wide || fits(number);
        UnreadText.Text = wide ? full : number;
        UnreadFilter.ToolTip = wide ? null : full;
        ListHeader.Visibility = withHeading ? Visibility.Visible : Visibility.Collapsed;
        CountText.Margin = new Thickness(withHeading ? 8 : 0, 0, 0, 0);
    }

    void ListHead_SizeChanged(object sender, SizeChangedEventArgs e) => FitListHead();

    (LightView Cpu, LightView Gpu, LightView Cloud)? lights;

    void IMainView.ShowLights(LightView cpu, LightView gpu, LightView cloud) => ShowLights(cpu, gpu, cloud);

    void ShowLights(LightView cpu, LightView gpu, LightView cloud)
    {
        lights = (cpu, gpu, cloud);
        void Set(System.Windows.Shapes.Ellipse dot, System.Windows.Shapes.Ellipse glow, FrameworkElement x, FrameworkElement host, LightView light)
        {
            // Idle (ready or not available) = plain gray dot; working = gold and pulsing. Not available is just fainter, switched off fainter still.
            host.Opacity = light.Off ? 0.4 : light.Ready ? 1 : 0.55;
            dot.Visibility = glow.Visibility = light.Failed ? Visibility.Collapsed : Visibility.Visible;
            x.Visibility = light.Failed ? Visibility.Visible : Visibility.Collapsed;
            FadeLight(dot, glow, light.Working);
            host.ToolTip = light.Tip;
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

    void IMainView.ShowAutoTranscribe(bool on)
    {
        AutoSwitch.Content = Strings.Get("AutoTranscribe");
        AutoSwitch.IsChecked = on;
    }

    void Pause_Click(object sender, RoutedEventArgs e) => presenter.TogglePause();

    void IMainView.ShowDriveSyncing(bool syncing, bool failed)
    {
        if (syncing)
        {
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
            return;
        }
        DriveCloudPulse.BeginAnimation(OpacityProperty, failed ? null :
                new DoubleAnimation(DriveCloudPulse.Opacity, 0, TimeSpan.FromMilliseconds(300))
                {
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                    FillBehavior = FillBehavior.Stop
                });
    }

    async void DriveRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (!presenter.BeginManualRefresh()) return;   // recordings are being processed; that run syncs at its start and end
        const double turnMs = 850;
        var angle = RotateTransform.AngleProperty;
        double start = RefreshRotation.Angle;
        RefreshRotation.BeginAnimation(angle, new DoubleAnimation(start, start + 360, TimeSpan.FromMilliseconds(turnMs))
        {
            RepeatBehavior = RepeatBehavior.Forever
        });
        try { await presenter.RefreshNowAsync(); }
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

    // ---- The progress strip ----

    void IMainView.StripOpen(string? hint)
    {
        RetryBtn.Visibility = Visibility.Collapsed;
        LogLink.Visibility = Visibility.Collapsed; PhaseText.Cursor = null; PhaseText.ToolTip = null;
        CancelBtn.Visibility = Visibility.Collapsed; CancelBtn.IsEnabled = true;
        HintText.Text = hint ?? "";
        HintText.Visibility = hint != null ? Visibility.Visible : Visibility.Collapsed;
        PhaseText.SetResourceReference(TextBlock.ForegroundProperty, "Text");   // follows a change of the theme during the run
        Bar.Visibility = Visibility.Visible; Bar.IsIndeterminate = true; Bar.Value = 0;
        ProgressStrip.Visibility = Visibility.Visible;
    }

    void IMainView.StripProgress(string text, int percent, bool cancellable)
    {
        PhaseText.Text = text;
        CancelBtn.Content = Strings.Get("Cancel");
        CancelBtn.Visibility = cancellable ? Visibility.Visible : Visibility.Collapsed;
        Bar.IsIndeterminate = percent < 0;
        if (percent >= 0) Bar.Value = percent;
    }

    void IMainView.StripCancelling(string text)
    {
        CancelBtn.IsEnabled = false;
        PhaseText.Text = text;
        Bar.IsIndeterminate = true; HintText.Visibility = Visibility.Collapsed;
    }

    void IMainView.StripDone(string? problem, bool retry)
    {
        Bar.Visibility = Visibility.Collapsed;
        HintText.Text = ""; HintText.Visibility = Visibility.Collapsed;
        CancelBtn.Visibility = Visibility.Collapsed;
        if (problem == null) { CloseStrip(); return; }
        PhaseText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Danger");
        PhaseText.Text = problem;
        LogHyperlink.Inlines.Clear(); LogHyperlink.Inlines.Add(Strings.Get("OpenLogLink"));
        LogLink.Visibility = Visibility.Visible; PhaseText.Cursor = System.Windows.Input.Cursors.Hand;
        if (retry) { RetryBtn.Content = Strings.Get("Retry"); RetryBtn.Visibility = Visibility.Visible; }
        PhaseText.ToolTip = Strings.Get("OpenLogLink");
    }

    void IMainView.StripClose() => CloseStrip();
    void IMainView.StripRetryTaken() => RetryBtn.Visibility = Visibility.Collapsed;

    void CloseStrip()
    {
        CancelBtn.Visibility = Visibility.Collapsed;
        ProgressStrip.Visibility = Visibility.Collapsed;
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => presenter.Cancel();
    void Retry_Click(object sender, RoutedEventArgs e) => presenter.Retry();
    void OpenLog_Click(object sender, RoutedEventArgs e) => LogOpener.Open();

    void PhaseText_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (LogLink.Visibility == Visibility.Visible) LogOpener.Open();   // error/warning texts open the log when clicked
    }

    // ---- The list ----

    string? IMainView.SelectedNote { get => NotesList.SelectedItem as string; set => NotesList.SelectedItem = value; }
    string IMainView.SearchText => SearchBox.Text;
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
        var scroller = ScrollerOf(NotesList);
        var atTop = scroller is { VerticalOffset: < 1 };
        if (!ChangeNotes(names)) ReplaceNotes(new(names));
        if (atTop) scroller!.ScrollToTop();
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
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(names);
        if (view.GroupDescriptions.Count == 0) view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(null, NoteRow.Group));
        shown = names;
        shownOn = (DateTime.Today, Strings.Language);
        NotesList.ItemsSource = names;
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
    /// Redraws the list entries that are on screen, in place. Items.Refresh() would build every entry anew: the list jerks, a
    /// star that is only there while the mouse is over its entry goes away, and the scroll position can move.
    /// Entries outside the screen are built with the current values when they scroll into view.
    /// </summary>
    void IMainView.RefreshRows()
    {
        UpdateNoteStar();
        if (rebuildRows) { rebuildRows = false; NotesList.Items.Refresh(); return; }
        foreach (var row in RowsOf(NotesList))
        {
            // The entry is its name (a string), drawn through converters: handing the name over again makes them all ask again.
            var name = row.Content;
            row.Content = null;
            row.Content = name;
        }
    }
    bool rebuildRows;   // the language changed: the group headings change too, so the next redraw builds the list anew

    static IEnumerable<ListBoxItem> RowsOf(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is ListBoxItem row) yield return row;
            else foreach (var inner in RowsOf(child)) yield return inner;
        }
    }

    bool listReading;
    System.Windows.Threading.DispatcherTimer? readingTimer;

    void IMainView.ShowListHeader(int unread, bool nothingFound, bool reading)
    {
        unreadCount = unread;
        UnreadChip.Content = Strings.Get("UnreadCount", unread);
        System.Windows.Automation.AutomationProperties.SetName(UnreadFilter, Strings.Get("UnreadCount", unread));
        FitListHead();
        if (reading && listReading) return;   // "Working" shows already, or soon
        listReading = reading;
        readingTimer?.Stop();
        NoResults.Text = Strings.Get(reading ? "ListReading" : "NoNotesFound");
        NoResults.Visibility = nothingFound ? Visibility.Visible : Visibility.Collapsed;
        if (!reading) return;
        // Only after a moment, so that a quick read does not flash "Working".
        readingTimer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(300), System.Windows.Threading.DispatcherPriority.Normal,
            (_, _) => { readingTimer!.Stop(); NoResults.Visibility = Visibility.Visible; }, Dispatcher) { IsEnabled = false };
        readingTimer.Start();
    }

    void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e) { presenter.SelectionChanged(); UpdateNoteStar(); }

    async void Star_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: string name }) await presenter.ToggleStarAsync(name);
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
            (_, _) => { searchTimer!.Stop(); presenter.ApplyFilter(); }, Dispatcher) { IsEnabled = false };
        searchTimer.Stop();
        if (empty) presenter.ApplyFilter(); else searchTimer.Start();
    }

    void Search_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && SearchBox.Text.Length > 0) { e.Handled = true; SearchBox.Clear(); }
        else if (e.Key is System.Windows.Input.Key.Down or System.Windows.Input.Key.Enter)
        {
            // On to the results: the selected note, or the first one.
            e.Handled = true;
            searchTimer?.Stop(); presenter.ApplyFilter();
            if (NotesList.Items.Count > 0 && NotesList.SelectedIndex < 0) NotesList.SelectedIndex = 0;
            NotesList.Focus();
        }
    }

    // The open note is always read. It only stays in the filtered list when it was opened from that list, not when the filter
    // is switched on over it: "Unread 0" used to show the open note all the same.
    void ListFilter_Click(object sender, RoutedEventArgs e) => Chip_Click(sender, e);

    // ---- The open note ----

    bool IMainView.NoteOpen
    {
        set
        {
            NotePage.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            EmptyPage.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    string IMainView.TitleText { get => TitleBox.Text; set => TitleBox.Text = value; }
    bool IMainView.TitleReadOnly { get => TitleBox.IsReadOnly; set => TitleBox.IsReadOnly = value; }
    string IMainView.TranscriptText { get => TranscriptBox.Text; set => TranscriptBox.Text = value; }
    double IMainView.DraftOffset => DraftBox.VerticalOffset;

    void IMainView.ScrollTranscriptTo(double offset)
    {
        TranscriptBox.UpdateLayout();   // the text may have been set a moment ago
        TranscriptBox.ScrollToVerticalOffset(offset);
    }

    void IMainView.ShowDraft(string? text)
    {
        if (text == null) DraftBox.Clear();
        else if (text.StartsWith(DraftBox.Text, StringComparison.Ordinal)) DraftBox.AppendText(text[DraftBox.Text.Length..]);   // selection and scroll position stay
        else
        {
            var offset = DraftBox.VerticalOffset;
            DraftBox.Text = text;
            DraftBox.UpdateLayout();
            DraftBox.ScrollToVerticalOffset(offset);
        }
        DraftBox.Visibility = DraftNote.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        TranscriptBox.Visibility = Marks.Visibility = Heard.Visibility = text != null ? Visibility.Hidden : Visibility.Visible;   // hidden, not collapsed: its scroll position stays
    }

    bool IMainView.TranscriptReadOnly { set => TranscriptBox.IsReadOnly = value; }
    bool IMainView.EditingText => TranscriptBox.IsKeyboardFocusWithin || TitleBox.IsKeyboardFocusWithin;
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

    void RestoreAudio_Click(object sender, RoutedEventArgs e) => presenter.RestoreAudio();
    void Transcript_Changed(object sender, TextChangedEventArgs e) => presenter.TranscriptChanged();
    void TranscriptSave_Click(object sender, RoutedEventArgs e) => presenter.SaveTranscriptEdit();
    async void Retranscribe_Click(object sender, RoutedEventArgs e) => await presenter.RetranscribeSelectedAsync();
    async void Info_Click(object sender, RoutedEventArgs e) => await presenter.ShowInfoAsync();
    async void Delete_Click(object sender, RoutedEventArgs e) => await presenter.DeleteSelectedAsync();

    /// <summary>The bin of a list entry.</summary>
    async void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: string name }) await presenter.DeleteRowAsync(name);
    }

    // ---- The bar over the list ("deleted", with "Undo") and adding audio files ----

    void IMainView.ShowBar(string? text, bool undo)
    {
        if (text != null) BarText.Text = text;
        BarText.ToolTip = text;
        BarUndo.Visibility = undo ? Visibility.Visible : Visibility.Collapsed;
        MessageBar.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
    }

    void BarUndo_Click(object sender, RoutedEventArgs e) => presenter.UndoDelete();
    async void AddAudio_Click(object sender, RoutedEventArgs e) => await presenter.AddAudioAsync();

    static string[]? FilesOf(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;

    /// <summary>Preview events: a text box would refuse the files otherwise. Dragged text still goes to the text boxes.</summary>
    void Window_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = presenter.CanAddAudio ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_Drop(object sender, DragEventArgs e)
    {
        if (FilesOf(e) is not { Length: > 0 } files) return;
        e.Handled = true;
        // Not inside the drop: the program the files come from waits until it is over, and a question may follow.
        Dispatcher.BeginInvoke(async () => await presenter.AddAudioAsync(files));
    }

    // ---- Renaming: the title above the transcript is a text box. Enter or "Save changes" behind it renames the note, Esc cancels. ----

    async void TitleBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; await presenter.CommitRenameAsync(); TranscriptBox.Focus(); }
        else if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; presenter.ResetTitle(); NotesList.Focus(); }
    }

    void TitleBox_LostFocus(object sender, RoutedEventArgs e) => presenter.TitleLostFocus();
    void Title_Changed(object sender, TextChangedEventArgs e) => presenter.TitleChanged();
    async void TitleSave_Click(object sender, RoutedEventArgs e) => await presenter.CommitRenameAsync();

    bool IMainView.TranscriptSaveVisible { set => TranscriptSaveBtn.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
    bool IMainView.TitleSaveVisible
    {
        set
        {
            var shown = value ? Visibility.Visible : Visibility.Collapsed;
            if (TitleSaveBtn.Visibility == shown) return;
            TitleSaveBtn.Visibility = shown;
            FitTitle();
        }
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
        if (modern) { NoteTools.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); room += NoteTools.DesiredSize.Width; }
        TitleBox.MaxWidth = Math.Max(120, TitleRow.ActualWidth - room);
    }

    void TitleRow_SizeChanged(object sender, SizeChangedEventArgs e) => FitTitle();

    /// <summary>F2 in the list: straight to the title. Ctrl+Z: brings back the note that was just deleted.</summary>
    void NotesList_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Z && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control) { e.Handled = true; presenter.UndoDelete(); return; }
        if (e.Key == System.Windows.Input.Key.F2 && NotesList.SelectedItem != null) { e.Handled = true; BeginRename(); return; }
        // Chosen with the keys, an entry must not end up behind the record button. (Not for clicks: the list would move under the mouse.)
        if (e.Key is System.Windows.Input.Key.Down or System.Windows.Input.Key.PageDown or System.Windows.Input.Key.End)
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, ClearOfRecordButton);
    }

    void ClearOfRecordButton()
    {
        if (RecordBtn.Visibility == Visibility.Visible && NotesList.SelectedItem is { } chosen && RowsOf(NotesList).FirstOrDefault(r => r.Content == chosen) is { } row)
            row.BringIntoView(new Rect(0, 0, row.ActualWidth, row.ActualHeight + LastRowRoom.Height));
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

    static readonly System.Windows.Media.Geometry PlayShape = System.Windows.Media.Geometry.Parse("M1,0 L15,9 L1,18 Z");
    static readonly System.Windows.Media.Geometry PauseShape = System.Windows.Media.Geometry.Parse("M0,0 H5 V18 H0 Z M9,0 H14 V18 H9 Z");

    void UpdatePlayButton()
    {
        PlayIcon.Data = playing ? PauseShape : PlayShape;
        PlayIcon.Margin = new Thickness(playing ? 0 : 3, 0, 0, 0);   // the triangle looks centered a little to the right
        UpdatePlayPulse();
        PlayBtn.ToolTip = Strings.Get(playing ? "Pause" : "Play");
        System.Windows.Automation.AutomationProperties.SetName(PlayBtn, Strings.Get(playing ? "Pause" : "Play"));
    }

    void UpdatePlayPulse() => PlayBtn.Tag = playing && Animated ? "Playing" : null;   // runs the pulse ring of the button

    /// <summary>Moves the waveform with every frame while a recording plays and the window can be seen.</summary>
    void FollowPlayback()
    {
        System.Windows.Media.CompositionTarget.Rendering -= Wave_Frame;
        if (playing && Showing) System.Windows.Media.CompositionTarget.Rendering += Wave_Frame;
    }

    /// <summary>The played part of the waveform follows every frame while playing; the time text keeps the slower timer.</summary>
    void Wave_Frame(object? sender, EventArgs e)
    {
        if (presenter.PlayingFraction is { } played) Wave.Progress = played;
    }

    void Play_Click(object sender, RoutedEventArgs e) => presenter.PlayPause();
    void Back5_Click(object sender, RoutedEventArgs e) => presenter.Skip(-5);
    void Forward5_Click(object sender, RoutedEventArgs e) => presenter.Skip(5);
    void Speed_Click(object sender, RoutedEventArgs e) => presenter.NextSpeed();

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

    void SeekBar_SizeChanged(object sender, SizeChangedEventArgs e) => presenter.RefreshSeek();

    TimeSpan SeekTime(System.Windows.Input.MouseEventArgs e) => AudioTime.FromBar(e.GetPosition(SeekBar).X, SeekBar.ActualWidth, presenter.Total);

    void SeekBar_Down(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (presenter.Total <= TimeSpan.Zero) return;
        SeekBar.CaptureMouse();
        presenter.SeekDrag(SeekTime(e));   // preview while dragging
        e.Handled = true;
    }

    void SeekBar_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (presenter.Dragging) presenter.SeekDrag(SeekTime(e));
    }

    /// <summary>Jumps to the clicked place; works while playing and while stopped (Play then starts there).</summary>
    void SeekBar_Up(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!presenter.Dragging) return;
        SeekBar.ReleaseMouseCapture();
        presenter.SeekDrop(SeekTime(e));
    }

    // ---- Recording ----

    RecordingView? recordingShown;

    async void Record_Click(object sender, RoutedEventArgs e) => await presenter.StartRecordingAsync();
    void RecordPause_Click(object sender, RoutedEventArgs e) => presenter.TogglePauseRecording();
    async void RecordStop_Click(object sender, RoutedEventArgs e) => await presenter.StopRecordingAsync();
    async void RecordDiscard_Click(object sender, RoutedEventArgs e) => await presenter.DiscardRecordingAsync();

    // Its opacity belongs to the recording page (ShowRecording), so both can change independently.
    void IMainView.ShowMicrophone(bool connected) => RecordBtn.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;

    void IMainView.ShowRecording(RecordingView? recording) => ShowRecording(recording);

    internal static readonly System.Windows.Media.Geometry MicShape = System.Windows.Media.Geometry.Parse(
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
            RecordDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, running ? "Secondary" : "Wave");
            RecordWarning.Text = r.Warning ?? "";
            RecordPauseIcon.Data = r.State == RecordingState.Paused ? MicShape : PauseShape;
            RecordPauseBtn.ToolTip = Strings.Get(r.State == RecordingState.Paused ? "Resume" : "Pause");
            System.Windows.Automation.AutomationProperties.SetName(RecordPauseBtn, (string)RecordPauseBtn.ToolTip);
            RecordDiscardBtn.IsEnabled = RecordPauseBtn.IsEnabled = RecordStopBtn.IsEnabled = r.State != RecordingState.Saving;
        }
        UpdateRecordPulse();
        if (was == on) return;
        // The page fades in over the open note, the list steps back and takes no clicks; the record button fades out.
        if (on) { RecordLevels.Show([], 0, false); RecordPage.Visibility = Visibility.Visible; }
        ListContent.IsHitTestVisible = RecordBtn.IsHitTestVisible = RecordBtn.Focusable = !on;   // the bar stays: "Undo" is for this moment only
        RecordPage.IsHitTestVisible = on;
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(ListContent, on ? System.Windows.Input.KeyboardNavigationMode.None : System.Windows.Input.KeyboardNavigationMode.Continue);
        SoftMove.To(RecordPage, OpacityProperty, on ? 1 : 0, RecordFade, Showing);
        SoftMove.To(ListContent, OpacityProperty, on ? 0.4 : 1, RecordFade, Showing);
        SoftMove.To(RecordBtn, OpacityProperty, on ? 0 : 1, RecordFade, Showing);
        if (on) { RecordPauseBtn.Focus(); return; }
        if (!Animated) { RecordPage.Visibility = Visibility.Collapsed; return; }
        var gone = new System.Windows.Threading.DispatcherTimer { Interval = RecordFade };
        gone.Tick += (_, _) => { gone.Stop(); if (recordingShown == null) RecordPage.Visibility = Visibility.Collapsed; };
        gone.Start();
    }

    static readonly TimeSpan RecordFade = TimeSpan.FromMilliseconds(260);

    /// <summary>The ring of the pause button and the dot breathe while the microphone is live and the window can be seen.</summary>
    void UpdateRecordPulse()
    {
        var on = recordingShown?.State == RecordingState.Running && Animated;
        if ((RecordPauseBtn.Tag != null) == on) return;
        RecordPauseBtn.Tag = on ? "Playing" : null;
        RecordDot.BeginAnimation(OpacityProperty, on ? new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(550)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    void IMainView.ShowRecordingLevel(string time, float[] levels, int levelCount, string storageLeft)
    {
        if (!Showing) return;
        RecordTime.Text = time;
        RecordStorage.Text = storageLeft;
        RecordLevels.Show(levels, levelCount, Animated);
    }

    // ---- Questions and dialogs ----

    Task<Answer> IMainView.AskAsync(string text, Ask buttons, string title, bool owned)
    {
        var result = JotterMessage.Show(owned ? this : null, text, title, buttons switch
        {
            Ask.Ok => MessageBoxButton.OK, Ask.OkCancel => MessageBoxButton.OKCancel, Ask.YesNo => MessageBoxButton.YesNo, _ => MessageBoxButton.YesNoCancel,
        });
        return Task.FromResult(result switch
        {
            MessageBoxResult.OK => Answer.Ok, MessageBoxResult.Yes => Answer.Yes, MessageBoxResult.No => Answer.No, _ => Answer.Cancel,
        });
    }

    Task<bool> IMainView.ShowGeminiCreditAsync(string? question) =>
        Task.FromResult(new GeminiCreditWindow(question).OwnedBy(this).ShowDialog() == true);

    Task<bool> IMainView.ConfirmDiscardAsync(string error) => Task.FromResult(JotterMessage.ConfirmDiscard(this, error));

    Task<(bool Yes, bool DontAskAgain)> IMainView.ConfirmAsync(string title, string text, string yes, string no, bool remember)
    {
        var dlg = new ConfirmWindow(title, text, yes, no, remember).OwnedBy(this);
        var answer = dlg.ShowDialog() == true;
        return Task.FromResult((answer, dlg.DontAskAgain));
    }

    Task<(UpdateChoice Choice, bool DontShowAgain)> IMainView.OfferUpdateAsync(UpdateInfo update, bool canInstall, string? note)
    {
        var w = new UpdateWindow(update, canInstall, note).OwnedBy(IsVisible ? this : null);
        w.ShowDialog();
        return Task.FromResult((w.Choice, w.DontShowAgain));
    }

    Task IMainView.ShowNoteInfoAsync(IReadOnlyList<(string Label, string Value)> rows)
    {
        new NoteInfoWindow(rows).OwnedBy(this).ShowDialog();
        return Task.CompletedTask;
    }

    Task<Settings?> IMainView.EditSettingsAsync(SettingsRequest r)
    {
        var dlg = new SettingsWindow(r.Current, r.ModelsDir, r.ModelUse, r.Update, r.CheckNow, r.DriveSaved, r.OpenDrive, r.OpenOnline, r.Benchmark).OwnedBy(this);
        // The settings open as a sheet on the right side of this window; the rest is dimmed meanwhile.
        Scrim.Visibility = Visibility.Visible;
        bool? ok;
        try { ok = dlg.ShowDialog(); } finally { Scrim.Visibility = Visibility.Collapsed; }
        return Task.FromResult(ok == true ? dlg.Result : null);
    }

    Task<string?> IMainView.PickFolderAsync(string? startIn)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = startIn };
        return Task.FromResult(dlg.ShowDialog() == true ? dlg.FolderName : null);
    }

    Task<IReadOnlyList<string>> IMainView.PickAudioAsync()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = Strings.Get("AudioFiles") + "|" + string.Join(";", NoteProcessor.Extensions.Select(e => "*" + e)) };
        return Task.FromResult<IReadOnlyList<string>>(dlg.ShowDialog(this) == true ? dlg.FileNames : []);
    }

    Task<WelcomeChoice?> IMainView.WelcomeAsync(string folder)
    {
        var dlg = new WelcomeWindow(folder).OwnedBy(IsVisible ? this : null);
        return Task.FromResult(dlg.ShowDialog() == true ? dlg.Choice : null);
    }
}
