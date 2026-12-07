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
    }

    readonly string path;
    readonly HashSet<string> known = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> unread = new(StringComparer.OrdinalIgnoreCase);
    string folder = "";
    bool initialized;

    public UnreadTracker(string statePath) => path = statePath;

    /// <summary>State file next to the settings file (Debug and Release stay separate like the settings).</summary>
    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(Settings.PathOnDisk)!, "unread.json");

    public bool IsUnread(string name) => unread.Contains(name);
    public bool Any => unread.Count > 0;

    /// <summary>Call with the names currently listed. Unknown names become unread, except on the first sight of the folder.</summary>
    /// <returns>True if anything changed.</returns>
    public bool Sync(string audioFolder, IReadOnlyCollection<string> names)
    {
        var changed = false;
        if (!initialized) { Load(); initialized = true; }
        var first = !string.Equals(folder, audioFolder, StringComparison.OrdinalIgnoreCase);
        if (first) { folder = audioFolder; known.Clear(); unread.Clear(); changed = true; }
        foreach (var n in names)
            if (known.Add(n)) { if (!first) unread.Add(n); changed = true; }
        // Forget notes that are gone, so the file does not grow forever.
        var present = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        changed |= known.RemoveWhere(n => !present.Contains(n)) > 0;
        changed |= unread.RemoveWhere(n => !present.Contains(n)) > 0;
        if (changed) Save();
        return changed;
    }

    /// <returns>True if the note was unread.</returns>
    public bool MarkRead(string name)
    {
        if (!unread.Remove(name)) return false;
        Save();
        return true;
    }

    /// <summary>A note the app renamed keeps its read/unread state.</summary>
    public void Rename(string oldName, string newName)
    {
        if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase)) return;
        var was = unread.Remove(oldName);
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
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            known.Clear(); unread.Clear(); folder = "";   // treated as first run: nothing lights up
            Log.Error("Unread state could not be read; starting fresh", ex);
        }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(new State { Folder = folder, Known = known.ToList(), Unread = unread.ToList() }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Unread state could not be saved", ex); }
    }
}
