using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Jotter.Core;

namespace Jotter.Avalonia;

/// <summary>
/// Proof of the shared UI: lists the notes of the audio folder and shows the transcript of the selected one.
/// Uses the same Core as the WPF app (Settings, AudioFolder, NoteProcessor.Extensions, AtomicFile naming rules).
/// </summary>
public partial class MainWindow : Window
{
    readonly Settings settings = Settings.Load();
    List<NoteItem> notes = new();

    public MainWindow()
    {
        InitializeComponent();
        ChooseButton.Click += async (_, _) => await ChooseFolderAsync();
        NotesList.SelectionChanged += (_, _) => ShowTranscript();
        Opened += (_, _) => Refresh();
    }

    async Task ChooseFolderAsync()
    {
        var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Audio folder", AllowMultiple = false });
        var path = result.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        settings.Folder = path;
        settings.Save();
        Refresh();
    }

    void Refresh()
    {
        var folder = Environment.GetEnvironmentVariable("JOTTER_FOLDER") is { Length: > 0 } f ? f : settings.Folder;
        if (!AudioFolder.IsUsable(folder))
        {
            FolderText.Text = "No audio folder chosen.";
            NotesList.ItemsSource = null;
            TranscriptBox.Text = "";
            return;
        }
        FolderText.Text = folder;
        notes = Directory.EnumerateFiles(folder)
            .Where(p => NoteProcessor.Extensions.Contains(Path.GetExtension(p).ToLowerInvariant()))
            .Select(p => new NoteItem(p))
            .OrderByDescending(n => n.Name, StringComparer.Ordinal)
            .ToList();
        NotesList.ItemsSource = notes;
        if (notes.Count > 0) NotesList.SelectedIndex = 0;
    }

    void ShowTranscript()
    {
        if (NotesList.SelectedItem is not NoteItem n) { TranscriptBox.Text = ""; return; }
        var txt = Path.ChangeExtension(n.Path, ".txt");
        TranscriptBox.Text = File.Exists(txt) ? File.ReadAllText(txt) : "(no transcript yet)";
    }

    sealed record NoteItem(string Path)
    {
        public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
        public override string ToString() => Name;
    }
}
