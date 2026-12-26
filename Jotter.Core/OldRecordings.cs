using System.Globalization;

namespace Jotter.Core;

/// <summary>
/// The setting "Delete old recordings" as the devices share it: a property of the Drive folder. <paramref name="At"/> is when
/// the user last changed it (Unix milliseconds, 0 = never changed on this device); between devices the last change wins, so
/// switching it off travels too. android/core OldRule does the same.
/// </summary>
public sealed record OldRule(bool On, int Value, string Unit, long At)
{
    /// <summary>Reuse only the last successful check of this rule in this folder.</summary>
    public sealed class Cache
    {
        string? folder;
        OldRule? verified;

        public async Task<OldRule?> CheckAsync(IDriveApi api, string folderId, OldRule local, bool driveChanged, CancellationToken ct = default)
        {
            if (!driveChanged && folderId == folder && verified == local) return local;
            verified = null; // A failed or unreadable refresh must revoke the previous permission to delete.
            folder = folderId;
            verified = await SyncAsync(api, folderId, local, ct);
            return verified;
        }
    }

    /// <summary>The property of the Drive folder that holds the rule.</summary>
    public const string Property = "jotterDeleteOld";

    public string Encode() => string.Join('|', On ? "1" : "0", Value.ToString(CultureInfo.InvariantCulture), Unit, At.ToString(CultureInfo.InvariantCulture));

    /// <summary>Null for anything that is not a rule this version understands; such a value is never acted on.</summary>
    public static OldRule? Decode(string? text) =>
        text?.Split('|') is [var on, var value, var unit, var at] && on is "0" or "1"
        && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && OldRecordings.IsValid(n, unit)
        && long.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms > 0
            ? new(on == "1", n, unit, ms) : null;

    public enum Step { None, Push, Adopt }

    /// <summary>
    /// What a sync does: the newer change wins. A device where the setting was never touched (a new installation, the default
    /// "off") never writes over what the others share.
    /// </summary>
    public static Step Decide(OldRule local, OldRule? remote)
    {
        if (local.At <= 0) return remote == null ? Step.None : Step.Adopt;
        if (remote == null) return Step.Push;
        return local.At > remote.At ? Step.Push : remote.At > local.At ? Step.Adopt : Step.None;
    }

    /// <summary>
    /// Brings the rule of this device and the one on the Drive folder together and returns the rule that counts now.
    /// Null when Drive holds a value this version cannot read (a newer app wrote it): it is left alone, and the caller deletes nothing.
    /// </summary>
    public static async Task<OldRule?> SyncAsync(IDriveApi api, string folderId, OldRule local, CancellationToken ct = default)
    {
        var text = await api.GetPropertyAsync(folderId, Property, ct);
        var remote = Decode(text);
        if (!string.IsNullOrEmpty(text) && remote == null)
        {
            Log.Info("Drive: the shared \"Delete old recordings\" setting cannot be read by this version; nothing is deleted: " + text);
            return null;
        }
        switch (Decide(local, remote))
        {
            case Step.Push: await api.SetPropertyAsync(folderId, Property, local.Encode(), ct); return local;
            case Step.Adopt: return remote;
            default: return local;
        }
    }
}

/// <summary>
/// Optional clean-up of old notes. Off by default; nothing is ever removed unless the user enables it. The age is the
/// recording date fixed on Drive (<see cref="RecordedDate"/>), else the recording time in the note's name (a sync or a rename changes
/// the file's time); only a name without one falls back to the file's time.
/// Starred notes always stay; whether a recording has its transcript or title yet makes no difference. What is removed goes the
/// way a deletion by hand goes (<see cref="NoteFiles.Delete"/>).
/// </summary>
public static class OldRecordings
{
    public const string Days = "days", Weeks = "weeks", Months = "months", Years = "years";
    public static readonly string[] Units = [Days, Weeks, Months, Years];

    /// <summary>The longest period is 3 years, the shortest 1 day.</summary>
    public static int MaxValue(string unit) => unit switch { Days => 1095, Weeks => 156, Months => 36, Years => 3, _ => 0 };

    public static bool IsValid(int value, string unit) => value >= 1 && value <= MaxValue(unit);

    /// <summary>The value brought into the allowed range for its unit.</summary>
    public static int Clamp(int value, string unit) => Math.Clamp(value, 1, Math.Max(1, MaxValue(unit)));

