using Jotter.Core;

namespace Jotter.Desktop;

// "Undo" after deleting: the note is out of the list at once, but its files are only touched after a moment. And the small bar
// over the list that offers it, which also says in passing what else was done.
public sealed partial class MainPresenter
{
    /// <summary>How long a deleted note can be brought back, and how long the bar stays. The same as in the Android app.</summary>
    static readonly TimeSpan UndoWait = TimeSpan.FromSeconds(4);

    (string Folder, string Name, bool WasOpen)? pendingDelete;   // gone from the list, its files are still there
    IUiTimer? barTimer;

    /// <summary>Shows a line over the list for a moment, or until the next one with <paramref name="stays"/>.</summary>
    void ShowBar(string text, bool undo = false, bool stays = false)
    {
        if (barTimer == null)
        {
            barTimer = ui.CreateTimer(UndoWait);
            barTimer.Tick += (_, _) => { HideBar(); CommitDelete(); };
        }
        barTimer.Stop();
        view.ShowBar(text, undo);
        if (!stays) barTimer.Start();
    }

    void HideBar() { barTimer?.Stop(); view.ShowBar(null, false); }

    /// <summary>Takes the note out of the list; <see cref="CommitDelete"/> removes its files when the time for "Undo" is over.</summary>
    void DeleteWithUndo(string name)
    {
        CommitDelete();   // only the last one can be brought back
        pendingDelete = (folder, name, Selected == name);
        if (shownNote == name) transcriptDirty = false;
        RefreshList();
        ShowBar(Strings.Get("NoteDeleted", NoteNaming.TitleOf(name)), undo: true);
    }

    /// <summary>"Undo": the note is back in the list, and open when it was and nothing else is by now.</summary>
    public void UndoDelete()
    {
        if (pendingDelete is not { } p) return;
        pendingDelete = null;
        HideBar();
        RefreshList();
        if (p.WasOpen && Selected == null && !EditsPending && listed?.Contains(p.Name) == true) view.SelectedNote = p.Name;
    }

    /// <summary>
    /// The time for "Undo" is over: also when the next note is deleted, the window goes, or another folder may be chosen. The
    /// files go to the Recycle Bin. When that fails, the note is back in the list.
    /// </summary>
    /// <param name="ending">Jotter is ending: nothing is shown or synced any more.</param>
    void CommitDelete(bool ending = false)
    {
        if (pendingDelete is not { } p) return;
        pendingDelete = null;
        if (!ending) HideBar();
        ReleaseAudioProbes();
        Exception? failed = null;
        try { NoteFiles.Delete(p.Folder, p.Name, stars); }
        catch (Exception ex) { failed = ex; Log.Error("Deleting failed for " + p.Name, ex); }   // e.g. the file is open in another program
        if (ending) return;
        try { RefreshList(); } catch (Exception ex) { Log.Error("Listing the folder failed", ex); }
        // Letting go of the files stopped the waveform of the open note if it was still being read.
        if (!scanning && Selected is { } open && view.WavePeaks == null && HasAudio(open)) LoadPeaks(open);
        if (failed != null) _ = TellAsync(failed.Message);
        else _ = SyncNowAsync();
    }

    /// <summary>The notes of the folder without the one that is being deleted. A run may give that one its title meanwhile: it is still the one that goes.</summary>
    List<string> WithoutPending(List<string> names, List<string>? before)
    {
        if (pendingDelete is not { } p || p.Folder != folder) return names;
        if (before != null && NoteNaming.RenamedTo(p.Name, [.. before, p.Name], names) is { } renamed) pendingDelete = p = p with { Name = renamed };
        return names.Where(n => n != p.Name).ToList();
    }
}
