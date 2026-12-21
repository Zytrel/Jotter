using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// Remembers which notes the user has not opened yet (the green dot in the notes list) across restarts. Notes are keyed by name;
/// a rename done by the app is carried over with <see cref="Rename"/>. The first time a folder is seen, every existing note counts as read.
/// </summary>
public sealed class UnreadTracker
{
    sealed class State
    {
        public string Folder { get; set; } = "";
        public List<string> Known { get; set; } = new();
        public List<string> Unread { get; set; } = new();
        public List<string> Opened { get; set; } = new();
    }

    readonly string path;
    readonly HashSet<string> known = new(FileNames.Comparer);
    readonly HashSet<string> unread = new(FileNames.Comparer);
    readonly HashSet<string> opened = new(FileNames.Comparer);   // notes the user opened here (shared with other devices through Drive, see ReadMarks)
    string folder = "";
    bool initialized;

    public UnreadTracker(string statePath) => path = statePath;

    /// <summary>State file next to the settings file (Debug and Release stay separate like the settings).</summary>
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(Settings.PathOnDisk)!, "unread.json");

    public bool IsUnread(string name) => unread.Contains(name);
    public bool Any => unread.Count > 0;
    public int Count => unread.Count;

    /// <summary>Call with the names currently listed. Unknown names become unread, except on the first sight of the folder.</summary>
    /// <returns>True if anything changed.</returns>
    public bool Sync(string audioFolder, IReadOnlyCollection<string> names)
    {
        var changed = false;
        if (!initialized) { Load(); initialized = true; }
        var first = !FileNames.Same(folder, audioFolder);
        if (first) { folder = audioFolder; known.Clear(); unread.Clear(); opened.Clear(); changed = true; }
        foreach (var n in names)
            if (known.Add(n)) { if (!first) unread.Add(n); changed = true; }
        // Forget notes that are gone, so the file does not grow forever.
        var present = new HashSet<string>(names, FileNames.Comparer);
        changed |= known.RemoveWhere(n => !present.Contains(n)) > 0;
        changed |= unread.RemoveWhere(n => !present.Contains(n)) > 0;
        changed |= opened.RemoveWhere(n => !present.Contains(n)) > 0;
        if (changed) Save();
        return changed;
    }

    /// <returns>True if the note was unread.</returns>
    public bool MarkRead(string name)
    {
        if (!unread.Remove(name)) return false;
        opened.Add(name);
        Save();
        return true;
    }

    /// <summary>Notes opened on this device (to be marked as read on Drive).</summary>
    public IReadOnlyCollection<string> Opened => opened.ToList();

    /// <summary>Notes that are read on another device: no dot any more, and they never light up when they arrive here.</summary>
    /// <returns>True if a dot went away.</returns>
    public bool ApplyRead(IEnumerable<string> names)
    {
        if (!initialized) { Load(); initialized = true; }
        var changed = false;
        var save = false;
        foreach (var n in names)
        {
            save |= known.Add(n);
            if (unread.Remove(n)) { changed = true; save = true; }
        }
        if (save) Save();
        return changed;
    }

    /// <summary>A note the app renamed keeps its read/unread state.</summary>
    public void Rename(string oldName, string newName)
    {
        if (FileNames.Same(oldName, newName)) return;
        var was = unread.Remove(oldName);
        if (opened.Remove(oldName)) opened.Add(newName);
        known.Remove(oldName);
        known.Add(newName);
        if (was) unread.Add(newName);
        Save();
    }

    void Load()
    {
        try
        {
            if (!File.Exists(path)) return;
            var s = JsonSerializer.Deserialize<State>(File.ReadAllText(path));
            if (s == null) return;
            folder = s.Folder ?? "";
            foreach (var n in s.Known ?? new()) known.Add(n);
            foreach (var n in s.Unread ?? new()) unread.Add(n);
            foreach (var n in s.Opened ?? new()) opened.Add(n);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            known.Clear(); unread.Clear(); opened.Clear(); folder = "";   // treated as first run: nothing lights up
            Log.Error("Unread state could not be read; starting fresh", ex);
        }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(new State { Folder = folder, Known = known.ToList(), Unread = unread.ToList(), Opened = opened.ToList() }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Unread state could not be saved", ex); }
    }
}
