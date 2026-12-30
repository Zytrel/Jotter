using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// New recordings that an online service transcribed while Jotter was in the tray without processing anything on this PC
/// ("Stay active in the tray" off): their audio edits, and a title by the local AI model, are still to do when Jotter is opened.
/// A recording is found by name, or after a rename by its size and time if unambiguous. When its audio is not the
/// same any more (edited by hand, restored, replaced by another device), nothing is left to do for it.
/// <para>Also the notes with a title from an online service while the local AI is switched on: it makes the title again the next
/// time Jotter is opened. The list is on this PC only, so one PC does it, and only once.</para>
/// </summary>
public sealed class LaterWork(string? file = null)
{
    /// <param name="Edits">The audio edits that are switched on have not run.</param>
    /// <param name="SimpleName">The name with a title by the simple rule, where a better one can follow; null when the title is final.</param>
    /// <param name="CloudName">The name with a title of the online service, which the local AI makes again; null when there is none.</param>
    /// <param name="Waits">The new title waits until Jotter is opened the next time (<see cref="Opened"/>).</param>
    /// <param name="FileName">Includes the audio extension. Older lists only recorded names for pending titles.</param>
    public sealed record Entry(string Folder, long Length, long Ticks, bool Edits, string? SimpleName, string? CloudName = null, bool Waits = false, string? FileName = null);
    public sealed record Work(Entry Entry, string AudioPath)
    {
        /// <summary>Check again just before writing. A queue can take long enough for the user to replace the audio.</summary>
        public bool CanFinish(string path) => !Entry.Edits || new FileInfo(path) is { Exists: true } f && Is(Entry, f);

        /// <summary>The note still has the name that Jotter gave it in a hurry; one that the user chose stays.</summary>
        public bool NewTitle => !Entry.Waits && (Entry.SimpleName ?? Entry.CloudName) is { } given && given == Path.GetFileNameWithoutExtension(AudioPath);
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

    static bool CanFollowRename(Entry e, FileInfo candidate)
    {
        // A title alone is harmless: NewTitle will leave a different name alone.
        if (!e.Edits) return true;
        if (e.FileName != null && !FileNames.Same(Path.GetExtension(e.FileName), candidate.Extension)) return false;
        var old = e.FileName == null ? e.SimpleName ?? e.CloudName : Path.GetFileNameWithoutExtension(e.FileName);
        if (old == null) return true;   // older, nameless entry with a unique size and time
        // Date and counter survive a title change. Size and time alone might belong to a different recording.
        return NoteNaming.RecordingKey(old) is { } key && key == NoteNaming.RecordingKey(Path.GetFileNameWithoutExtension(candidate.Name));
    }

    /// <param name="cloudTitle">The online service made the title, and the local AI is to make it again.</param>
    /// <param name="waits">Not in this session of the open window, but when it is opened the next time.</param>
    public void Add(string audioPath, bool edits, bool simpleTitle, bool cloudTitle = false, bool waits = false)
    {
        if (!edits && !simpleTitle && !cloudTitle) return;
        var f = new FileInfo(audioPath);
        if (!f.Exists) return;
        lock (gate)
        {
            var dir = f.DirectoryName!;
            var name = Path.GetFileNameWithoutExtension(audioPath);
            Known.RemoveAll(e => FileNames.Same(e.Folder, dir) && (e.FileName != null
                ? FileNames.Same(e.FileName, f.Name)
                : (e.SimpleName ?? e.CloudName) is { } old && FileNames.Same(old, name)));
            Known.Add(new(dir, f.Length, f.LastWriteTimeUtc.Ticks, edits, simpleTitle ? name : null, !simpleTitle && cloudTitle ? name : null, waits && !simpleTitle && cloudTitle, f.Name));
            Save();
        }
    }

    /// <summary>Is there something to do in this folder now?</summary>
    public bool Any(string folder)
    {
        var dir = Path.GetFullPath(folder);
        lock (gate) return Known.Exists(e => IsDue(e) && FileNames.Same(e.Folder, dir));
    }

    static bool IsDue(Entry e) => e.Edits || !e.Waits;

    /// <summary>Jotter was opened: the titles that waited for it can be made now.</summary>
    public void Opened()
    {
        lock (gate)
        {
            if (!Known.Exists(e => e.Waits)) return;
            entries = Known.Select(e => e with { Waits = false }).ToList();
            Save();
        }
    }

    /// <summary>The user cancelled: the titles of the online service stay until Jotter is opened the next time.</summary>
    public void Postpone()
    {
        lock (gate)
        {
            if (!Known.Exists(e => e is { CloudName: not null, Waits: false })) return;
            entries = Known.Select(e => e.CloudName != null ? e with { Waits = true } : e).ToList();
            Save();
        }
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
            foreach (var e in group.Where(IsDue))
            {
                FileInfo? match = null;
                if (e.FileName != null) byName.TryGetValue(e.FileName, out match);
                else if ((e.SimpleName ?? e.CloudName) is { } name)
                {
                    byStem ??= audio.ToLookup(f => Path.GetFileNameWithoutExtension(f.Name), FileNames.Comparer);
                    match = byStem[name].FirstOrDefault(f => Is(e, f)) ?? byStem[name].FirstOrDefault();
                }
                // A rename is plausible only for one recording and one entry (including titles that still wait).
                if (match == null && group.Count() == 1)
                {
                    byStamp ??= audio.ToLookup(f => (f.Length, f.LastWriteTimeUtc.Ticks));
                    var candidates = byStamp[group.Key];
                    if (candidates.Count() == 1 && CanFollowRename(e, candidates.First())) match = candidates.First();
                }
                // A cloud title alone can still be improved after an audio edit.
                if (match != null && (!e.Edits && e.CloudName != null || Is(e, match))) work.Add(new(e, match.FullName));
                else { Log.Info("Recording changed, missing or ambiguous: " + (e.FileName ?? e.SimpleName ?? e.CloudName ?? e.Folder)); dropped.Add(e); }
            }
            if (dropped.Count != 0) { Known.RemoveAll(dropped.Contains); Save(); }
            return work.OrderByDescending(w => w.Entry.Ticks).ToList();
        }
    }

    /// <summary>The title is done (or not to be had): only the audio edits are left.</summary>
    public Entry Titled(Entry entry, string audioPath)
    {
        var next = entry with { SimpleName = null, CloudName = null, Waits = false, FileName = Path.GetFileName(audioPath) };
        lock (gate)
        {
            var i = Known.IndexOf(entry);
            if (i >= 0) { Known[i] = next; Save(); }
        }
        return next;
    }

    /// <summary>All of it is done. A title that waits for the next opening stays on the list.</summary>
    public void Done(Entry entry)
    {
        lock (gate)
        {
            if (!Known.Remove(entry)) return;
            if (entry.Waits) Known.Add(entry with { Edits = false });
            Save();
        }
    }
}
