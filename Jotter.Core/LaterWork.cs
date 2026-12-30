using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// New recordings that an online service transcribed while Jotter was in the tray without processing anything on this PC
/// ("Stay active in the tray" off): their audio edits, and a title by the local AI model, are still to do when Jotter is opened.
/// A recording is known by its size and time, not by its name: it may get another title meanwhile. When its audio is not the
/// same any more (edited by hand, restored, replaced by another device), nothing is left to do for it.
/// </summary>
public sealed class LaterWork(string? file = null)
{
    /// <param name="Edits">The audio edits that are switched on have not run.</param>
    /// <param name="SimpleName">The name with a title by the simple rule, where a better one can follow; null when the title is final.</param>
    public sealed record Entry(string Folder, long Length, long Ticks, bool Edits, string? SimpleName);
    public sealed record Work(Entry Entry, string AudioPath)
    {
        /// <summary>The note still has the name that Jotter gave it in a hurry; one that the user chose stays.</summary>
        public bool NewTitle => Entry.SimpleName != null && FileNames.Same(Entry.SimpleName, Path.GetFileNameWithoutExtension(AudioPath));
    }

    /// <summary>Where the app keeps the list.</summary>
    public static string DefaultFile { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "later.json");

    readonly object gate = new();
    List<Entry>? entries;

    List<Entry> Known
    {
        get
        {
            if (entries != null) return entries;
            try { if (file != null && File.Exists(file)) entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(file))?.Where(e => e is { Folder: not null }).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Error("Reading the list of recordings to finish later failed; they stay as they are", ex);
            }
            return entries ??= [];
        }
    }

    void Save()
    {
        if (file == null) return;
        try
        {
            if (entries!.Count == 0) { if (File.Exists(file)) File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.WriteAllText(file, JsonSerializer.Serialize(entries));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Saving the list of recordings to finish later failed", ex); }
    }

    static bool Is(Entry e, FileInfo f) => e.Length == f.Length && e.Ticks == f.LastWriteTimeUtc.Ticks;

    public void Add(string audioPath, bool edits, bool simpleTitle)
    {
        if (!edits && !simpleTitle) return;
        var f = new FileInfo(audioPath);
        if (!f.Exists) return;
        lock (gate)
        {
            var dir = f.DirectoryName!;
            Known.RemoveAll(e => FileNames.Same(e.Folder, dir) && Is(e, f));
            Known.Add(new(dir, f.Length, f.LastWriteTimeUtc.Ticks, edits, simpleTitle ? Path.GetFileNameWithoutExtension(audioPath) : null));
            Save();
        }
    }

    public bool Any(string folder)
    {
        lock (gate) return Known.Exists(e => FileNames.Same(e.Folder, Path.GetFullPath(folder)));
    }

    /// <summary>What is to do in this folder now, the newest first. Entries whose recording is gone or has other audio are dropped.</summary>
    public List<Work> Take(string folder)
    {
        if (!Any(folder) || !Directory.Exists(folder)) return [];   // a drive that is away says nothing about its notes
        var audio = NoteProcessor.ListFiles(folder).Where(NoteFiles.IsAudio).Select(f => new FileInfo(f)).ToList();
        lock (gate)
        {
            var work = new List<Work>();
            foreach (var e in Known.Where(e => FileNames.Same(e.Folder, Path.GetFullPath(folder))).ToList())
            {
                if (audio.Find(f => Is(e, f)) is { } f) work.Add(new(e, f.FullName));
                else { Log.Info("Nothing to finish any more, the recording was changed or removed: " + (e.SimpleName ?? e.Folder)); Known.Remove(e); }
            }
            Save();
            return work.OrderByDescending(w => w.Entry.Ticks).ToList();
        }
    }

    /// <summary>The title is done (or not to be had): only the audio edits are left.</summary>
    public Entry Titled(Entry entry)
    {
        var next = entry with { SimpleName = null };
        lock (gate)
        {
            var i = Known.IndexOf(entry);
            if (i >= 0) { Known[i] = next; Save(); }
        }
        return next;
    }

    public void Done(Entry entry)
    {
        lock (gate) { if (Known.Remove(entry)) Save(); }
    }
}
