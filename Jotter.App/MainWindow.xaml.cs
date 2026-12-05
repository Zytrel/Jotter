using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;
using Microsoft.VisualBasic;
using NAudio.Wave;
using Hardcodet.Wpf.TaskbarNotification;

namespace Jotter.App;

public partial class MainWindow : Window
{
    readonly Settings settings = Settings.Load();
    WaveOutEvent? player;
    MediaFoundationReader? reader;

    public MainWindow()
    {
        InitializeComponent();
        Strings.Language = settings.UiLanguage;
        ApplyLanguage();
        UpdateTray();
    }

    string folder => settings.Folder;
    string? Selected => NotesList.SelectedItem as string;

    string AudioPath(string name) =>
        Directory.EnumerateFiles(folder, name + ".*").First(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()));

    string status = "";
    string StatusKey = "Ready";

    /// <summary>Applies the current UI language to all static texts.</summary>
    void ApplyLanguage()
    {
        PlayBtn.Content = player == null ? Strings.Get("PlayIcon") : Strings.Get("StopIcon");
        RenameBtn.Content = Strings.Get("RenameIcon");
        DeleteBtn.Content = Strings.Get("DeleteIcon");
        ListHeader.Text = Strings.Get("ListHeader");
        UpdateHeader();
        NotesList_SelectionChanged(null!, null!);
    }

    /// <summary>Header right side: folder · note count · processing status.</summary>
    void UpdateHeader()
    {
        FolderText.Text = Strings.Get("FolderLabel", ShortFolder(folder));
        FolderText.ToolTip = folder;
        SettingsBtn.ToolTip = Strings.Get("Settings");
        var count = Directory.Exists(folder) ? Directory.EnumerateFiles(folder).Count(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())) : 0;
        CountText.Text = "  ·  " + Strings.Get("NoteCount", count) + "  ·  ";
        StatusText.Text = status.Length > 0 ? status : Strings.Get("Processing") + " " + Strings.Get(StatusKey);
    }

    static string ShortFolder(string f)
    {
        var parts = f.TrimEnd('\\', '/').Split('\\', '/');
        return parts.Length > 3 ? "...\\" + string.Join('\\', parts[^2..]) : f;
    }

    void SetStatus(string text) { status = text; UpdateHeader(); }
    void SetReady() { status = ""; StatusKey = "Ready"; UpdateHeader(); }

    TaskbarIcon? tray;
    bool exiting;

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SettingsWindow(settings) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        var r = dlg.Result;
        var folderChanged = r.Folder != settings.Folder;
        settings.Folder = r.Folder; settings.UiLanguage = r.UiLanguage; settings.SpeechLanguage = r.SpeechLanguage;
        settings.Theme = r.Theme; settings.UseLlm = r.UseLlm; settings.MinimizeToTray = r.MinimizeToTray; settings.CloseToTray = r.CloseToTray;
        settings.Save();
        Strings.Language = settings.UiLanguage;
        Theme.Apply(settings.Theme);
        UpdateTray();
        ApplyLanguage();
        if (folderChanged) { StopPlayback(); TranscriptBox.Text = ""; _ = ScanAndProcessAsync(); }
    }

    /// <summary>Shows the tray icon only while a tray option is enabled; also refreshes its menu texts.</summary>
    void UpdateTray()
    {
        if (!settings.MinimizeToTray && !settings.CloseToTray) { tray?.Dispose(); tray = null; return; }
        tray ??= CreateTray();
        var menu = new ContextMenu();
        var open = new MenuItem { Header = Strings.Get("TrayOpen") }; open.Click += (_, _) => ShowFromTray();
        var exit = new MenuItem { Header = Strings.Get("TrayExit") }; exit.Click += (_, _) => { exiting = true; Close(); };
        menu.Items.Add(open); menu.Items.Add(exit);
        tray.ContextMenu = menu;
    }

    TaskbarIcon CreateTray()
    {
        var t = new TaskbarIcon { Icon = System.Drawing.SystemIcons.Application, ToolTipText = "Jotter" };
        t.TrayMouseDoubleClick += (_, _) => ShowFromTray();
        return t;
    }

    void ShowFromTray() { Show(); WindowState = WindowState.Normal; Activate(); }

    void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && settings.MinimizeToTray) { UpdateTray(); Hide(); }
    }

    void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (exiting || !settings.CloseToTray) return;
        e.Cancel = true; UpdateTray(); Hide();   // processing keeps running while the app lives in the tray
    }

    async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateHeader();
        // First run (or folder removed): let the user pick the audio folder right away.
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); await PickFolderAsync(); return; }
        await ScanAndProcessAsync();
    }

    void Window_Closed(object? sender, EventArgs e) { StopPlayback(); tray?.Dispose(); }

    /// <summary>Processes all recordings that are not named yet (runs when the app opens or the folder changes).</summary>
    bool scanning;

    async Task ScanAndProcessAsync()
    {
        if (scanning) return; // a run is already in progress
        scanning = true;
        try { await ScanCoreAsync(); } finally { scanning = false; }
    }

    int curIndex, curTotal;
    string curFile = "";

    /// <summary>Shows the current phase (and percent) in the progress strip. Safe to call from any thread.</summary>
    void Report(ProgressInfo p) => Dispatcher.InvokeAsync(() =>
    {
        var pct = p.Percent >= 0 ? $"{p.Percent}%" : "…";
        PhaseText.Text = p.Kind switch
        {
            ProgressKind.DownloadingWhisper => Strings.Get("PhaseDownloadWhisper", pct),
            ProgressKind.DownloadingLlm => Strings.Get("PhaseDownloadLlm", pct),
            ProgressKind.LoadingModel => Strings.Get("PhaseLoading"),
            ProgressKind.Transcribing => Strings.Get("PhaseTranscribing", curIndex, curTotal, curFile),
            ProgressKind.Normalizing => Strings.Get("PhaseNormalizing", curIndex, curTotal),
            ProgressKind.Correcting => Strings.Get("PhaseCorrecting", curIndex, curTotal),
            _ => Strings.Get("PhaseTitling", curIndex, curTotal),
        };
        Bar.IsIndeterminate = p.Percent < 0;
        if (p.Percent >= 0) Bar.Value = p.Percent;
        Log.Info("Phase: " + PhaseText.Text);
    });

    async Task ScanCoreAsync()
    {
        UpdateHeader();
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); return; }
        RefreshList();
        var todo = NoteProcessor.FindNew(folder).ToList();
        Log.Info($"Scan of {folder}: {todo.Count} new recording(s)");
        if (todo.Count == 0) { SetReady(); ProgressStrip.Visibility = Visibility.Collapsed; return; }

        var models = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "models");
        var firstStart = !File.Exists(Path.Combine(models, "ggml-LargeV3Turbo.bin")) || (settings.UseLlm && !File.Exists(Path.Combine(models, LocalLlm.ModelFile)));
        HintText.Text = firstStart ? Strings.Get("FirstStartHint") : "";
        HintText.Visibility = firstStart ? Visibility.Visible : Visibility.Collapsed;
        PhaseText.Foreground = (System.Windows.Media.Brush)FindResource("Text");
        Bar.Visibility = Visibility.Visible; Bar.IsIndeterminate = true;
        ProgressStrip.Visibility = Visibility.Visible;
        StatusKey = "Working"; SetStatus("");

        await using var whisper = new WhisperTranscriber(models, settings.SpeechLanguage, report: Report);
        using var llm = settings.UseLlm ? new LocalLlm(models, Report) : null;
        ITitleGenerator titles = llm != null ? llm : new HeuristicTitleGenerator();
        var proc = new NoteProcessor(new AudioTools(), whisper, titles, llm, Report);
        int errors = 0; string lastError = "";
        curTotal = todo.Count;
        for (int i = 0; i < todo.Count; i++)
        {
            curIndex = i + 1; curFile = Path.GetFileName(todo[i]);
            Report(new ProgressInfo(ProgressKind.Transcribing));
            try { await proc.ProcessAsync(todo[i]); }
            catch (Exception ex)
            {
                errors++; lastError = $"{curFile}: {ex.Message}";
                Log.Error("Processing failed for " + todo[i], ex);
            }
            RefreshList();
        }

        Bar.Visibility = Visibility.Collapsed;
        HintText.Text = ""; HintText.Visibility = Visibility.Collapsed;
        if (errors > 0)
        {
            // Keep errors visible instead of silently returning to "ready".
            PhaseText.Foreground = System.Windows.Media.Brushes.IndianRed;
            PhaseText.Text = Strings.Get("DoneWithErrors", errors, lastError);
            HintText.Text = Strings.Get("LogHint", Log.Path ?? ""); HintText.Visibility = Visibility.Visible;
        }
        else ProgressStrip.Visibility = Visibility.Collapsed;
        SetReady();
    }

    void RefreshList()
    {
        var sel = Selected;
        var names = Directory.EnumerateFiles(folder)
            .Where(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Select(f => Path.GetFileNameWithoutExtension(f)).OrderByDescending(n => n).ToList();
        NotesList.ItemsSource = names;
        if (sel != null && names.Contains(sel)) NotesList.SelectedItem = sel;
        UpdateHeader();
    }

    void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var name = Selected;
        PlayBtn.IsEnabled = RenameBtn.IsEnabled = DeleteBtn.IsEnabled = name != null;
        if (name == null) { TitleText.Text = MetaText.Text = TranscriptBox.Text = ""; return; }
        var txt = Path.Combine(folder, name + ".txt");
        TranscriptBox.Text = File.Exists(txt) ? File.ReadAllText(txt) : "";

        // "2026-12-03 0505h (1) - Title": show the title, then date · time · duration · normalized.
        var m = System.Text.RegularExpressions.Regex.Match(name, @"^(\d{4}-\d{2}-\d{2}) (\d{2})(\d{2})h(?: \(\d+\))? - (.+)$");
        TitleText.Text = m.Success ? m.Groups[4].Value : name;
        var meta = new List<string>();
        if (m.Success) { meta.Add(m.Groups[1].Value); meta.Add($"{m.Groups[2].Value}{m.Groups[3].Value}h"); }
        try
        {
            using var r = new MediaFoundationReader(AudioPath(name));
            meta.Add($"{(int)r.TotalTime.TotalMinutes}:{r.TotalTime.Seconds:00}");
        }
        catch { /* duration is optional */ }
        if (m.Success) meta.Add(Strings.Get("Normalized"));
        MetaText.Text = string.Join(" · ", meta);
    }

    void StopPlayback()
    {
        player?.Stop(); player?.Dispose(); player = null;
        reader?.Dispose(); reader = null;
        PlayBtn.Content = Strings.Get("PlayIcon");
    }

    void Play_Click(object sender, RoutedEventArgs e)
    {
        if (player != null) { StopPlayback(); return; }
        if (Selected == null) return;
        reader = new MediaFoundationReader(AudioPath(Selected));
        player = new WaveOutEvent();
        player.Init(reader);
        player.PlaybackStopped += (_, _) => Dispatcher.Invoke(StopPlayback);
        player.Play();
        PlayBtn.Content = Strings.Get("StopIcon");
    }

    void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        var old = Selected;
        var input = Interaction.InputBox(Strings.Get("RenamePrompt"), Strings.Get("Rename"), old);
        if (string.IsNullOrWhiteSpace(input) || input == old) return;
        StopPlayback();
        var name = NoteNaming.SanitizeTitle(input);
        var audio = AudioPath(old);
        var target = Path.Combine(folder, name + Path.GetExtension(audio));
        if (File.Exists(target)) { MessageBox.Show(Strings.Get("NameExists")); return; }
        File.Move(audio, target);
        var txt = Path.Combine(folder, old + ".txt");
        if (File.Exists(txt)) File.Move(txt, Path.Combine(folder, name + ".txt"));
        RefreshList();
        NotesList.SelectedItem = name;
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Selected == null) return;
        if (MessageBox.Show(Strings.Get("DeleteConfirm", Selected), Strings.Get("Delete"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        StopPlayback();
        File.Delete(AudioPath(Selected));
        var txt = Path.Combine(folder, Selected + ".txt");
        if (File.Exists(txt)) File.Delete(txt);
        RefreshList();
    }


    /// <summary>Lets the user choose the audio folder; the choice is saved and used on the next start.</summary>
    async Task PickFolderAsync()
    {
        if (scanning) { SetStatus(Strings.Get("Busy")); return; }
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(folder) ? folder : null };
        if (dlg.ShowDialog() != true) return;
        settings.Folder = dlg.FolderName; settings.Save();
        StopPlayback();
        TranscriptBox.Text = "";
        await ScanAndProcessAsync();
    }
}
