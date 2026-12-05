using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jotter.Core;
using Microsoft.VisualBasic;
using NAudio.Wave;

namespace Jotter.App;

public partial class MainWindow : Window
{
    readonly Settings settings = Settings.Load();
    WaveOutEvent? player;
    MediaFoundationReader? reader;

    // (Whisper code, English label, German label)
    static readonly (string Code, string En, string De)[] SpeechLanguages =
        [("auto", "Auto-detect", "Automatisch"), ("en", "English", "Englisch"), ("de", "German", "Deutsch")];

    public MainWindow()
    {
        InitializeComponent();
        Strings.Language = settings.UiLanguage;
        ApplyLanguage();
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
        LangBtn.Content = Strings.Language == "de" ? "DE" : "EN";
        var sl = SpeechLanguages.First(l => l.Code == settings.SpeechLanguage);
        SpeechBtn.Content = Strings.Get("SpeechLanguage") + " " + (Strings.Language == "de" ? sl.De : sl.En);
        UpdateHeader();
        NotesList_SelectionChanged(null!, null!);
    }

    /// <summary>Header right side: folder · note count · processing status.</summary>
    void UpdateHeader()
    {
        FolderBtn.Content = Strings.Get("FolderLabel", ShortFolder(folder));
        FolderBtn.ToolTip = folder;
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

    void Lang_Click(object sender, RoutedEventArgs e)
    {
        settings.UiLanguage = Strings.Language == "de" ? "en" : "de";
        Strings.Language = settings.UiLanguage; settings.Save();
        ApplyLanguage();
    }

    void Speech_Click(object sender, RoutedEventArgs e)
    {
        var i = Array.FindIndex(SpeechLanguages, l => l.Code == settings.SpeechLanguage);
        settings.SpeechLanguage = SpeechLanguages[(i + 1) % SpeechLanguages.Length].Code; settings.Save();
        ApplyLanguage();
    }

    async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateHeader();
        // First run (or folder removed): let the user pick the audio folder right away.
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); await PickFolderAsync(); return; }
        await ScanAndProcessAsync();
    }

    void Window_Closed(object? sender, EventArgs e) => StopPlayback();

    /// <summary>Processes all recordings that are not named yet (runs when the app opens or the folder changes).</summary>
    bool scanning;

    async Task ScanAndProcessAsync()
    {
        if (scanning) return; // a run is already in progress
        scanning = true;
        try { await ScanCoreAsync(); } finally { scanning = false; }
    }

    async Task ScanCoreAsync()
    {
        UpdateHeader();
        if (!Directory.Exists(folder)) { SetStatus(Strings.Get("FolderMissing")); return; }
        RefreshList();
        var todo = NoteProcessor.FindNew(folder).ToList();
        if (todo.Count == 0) { SetReady(); return; }

        var models = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "models");
        await using var whisper = new WhisperTranscriber(models, settings.SpeechLanguage);
        var proc = new NoteProcessor(new AudioTools(), whisper, new HeuristicTitleGenerator());
        for (int i = 0; i < todo.Count; i++)
        {
            SetStatus(Strings.Get("ProcessingFile", i + 1, todo.Count, Path.GetFileName(todo[i])));
            try { await proc.ProcessAsync(todo[i]); }
            catch (Exception ex) { SetStatus(Strings.Get("Error", Path.GetFileName(todo[i]), ex.Message)); }
            RefreshList();
        }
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

    async void Folder_Click(object sender, RoutedEventArgs e) => await PickFolderAsync();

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
