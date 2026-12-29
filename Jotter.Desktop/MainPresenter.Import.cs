using Jotter.Core;

namespace Jotter.Desktop;

// Adding audio files from elsewhere: with the button above the list, or dropped on the window.
public sealed partial class MainPresenter
{
    bool adding;

    /// <summary>Whether files dropped on the window are taken right now.</summary>
    public bool CanAddAudio => !adding && !Ending && !Recording && !view.HasOpenDialog;

    /// <summary>The button: asks for the files.</summary>
    public async Task AddAudioAsync()
    {
        if (!CanAddAudio) return;
        if (await view.PickAudioAsync() is { Count: > 0 } files) await AddAudioAsync(files);
    }

    /// <summary>Copies these files into the audio folder. A single one is opened afterwards; all are transcribed like any new recording.</summary>
    public async Task AddAudioAsync(IReadOnlyList<string> paths)
    {
        if (!CanAddAudio || paths.Count == 0) return;
        if (!AudioFolder.IsUsable(folder)) await PickFolderAsync();   // nowhere to put them yet
        if (!AudioFolder.IsUsable(folder) || !CanAddAudio) return;
        CommitDelete();   // the same file may have been deleted just now: then it comes in anew
        var into = folder;
        var names = new List<string>(); var problems = new List<string>();
        adding = true;
        ShowBar(Strings.Get("AddingAudio"), stays: true);
        try
        {
            await Task.Run(() =>
            {
                foreach (var path in paths)
                {
                    try
                    {
                        if (NoteFiles.IsAudio(path) && File.Exists(path)) names.Add(AudioImport.Add(into, path));
                        else problems.Add(Strings.Get("AddUnsupported", Path.GetFileName(path)));
                    }
                    catch (Exception ex) { Log.Error("Adding failed: " + path, ex); problems.Add(Path.GetFileName(path) + ": " + ex.Message); }
                }
            });
        }
        finally { adding = false; if (pendingDelete == null) HideBar(); }   // a note deleted meanwhile keeps its "Undo"
        if (Ending) return;
        if (names.Count > 0)
        {
            if (into == folder)
            {
                try { RefreshList(); } catch (Exception ex) { Log.Error("Listing the added files failed", ex); }
                if (names.Count == 1 && !EditsPending && listed?.Contains(names[0]) == true) view.SelectedNote = names[0];
                TakeUpSaved();
            }
            if (pendingDelete == null) ShowBar(names.Count == 1 ? Strings.Get("AudioAddedOne") : Strings.Get("AudioAdded", names.Count));
        }
        if (problems.Count > 0)
            await TellAsync(Strings.Get("AddFailed", string.Join("\n", problems.Take(8)) + (problems.Count > 8 ? "\n…" : "")));
    }
}
