using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// New recordings that an online service transcribed while Jotter was in the tray without processing anything on this PC
/// ("Stay active in the tray" off): their audio edits, and a title by the local AI model, are still to do when Jotter is opened.
/// Also recordings that came from Drive as they were recorded: the phone may have made title and transcript without editing the audio.
/// A recording is found by name, or after a rename by its size and time if unambiguous. When its audio is not the
/// same any more (edited by hand, restored, replaced by another device), nothing is left to do for it.
/// </summary>
public sealed class LaterWork(string? file = null)
{
    /// <param name="Edits">The audio edits that are switched on have not run.</param>
    /// <param name="SimpleName">The name with a title by the simple rule, where a better one can follow; null when the title is final.</param>
    /// <param name="FileName">Includes the audio extension. Older lists only recorded names for pending titles.</param>
    public sealed record Entry(string Folder, long Length, long Ticks, bool Edits, string? SimpleName, string? FileName = null);
    public sealed record Work(Entry Entry, string AudioPath)
    {
        /// <summary>Check again just before writing. A queue can take long enough for the user to replace the audio.</summary>
        public bool CanFinish(string path) => !Entry.Edits || new FileInfo(path) is { Exists: true } f && Is(Entry, f);

        /// <summary>The note still has the name that Jotter gave it in a hurry; one that the user chose stays.</summary>
        public bool NewTitle => Entry.SimpleName != null && Entry.SimpleName == Path.GetFileNameWithoutExtension(AudioPath);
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
            try { if (file != null && File.Exists(file)) entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(file))
                    // One build of 1.3.0-Alpha1 also listed titles of an online service, for the local AI to make them again. They stay
                    // as they are now: read here, such an entry has nothing left to do.
                    ?.Where(e => e is { Folder: not null } && (e.Edits || e.SimpleName != null)).ToList(); }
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

    static bool CanFollowRename(Entry e, FileInfo candidate)
    {
        // A title alone is harmless: NewTitle will leave a different name alone.
        if (!e.Edits) return true;
        if (e.FileName != null && !FileNames.Same(Path.GetExtension(e.FileName), candidate.Extension)) return false;
        var old = e.FileName == null ? e.SimpleName : Path.GetFileNameWithoutExtension(e.FileName);
        if (old == null) return true;   // older, nameless entry with a unique size and time
        // Date and counter survive a title change. Size and time alone might belong to a different recording.
        return NoteNaming.RecordingKey(old) is { } key && key == NoteNaming.RecordingKey(Path.GetFileNameWithoutExtension(candidate.Name));
    }

    public void Add(string audioPath, bool edits, bool simpleTitle)
    {
        if (!edits && !simpleTitle) return;
        var f = new FileInfo(audioPath);
        if (!f.Exists) return;
        lock (gate)
        {
            var dir = f.DirectoryName!;
            var name = Path.GetFileNameWithoutExtension(audioPath);
            bool SameName(Entry e) => FileNames.Same(e.Folder, dir) && (e.FileName != null
                ? FileNames.Same(e.FileName, f.Name)
                : e.SimpleName != null && FileNames.Same(e.SimpleName, name));
            // Drive can add audio edits for a note the tray already queued for a better title.
            simpleTitle |= Known.Exists(e => SameName(e) && Is(e, f) && e.SimpleName == name);
            Known.RemoveAll(SameName);
            Known.Add(new(dir, f.Length, f.LastWriteTimeUtc.Ticks, edits, simpleTitle ? name : null, f.Name));
            Save();
        }
    }

    /// <summary>The run is about to handle this recording like any new one, with its audio edits: nothing is left for later.</summary>
    public void Drop(string audioPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(audioPath))!;
        lock (gate)
            if (Known.RemoveAll(e => e.FileName != null && FileNames.Same(e.FileName, Path.GetFileName(audioPath)) && FileNames.Same(e.Folder, dir)) > 0) Save();
    }

    public bool Any(string folder)
    {
        var dir = Path.GetFullPath(folder);
        lock (gate) return Known.Exists(e => FileNames.Same(e.Folder, dir));
    }

    /// <summary>What is to do in this folder now, the newest first. Entries whose recording is gone or has other audio are dropped.</summary>
    public List<Work> Take(string folder)
    {
        if (!Any(folder) || !Directory.Exists(folder)) return [];   // a drive that is away says nothing about its notes
        var dir = Path.GetFullPath(folder);
        var audio = new DirectoryInfo(dir).EnumerateFiles().Where(f => NoteFiles.IsAudio(f.Name)).ToList();
        // A Windows folder can be set to tell upper and lower case apart: two such names must not end the run.
        var byName = audio.DistinctBy(f => f.Name, FileNames.Comparer).ToDictionary(f => f.Name, FileNames.Comparer);
        ILookup<string, FileInfo>? byStem = null;
        ILookup<(long, long), FileInfo>? byStamp = null;
        lock (gate)
        {
            var work = new List<Work>();
            var here = Known.Where(e => FileNames.Same(e.Folder, dir)).ToLookup(e => (e.Length, e.Ticks));
            var dropped = new HashSet<Entry>();
            foreach (var group in here)
            foreach (var e in group)
            {
                FileInfo? match = null;
                if (e.FileName != null) byName.TryGetValue(e.FileName, out match);
                else if (e.SimpleName is { } name)
                {
                    byStem ??= audio.ToLookup(f => Path.GetFileNameWithoutExtension(f.Name), FileNames.Comparer);
                    match = byStem[name].FirstOrDefault(f => Is(e, f)) ?? byStem[name].FirstOrDefault();
                }
                // A rename is plausible only for one recording and one entry.
                if (match == null && group.Count() == 1)
                {
                    byStamp ??= audio.ToLookup(f => (f.Length, f.LastWriteTimeUtc.Ticks));
                    var candidates = byStamp[group.Key];
                    if (candidates.Count() == 1 && CanFollowRename(e, candidates.First())) match = candidates.First();
                }
                if (match != null && Is(e, match)) work.Add(new(e, match.FullName));
                else { Log.Info("Recording changed, missing or ambiguous: " + (e.FileName ?? e.SimpleName ?? e.Folder)); dropped.Add(e); }
            }
            if (dropped.Count != 0) { Known.RemoveAll(dropped.Contains); Save(); }
            return work.OrderByDescending(w => w.Entry.Ticks).ToList();
        }
    }

    /// <summary>The title is done (or not to be had): only the audio edits are left.</summary>
    public Entry Titled(Entry entry, string audioPath)
    {
        var next = entry with { SimpleName = null, FileName = Path.GetFileName(audioPath) };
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
