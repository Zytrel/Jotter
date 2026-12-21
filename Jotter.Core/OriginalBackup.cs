namespace Jotter.Core;

/// <summary>
/// Copies a recording to the backup folder before Jotter changes or deletes it (loudness normalization replaces the original in place).
/// The copy keeps the original file name; an existing backup is never overwritten.
/// </summary>
public sealed class OriginalBackup(string folder)
{
    public const string DefaultSubfolder = "Backup";

    public string Folder { get; } = folder;

    /// <summary>The backup folder for the settings: the chosen one, or a "Backup" subfolder of the audio folder. Null when backups are off or no usable folder is known.</summary>
    public static OriginalBackup? FromSettings(bool enabled, string backupFolder, string audioFolder)
    {
        if (!enabled) return null;
        var dir = ResolveFolder(backupFolder, audioFolder);
        return dir == null ? null : new OriginalBackup(dir);
    }

    public static string? ResolveFolder(string backupFolder, string audioFolder)
    {
        if (!string.IsNullOrWhiteSpace(backupFolder)) return backupFolder;
        return AudioFolder.IsSet(audioFolder) ? Path.Combine(audioFolder, DefaultSubfolder) : null;
    }

    /// <summary>Copies the file and returns the backup path. Throws if the copy cannot be made, so the caller leaves the original untouched.</summary>
    public string Backup(string path)
    {
        var target = FreePath(Path.GetFileName(path));
        File.Copy(path, target);
        Log.Info($"Backed up {path} to {target}");
        return target;
    }

    /// <summary>A path in the backup folder for a copy named <paramref name="fileName"/> that is not taken yet ("name (2).m4a" and so on).</summary>
    public string FreePath(string fileName)
    {
        Directory.CreateDirectory(Folder);
        var name = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var target = Path.Combine(Folder, name + ext);
        for (var i = 2; File.Exists(target); i++) target = Path.Combine(Folder, $"{name} ({i}){ext}");
        return target;
    }
}