    /// <summary>Notes recorded before this moment are old. Null when the period is not usable: nothing is old then.</summary>
    public static DateTime? Cutoff(int value, string unit, DateTime now) => !IsValid(value, unit) ? null : unit switch
    {
        Weeks => now.AddDays(-7.0 * value),
        Months => now.AddMonths(-value),
        Years => now.AddYears(-value),
        _ => now.AddDays(-value),
    };

    /// <summary>True when the second period deletes more than the first (it is shorter).</summary>
    public static bool IsShorter(int value, string unit, int thanValue, string thanUnit, DateTime now) =>
        Cutoff(value, unit, now) is { } a && (Cutoff(thanValue, thanUnit, now) is not { } b || a > b);

    /// <summary>
    /// When the note was recorded, for its age: the date fixed on Drive (<paramref name="stored"/>), else the time in its name, else
    /// the time of its file. A later date in the name beats the fixed one: a note that shows a recent date is never deleted as old.
    /// </summary>
    public static DateTime RecordedAt(string name, DateTime fileTime, DateTime? stored = null)
    {
        var named = NoteNaming.RecordedAt(name);
        return stored is { } s ? named > s ? named.Value : s : named ?? fileTime;
    }

    /// <param name="Old">The notes to remove, by name.</param>
    /// <param name="Starred">How many old notes stay because they are starred.</param>
    public sealed record Found(List<string> Old, int Starred);

    /// <summary>
    /// The notes of the folder that are older than the cutoff, also recordings that have no transcript or title yet. Left out:
    /// starred notes (counted) and whatever <paramref name="skip"/> names (the note in work, what Drive does not have yet).
    /// Throws when the stars cannot be read: then nothing may be removed. <paramref name="stored"/>: <see cref="DriveSync.RecordedDates"/>.
    /// </summary>
    public static Found Find(string folder, DateTime cutoff, Func<string, bool> isStarred, Func<string, bool>? skip = null,
        Func<string, DateTime?>? stored = null, Func<string, bool>? synced = null)
    {
        var old = new List<string>();
        var starred = 0;
        if (!AudioFolder.IsUsable(folder)) return new(old, 0);
        var files = NoteProcessor.ListFiles(folder);
        static bool IsText(string path) => Path.GetExtension(path).Equals(".txt", StringComparison.OrdinalIgnoreCase);
        var byName = files.ToLookup(f => Path.GetFileNameWithoutExtension(f), FileNames.Comparer);
        foreach (var name in NoteFiles.Names(files).Distinct(FileNames.Comparer))
        {
            var audio = byName[name].FirstOrDefault(NoteFiles.IsAudio);
            var text = byName[name].FirstOrDefault(IsText);
            if ((audio ?? text) is not { } file) continue;
            DateTime recorded;
            try { recorded = RecordedAt(name, File.GetLastWriteTime(file), stored?.Invoke(name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (recorded >= cutoff) continue;
            if (isStarred(name)) { starred++; continue; }
            if (skip?.Invoke(name) == true) continue;
            // Check every part of the note against Drive using the same directory listing, including a second audio format.
            if (synced != null && byName[name].Any(f => (NoteFiles.IsAudio(f) || IsText(f)) && !synced(f))) continue;
            old.Add(name);
        }
        return new(old, starred);
    }

    /// <summary>
    /// For a run: true for a file of a note that the clean-up takes at its next turn (older than the cutoff, not starred). Such a
    /// recording is not transcribed first. False when that cannot be said (the file is gone, the stars cannot be read).
    /// </summary>
    public static bool IsOld(string path, DateTime cutoff, Func<string, bool> isStarred, Func<string, DateTime?>? stored = null)
    {
        try
        {
            var name = Path.GetFileNameWithoutExtension(path);
            return File.Exists(path) && RecordedAt(name, File.GetLastWriteTime(path), stored?.Invoke(name)) < cutoff && !isStarred(name);
        }
        catch (Exception ex) { Log.Error("Old recordings: the age could not be read: " + path, ex); return false; }
    }

    /// <summary>Removes the notes; one that cannot be removed (open in another program, starred meanwhile) stays and is logged. Returns the removed ones.</summary>
    public static List<string> Remove(string folder, IEnumerable<string> names, Stars stars)
    {
        var removed = new List<string>();
        foreach (var name in names)
        {
            try
            {
                NoteFiles.Delete(folder, name, stars);
                removed.Add(name);
                Log.Info("Old recording removed: " + name);
            }
            catch (Exception ex) { Log.Error("Old recording could not be removed: " + name, ex); }
        }
        return removed;
    }
}
