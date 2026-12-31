using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>Local edit receipts. Renaming a recording keeps its write time and bytes.
/// A gain of one or a lack of silence is not evidence that Jotter edited a file.</summary>
public sealed class AudioEditHistory(string directory)
{
    /// <summary>
    /// What was done to one version of a recording. <see cref="Original"/> is the untouched copy on this computer (null when
    /// there is none), <see cref="OriginalHash"/> its SHA-256, which also travels with the recording through Drive, so the
    /// copy is found again when the recording comes back edited further or renamed by another device.
    /// <see cref="Pristine"/>: only states were recorded, the audio is still as it was made (so a backup of it is the original).
    /// <see cref="Denoised"/>: steady background noise was turned down (<see cref="NoiseReducer"/>), here or by the phone app.
    /// </summary>
    public sealed record Edit(bool Normalized, bool Trimmed, string? Original, string? OriginalHash, bool Declicked = false, bool Pristine = false, bool Denoised = false)
    {
        /// <summary>The Drive mark letters in their fixed order: N normalized, T trimmed, D de-clicked, R noise removed.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public string Flags => (Normalized ? "N" : "") + (Trimmed ? "T" : "") + (Declicked ? "D" : "") + (Denoised ? "R" : "");
        [System.Text.Json.Serialization.JsonIgnore] public bool Any => Normalized || Trimmed || Declicked || Denoised;
        /// <summary>The audio was never changed and no copy of it is kept: the next edit has to keep one.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool Unsaved => Pristine && Original == null;
    }

    static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>Drive property with the operations and the digest of the edited file.</summary>
    public const string Property = "jotterAudio";
    /// <summary>Drive property with the digest of the untouched original (the copy itself never leaves the device that made it).</summary>
    public const string OriginProperty = "jotterOrigin";

    static bool IsDigest(string? text) => text != null && Regex.IsMatch(text, "^[A-F0-9]{64}$");

    // The only data shared with Drive: the operations, the digest of the *edited* file and the digest
    // of the original. The backup's name and path never leave this device.
    /// <summary>The values of <see cref="Property"/> and <see cref="OriginProperty"/> for a file; null when Jotter did not edit it.</summary>
    public (string Mark, string? Origin)? ExportMark(string path)
    {
        if (!Loudness.CanNormalize(path) || !Directory.Exists(directory)) return null;
        var digest = Hash(path);
        var edit = Load(Receipt(path, digest));
        if (edit == null || !edit.Any) return null; // a restored original carries no mark
        // Audio that only got a state (nothing was encoded) is still its own original: its own digest as the origin tells the
        // other devices so, and their first real edit then keeps a copy of it.
        var origin = IsDigest(edit.OriginalHash) ? edit.OriginalHash : edit.Pristine ? digest : null;
        return (edit.Flags + ":" + digest, origin);
    }

    /// <summary>
    /// Takes over what another device recorded for exactly this audio (<paramref name="mark"/>) and which original it was made
    /// from (<paramref name="origin"/>). A receipt of our own keeps its link to our original; states recorded elsewhere for the
    /// same audio are added. Returns true when the receipt changed.
    /// </summary>
    public bool Import(string path, string? mark, string? origin = null)
    {
        if (!Loudness.CanNormalize(path) || mark == null) return false;
        var fields = mark.Split(':');
        if (fields.Length != 2 || !Regex.IsMatch(fields[0], "^(?=.)N?T?D?R?$") || Hash(path) != fields[1]) return false;
        if (!IsDigest(origin)) origin = null;
        var receipt = Receipt(path, fields[1]);
        var existing = Load(receipt);
        var edit = existing == null
            // An origin equal to the audio itself: the other device only recorded states, the audio is still as it was made.
            ? new Edit(fields[0].Contains('N'), fields[0].Contains('T'), null, origin, fields[0].Contains('D'), Pristine: origin == fields[1], Denoised: fields[0].Contains('R'))
            : existing with
            {
                Normalized = existing.Normalized || fields[0].Contains('N'), Trimmed = existing.Trimmed || fields[0].Contains('T'),
                Declicked = existing.Declicked || fields[0].Contains('D'), Denoised = existing.Denoised || fields[0].Contains('R'),
                OriginalHash = existing.OriginalHash ?? origin,
            };
        if (edit == existing) return false;
        Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(receipt, JsonSerializer.Serialize(edit));
        return true;
    }

