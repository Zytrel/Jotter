using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jotter.Core;

/// <summary>Local edit receipts. Renaming a recording keeps its write time and bytes.
/// A gain of one or a lack of silence is not evidence that Jotter edited a file.</summary>
public sealed class AudioEditHistory(string directory)
{
    public sealed record Edit(bool Normalized, bool Trimmed, string? Original, string? OriginalHash);

    static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public const string Property = "jotterAudio";

    // The only data shared with Drive: operations and the digest of the *edited*
    // file. The backup name, path and original digest never leave this device.
    public string? Export(string path)
    {
        if (!Loudness.CanNormalize(path) || !Directory.Exists(directory)) return null;
        var digest = Hash(path);
        var edit = Load(Receipt(path, digest));
        if (edit == null || !edit.Normalized && !edit.Trimmed) return null; // a restored original carries no mark
        return (edit.Normalized ? "N" : "") + (edit.Trimmed ? "T" : "") + ":" + digest;
    }

    public void Import(string path, string? mark)
    {
        if (!Loudness.CanNormalize(path) || mark == null) return;
        var fields = mark.Split(':');
        if (fields.Length != 2 || fields[0] is not ("N" or "T" or "NT") || Hash(path) != fields[1]) return;
        var receipt = Receipt(path, fields[1]);
        if (File.Exists(receipt)) return; // keep the link to our own original
        Directory.CreateDirectory(directory);
        var edit = new Edit(fields[0].Contains('N'), fields[0].Contains('T'), null, null);
        AtomicFile.WriteAllText(receipt, JsonSerializer.Serialize(edit));
    }

    string Receipt(string path, string? digest = null)
    {
        var file = new FileInfo(path);
        var key = $"{file.DirectoryName}|{file.Extension}|{file.LastWriteTimeUtc.Ticks}|{file.Length}";
        var prefix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant())));
        return Path.Combine(directory, prefix + "-" + (digest ?? Hash(path)) + ".json");
    }

    static Edit? Load(string receipt) => File.Exists(receipt)
        ? JsonSerializer.Deserialize<Edit>(File.ReadAllText(receipt)) : null;

    public Edit? Read(string path)
    {
        if (!Directory.Exists(directory)) return null;
        var edit = Load(Receipt(path));
        if (edit?.Original is not { } original) return edit;
        // A pruned backup may later be replaced by a different file under the same name.
        if (!File.Exists(original) || !Path.GetExtension(original).Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)
            || Hash(original) != edit.OriginalHash)
            return edit with { Original = null, OriginalHash = null };
        return edit;
    }

    /// <summary>Record the completed encode before publishing it. A later trim or gain change
    /// keeps the first original, never the intermediate version. The temp file has the same extension.</summary>
    public void Commit(string path, string encoded, bool normalized, bool trimmed, string? backup)
    {
        if (!normalized && !trimmed) return;
        var previous = Read(path);
        var sourceHash = Hash(path);
        var digest = Hash(encoded);
        if (digest == sourceHash) return;
        if (backup != null && Hash(backup) != sourceHash)
            throw new IOException("The recording changed during processing.");
        var edit = new Edit(normalized || previous?.Normalized == true, trimmed || previous?.Trimmed == true,
            previous == null ? backup : previous.Original,
            previous == null && backup != null ? sourceHash : previous?.OriginalHash);
        Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(Receipt(encoded, digest), JsonSerializer.Serialize(edit));
        File.Move(encoded, path, overwrite: true);
    }

    /// <summary>Record that the recording is normalized although its audio stayed the same: it was already
    /// at the target loudness, or it counted as normalized before a trim wrote its first receipt.
    /// <paramref name="touch"/> renews the write time, so Drive sync uploads the file with its new mark.</summary>
    public void MarkNormalized(string path, bool touch = false)
    {
        var previous = Read(path);
        if (previous?.Normalized == true) return;
        var edit = (previous ?? new Edit(false, false, null, null)) with { Normalized = true };
        if (touch) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(Receipt(path), JsonSerializer.Serialize(edit));
    }

    /// <summary>Replace only the audio. Recheck both files after the user clicked Restore. The restored
    /// file gets a receipt with no edits that keeps the link to its backup: both actions are offered
    /// again, and the next edit reuses that backup instead of copying the same original once more.</summary>
    public void Restore(string path, Edit expected)
    {
        if (expected.Original == null || Read(path) != expected)
            throw new IOException("The recording or its original is no longer available.");
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp" + Path.GetExtension(path);
        try
        {
            File.Copy(expected.Original, tmp);
            if (Hash(tmp) != expected.OriginalHash || Read(path) != expected)
                throw new IOException("The recording or its original changed during restore.");
            File.SetLastWriteTimeUtc(tmp, DateTime.UtcNow);
            Directory.CreateDirectory(directory);
            AtomicFile.WriteAllText(Receipt(tmp, expected.OriginalHash),
                JsonSerializer.Serialize(new Edit(false, false, expected.Original, expected.OriginalHash)));
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
