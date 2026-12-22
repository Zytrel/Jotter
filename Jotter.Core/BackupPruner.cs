namespace Jotter.Core;

/// <summary>
/// Optional clean-up of old backups. Off by default; nothing is ever deleted unless the user enables it.
/// Only audio files directly inside the backup folder are touched; the age is the time the backup copy was made (file creation time), not the recording's date.
/// </summary>
public static class BackupPruner
{
    public const string Days = "days", Weeks = "weeks", Months = "months";
    public static readonly string[] Units = [Days, Weeks, Months];

    /// <summary>Files created before this moment are too old. Null when the setting is not usable (value below 1).</summary>
    public static DateTime? Cutoff(int value, string unit, DateTime nowUtc)
    {
        if (value < 1) return null;
        try
        {
            return unit switch
            {
                Weeks => nowUtc.AddDays(-7.0 * value),
                Months => nowUtc.AddMonths(-value),
                _ => nowUtc.AddDays(-(double)value),
            };
        }
        catch (ArgumentOutOfRangeException) { return null; }   // absurdly large value: reaches before year 1, so nothing is old enough
    }

    /// <summary>
    /// Deletes backups older than the period and returns their paths. Never throws for a single file; skips anything unsafe.
    /// The folder is refused when it is, or contains, the audio folder (that would delete the recordings themselves), or when it is a link.
    /// With <paramref name="transcriptsToo"/>, transcripts (.txt) go as well (the ".replaced" folder of the sync keeps both).
    /// </summary>
    public static List<string> Prune(string backupFolder, string audioFolder, int value, string unit, DateTime nowUtc, Func<string, DateTime>? ageOf = null, bool transcriptsToo = false, Func<string, bool>? keep = null)
    {
        var removed = new List<string>();
        if (Cutoff(value, unit, nowUtc) is not { } cutoff || string.IsNullOrWhiteSpace(backupFolder) || !Directory.Exists(backupFolder)) return removed;
        ageOf ??= p => File.GetCreationTimeUtc(p);
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(backupFolder));
            if (Path.GetPathRoot(root) == root) { Log.Info("Backup prune skipped: the backup folder is a drive root"); return removed; }
            if (new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint)) { Log.Info("Backup prune skipped: the backup folder is a link"); return removed; }
            if (AudioFolder.IsSet(audioFolder))
            {
                var audio = Path.TrimEndingDirectorySeparator(Path.GetFullPath(audioFolder));
                var cmp = FileNames.Comparison;
                if (audio.Equals(root, cmp) || audio.StartsWith(root + Path.DirectorySeparatorChar, cmp))
                { Log.Info("Backup prune skipped: the backup folder is, or contains, the audio folder"); return removed; }
            }
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var ext = Path.GetExtension(file).ToLowerInvariant();
                    if (!NoteProcessor.Extensions.Contains(ext) && !(transcriptsToo && ext == ".txt")) continue;
                    if (new FileInfo(file).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;   // never follow links out of the folder
                    if (ageOf(file) >= cutoff || keep?.Invoke(file) == true) continue;
                    File.Delete(file);
                    removed.Add(file);
                    Log.Info($"Backup pruned (older than {value} {unit}): {file}");
                }
                catch (Exception ex) { Log.Error("Backup prune could not remove " + file, ex); }
            }
        }
        catch (Exception ex) { Log.Error("Backup prune failed", ex); }
        if (removed.Count > 0) Log.Info($"Backup prune removed {removed.Count} file(s) from {backupFolder}");
        return removed;
    }
}