    /// <summary>The first part of a receipt's name: the version of the file by folder, type, time and size.</summary>
    static string Version(string path)
    {
        var file = new FileInfo(path);
        var key = $"{file.DirectoryName}|{file.Extension}|{file.LastWriteTimeUtc.Ticks}|{file.Length}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToUpperInvariant())));
    }

    string Receipt(string path, string? digest = null) => Path.Combine(directory, Version(path) + "-" + (digest ?? Hash(path)) + ".json");

    static Edit? Load(string receipt) => File.Exists(receipt)
        ? JsonSerializer.Deserialize<Edit>(File.ReadAllText(receipt)) : null;

    // Every original a receipt on this computer points to, by its digest; read from the receipts when first needed.
    Dictionary<string, List<string>>? originals;
    readonly object gate = new();

    void Known(string hash, string original)
    {
        lock (gate)
        {
            if (originals == null) return;   // not read yet: the receipt just written is found when it is
            if (!originals.TryGetValue(hash, out var list)) originals[hash] = list = new();
            if (!list.Contains(original)) list.Add(original);
        }
    }

    static bool IsOriginal(string original, string path, string? hash) =>
        File.Exists(original) && Path.GetExtension(original).Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)
        && Hash(original) == hash;

    /// <summary>The untouched copy with this digest that some receipt here points to, if it is still there.</summary>
    string? FindOriginal(string hash, string path)
    {
        List<string> candidates;
        lock (gate)
        {
            if (originals == null)
            {
                originals = new();
                foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
                {
                    try
                    {
                        if (Load(file) is not { Original: { } o, OriginalHash: { } h }) continue;
                        if (!originals.TryGetValue(h, out var list)) originals[h] = list = new();
                        if (!list.Contains(o)) list.Add(o);
                    }
                    catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
                }
            }
            if (!originals.TryGetValue(hash, out var found)) return null;
            candidates = found.ToList();
        }
        return candidates.FirstOrDefault(c => IsOriginal(c, path, hash));
    }

    /// <summary>True when an untouched original with this digest is on this computer.</summary>
    public bool HasOriginal(string hash, string path) => Directory.Exists(directory) && FindOriginal(hash.ToUpperInvariant(), path) != null;

    /// <summary>
    /// Takes <paramref name="original"/> (fetched from Drive, see <see cref="DriveSync"/>) as the untouched original with this digest:
    /// every recording made from it finds it again, so Restore works here although another device made the edit.
    /// </summary>
    public bool AdoptOriginal(string original, string hash)
    {
        hash = hash.ToUpperInvariant();
        if (!IsDigest(hash) || !File.Exists(original) || Hash(original) != hash) return false;
        Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(Receipt(original, hash), JsonSerializer.Serialize(new Edit(false, false, original, hash, Pristine: true)));
        Known(hash, original);
        return true;
    }

    public Edit? Read(string path)
    {
        if (!Directory.Exists(directory)) return null;
        var edit = Load(Receipt(path));
        if (edit == null) return null;
        // A pruned backup may later be replaced by a different file under the same name.
        if (edit.Original is { } original && IsOriginal(original, path, edit.OriginalHash)) return edit;
        // Edited further or renamed by another device and synced back: the original is the one an earlier receipt kept.
        return edit with { Original = edit.OriginalHash is { } hash ? FindOriginal(hash, path) : null };
    }

    /// <summary>
    /// What <see cref="Read"/> will most likely say, without reading the recording or its original: for the first look at a note,
    /// until Read has answered. False when that cannot be told.
    /// </summary>
    public bool TryPeek(string path, out Edit? edit)
    {
        edit = null;
        try
        {
            if (!Directory.Exists(directory)) return true;
            var receipts = Directory.GetFiles(directory, Version(path) + "-*.json");
            if (receipts.Length == 0) return true;
            if (receipts.Length > 1 || Load(receipts[0]) is not { } found) return false;
            // Another recording with the same size and time: only the content says whose receipt this is.
            var file = new FileInfo(path);
            if (file.Directory!.EnumerateFiles("*" + file.Extension).Count(f => f.Length == file.Length && f.LastWriteTimeUtc == file.LastWriteTimeUtc) > 1) return false;
            if (found.Original == null || !File.Exists(found.Original))
            {
                string? other = null;
                lock (gate)
                    if (found.OriginalHash is { } hash && originals?.TryGetValue(hash, out var list) == true) other = list.FirstOrDefault(File.Exists);
                found = found with { Original = other };
            }
            edit = found;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The user brought this recording back to its original (here, or on another device while the original is known here):
    /// nothing may edit it again by itself.
    /// </summary>
    public bool WasRestored(string path)
    {
        if (!Directory.Exists(directory)) return false;
        var digest = Hash(path);
        return Load(Receipt(path, digest)) is { } edit ? !edit.Any : FindOriginal(digest, path) != null;
    }

    /// <summary>Record the completed encode before publishing it. A later trim or gain change
    /// keeps the first original, never the intermediate version. The temp file has the same extension.</summary>
    public void Commit(string path, string encoded, bool normalized, bool trimmed, string? backup, bool declicked = false, bool denoised = false)
    {
        if (!normalized && !trimmed && !declicked && !denoised) return;
        var previous = Read(path);
        var sourceHash = Hash(path);
        var digest = Hash(encoded);
        if (digest == sourceHash) return;
        if (backup != null && Hash(backup) != sourceHash)
            throw new IOException("The recording changed during processing.");
        // Still the audio as it was recorded (no receipt, or only states were recorded): the backup is its original.
        var fresh = previous == null || previous.Unsaved;
        var edit = new Edit(normalized || previous?.Normalized == true, trimmed || previous?.Trimmed == true,
            fresh ? backup : previous!.Original,
            fresh && backup != null ? sourceHash : previous?.OriginalHash,
            declicked || previous?.Declicked == true, Denoised: denoised || previous?.Denoised == true);
        Directory.CreateDirectory(directory);
        AtomicFile.WriteAllText(Receipt(encoded, digest), JsonSerializer.Serialize(edit));
        if (edit is { Original: { } o, OriginalHash: { } h }) Known(h, o);
        Replace(encoded, path, sourceHash);
    }

    /// <summary>How long an edited recording waits for its place while something reads the recording.</summary>
    static readonly TimeSpan ReplaceWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Windows refuses to replace a file that anything has open (the player, a virus scanner, a sync program). That passes, but
    /// a new recording gets only this one chance to be processed before its transcript is made: so it is tried again for a while.
    /// </summary>
    static void Replace(string encoded, string path, string sourceHash)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        for (var first = true; ; first = false)
        {
            if (!first && Hash(path) != sourceHash) throw new IOException("The recording changed during processing.");
            try { File.Move(encoded, path, overwrite: true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && waited.Elapsed < ReplaceWait && File.Exists(encoded) && File.Exists(path))
            {
                if (first) Log.Info($"The recording is in use, waiting to replace it ({ex.Message}): {path}");
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>Record an action that left the audio as it was: the recording was already at the target loudness
    /// or had no thumps, or it counted as normalized before another edit wrote its first receipt.
    /// <paramref name="touch"/> renews the write time, so Drive sync uploads the file with its new mark.</summary>
    public void Mark(string path, bool normalized = false, bool declicked = false, bool touch = false, bool denoised = false)
    {
        if (!normalized && !declicked && !denoised) return;
        var previous = Read(path);
        var before = previous ?? new Edit(false, false, null, null, Pristine: true);
        var edit = before with { Normalized = before.Normalized || normalized, Declicked = before.Declicked || declicked, Denoised = before.Denoised || denoised };
        if (edit == previous) return;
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
