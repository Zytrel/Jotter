using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// The star of a note: starred notes are never deleted, neither by hand nor by a clean-up. <paramref name="At"/> is when it was
/// last set or removed (Unix milliseconds); between devices the last change wins, so removing a star travels too.
/// android/core Star does the same.
/// </summary>
public sealed record Star(bool On, long At)
{
    /// <summary>The Drive property of a note's recording (of the transcript for a note without one).</summary>
    public const string Property = "jotterStar";

    public string Encode() => (On ? "1|" : "0|") + At.ToString(CultureInfo.InvariantCulture);

    public static Star? Decode(string? text) =>
        text?.Split('|') is [var on, var at] && on is "0" or "1" && long.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var ms)
            ? new(on == "1", ms) : null;

    public enum Step { None, Push, Adopt }

    /// <summary>What a sync does for one note: the newer change wins.</summary>
    public static Step Decide(Star? local, Star? remote)
    {
        if (local == null) return remote == null ? Step.None : Step.Adopt;
        if (remote == null) return local.On ? Step.Push : Step.None;
        return local.At > remote.At ? Step.Push : remote.At > local.At ? Step.Adopt : Step.None;
    }
}

/// <summary>Remembers on this PC which notes are starred, by note name (without extension); renames take the star along.</summary>
public sealed class Stars(string? path = null)
{
    readonly string path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "stars.json");
    readonly object gate = new();
    Dictionary<string, string>? entries;

    Dictionary<string, string> All
    {
        get
        {
            if (entries != null) return entries;
            if (File.Exists(path))
            {
                // A file that cannot be opened is not "nothing is starred": that error goes to the caller, so that nothing gets deleted.
                var json = File.ReadAllText(path);
                try { return entries = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(); }
                catch (JsonException ex)
                {
                    Log.Error("The list of starred notes is damaged; it is kept as .damaged", ex);
                    File.Copy(path, path + ".damaged", overwrite: true);
                }
            }
            return entries = new();
        }
    }

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(entries));
    }

    static string Key(string name) => name.ToLowerInvariant();

    public Star? Get(string name)
    {
        lock (gate) return All.TryGetValue(Key(name), out var v) ? Star.Decode(v) : null;
    }

    public bool IsStarred(string name) => Get(name)?.On == true;

    /// <summary>Takes over a star as another device set it.</summary>
    public void Put(string name, Star star)
    {
        lock (gate) { All[Key(name)] = star.Encode(); Save(); }
    }

    /// <summary>The user sets or removes a star; it counts as newer than what was known here.</summary>
    public void Set(string name, bool on) =>
        Put(name, new(on, Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), (Get(name)?.At ?? 0) + 1)));

    /// <summary>The note has a new name.</summary>
    public void Move(string oldName, string newName)
    {
        lock (gate)
        {
            if (Key(oldName) == Key(newName) || !All.Remove(Key(oldName), out var v)) return;
            All[Key(newName)] = v;
            Save();
        }
    }

    /// <summary>
    /// Which kept copies (backups, replaced versions) a clean-up must leave: those named like a starred note (copies of one name
    /// get " (2)" and so on), and the originals of starred recordings, which keep the name they had before their title.
    /// </summary>
    public Func<string, bool> CopiesToKeep(string audioFolder, AudioEditHistory? history = null)
    {
        var originals = new HashSet<string>(FileNames.Comparer);
        if (history != null && Directory.Exists(audioFolder))
            foreach (var file in Directory.EnumerateFiles(audioFolder).Where(NoteFiles.IsAudio))
                if (IsStarred(Path.GetFileNameWithoutExtension(file)) && history.Read(file)?.Original is { } original) originals.Add(Path.GetFullPath(original));
        return copy =>
        {
            var name = Path.GetFileNameWithoutExtension(copy);
            return IsStarred(name) || IsStarred(Regex.Replace(name, @" \(\d+\)$", "")) || originals.Contains(Path.GetFullPath(copy));
        };
    }

    /// <summary>Shares the stars through Drive. Call after the file sync, with its listing. True when a star here changed.</summary>
    public async Task<bool> SyncAsync(IDriveApi api, IReadOnlyList<DriveFile> listing, CancellationToken ct = default)
    {
        var changed = false;
        var notes = listing.Where(f => !f.IsFolder && DriveSync.IsSupported(f.Name))
            .GroupBy(f => Path.GetFileNameWithoutExtension(f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var note in notes)
        {
            var local = Get(note.Key);
            var remote = note.Select(f => Star.Decode(f.Star)).Where(s => s != null).MaxBy(s => s!.At);
            switch (Star.Decide(local, remote))
            {
                case Star.Step.Push:
                    ct.ThrowIfCancellationRequested();
                    var main = note.OrderBy(f => NoteIds.IsTranscript(f.Name)).First();
                    await api.SetStarAsync(main.Id, local!.Encode(), ct);
                    break;
                case Star.Step.Adopt:
                    changed |= remote!.On != IsStarred(note.Key);
                    Put(note.Key, remote);
                    break;
            }
        }
        return changed;
    }
}
