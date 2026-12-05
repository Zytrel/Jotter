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
    bool loading = true;

    // (Whisper code, English label, German label)
    static readonly (string Code, string En, string De)[] SpeechLanguages =
        [("auto", "Auto-detect", "Automatisch"), ("en", "English", "Englisch"), ("de", "German", "Deutsch")];

    public MainWindow()
    {
        InitializeComponent();
        Strings.Language = settings.UiLanguage;
        foreach (ComboBoxItem i in UiLangBox.Items) if ((string)i.Tag == settings.UiLanguage) UiLangBox.SelectedItem = i;
        ApplyLanguage();
        loading = false;
    }

    string folder => settings.Folder;
    string? Selected => NotesList.SelectedItem as string;

    string AudioPath(string name) =>
        Directory.EnumerateFiles(folder, name + ".*").First(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()));

    /// <summary>Applies the current UI language to all static texts.</summary>
    void ApplyLanguage()
    {
        FolderBtn.Content = Strings.Get("Folder");
        RenameBtn.Content = Strings.Get("Rename");
        DeleteBtn.Content = Strings.Get("Delete");
        PlayBtn.Content = Strings.Get(player == null ? "Play" : "Stop");
        SpeechLabel.Text = Strings.Get("SpeechLanguage");
        var de = Strings.Language == "de";
        SpeechLangBox.Items.Clear();
        foreach (var l in SpeechLanguages)
        {
            var item = new ComboBoxItem { Content = de ? l.De : l.En, Tag = l.Code };
            SpeechLangBox.Items.Add(item);
            if (l.Code == settings.SpeechLanguage) SpeechLangBox.SelectedItem = item;
        }
    }

    void UiLang_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || UiLangBox.SelectedItem is not ComboBoxItem i) return;
        settings.UiLanguage = (string)i.Tag; Strings.Language = settings.UiLanguage; settings.Save();
        loading = true; ApplyLanguage(); loading = false;
    }

    void SpeechLang_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || SpeechLangBox.SelectedItem is not ComboBoxItem i) return;
        settings.SpeechLanguage = (string)i.Tag; settings.Save();
    }

    async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        FolderText.Text = folder;
        // First run (or folder removed): let the user pick the audio folder right away.
        if (!Directory.Exists(folder)) { StatusText.Text = Strings.Get("FolderMissing"); await PickFolderAsync(); return; }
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
        FolderText.Text = folder;
        if (!Directory.Exists(folder)) { StatusText.Text = Strings.Get("FolderMissing"); return; }
        RefreshList();
        var todo = NoteProcessor.FindNew(folder).ToList();
        if (todo.Count == 0) { StatusText.Text = Strings.Get("NoNew"); return; }

        var models = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "models");
        await using var whisper = new WhisperTranscriber(models, settings.SpeechLanguage);
        var proc = new NoteProcessor(new AudioTools(), whisper, new HeuristicTitleGenerator());
        for (int i = 0; i < todo.Count; i++)
        {
            StatusText.Text = Strings.Get("Processing", i + 1, todo.Count, Path.GetFileName(todo[i]));
            try { await proc.ProcessAsync(todo[i]); }
            catch (Exception ex) { StatusText.Text = Strings.Get("Error", Path.GetFileName(todo[i]), ex.Message); }
            RefreshList();
        }
        StatusText.Text = Strings.Get("Done", todo.Count);
    }

    void RefreshList()
    {
        var sel = Selected;
        var names = Directory.EnumerateFiles(folder)
            .Where(f => NoteProcessor.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Select(f => Path.GetFileNameWithoutExtension(f)).OrderByDescending(n => n).ToList();
        NotesList.ItemsSource = names;
        if (sel != null && names.Contains(sel)) NotesList.SelectedItem = sel;
    }

    void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var txt = Selected == null ? null : Path.Combine(folder, Selected + ".txt");
        TranscriptBox.Text = txt != null && File.Exists(txt) ? File.ReadAllText(txt) : "";
    }

    void StopPlayback()
    {
        player?.Stop(); player?.Dispose(); player = null;
        reader?.Dispose(); reader = null;
        PlayBtn.Content = Strings.Get("Play");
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
        PlayBtn.Content = Strings.Get("Stop");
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
        if (scanning) { StatusText.Text = Strings.Get("Busy"); return; }
        var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(folder) ? folder : null };
        if (dlg.ShowDialog() != true) return;
        settings.Folder = dlg.FolderName; settings.Save();
        StopPlayback();
        TranscriptBox.Text = "";
        await ScanAndProcessAsync();
    }
}
