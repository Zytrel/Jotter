namespace Jotter.Core;

/// <summary>
/// Remembers on disk what was measured about a recording (the waveform, the normalizing gain, the part a trim keeps, the
/// thumps, the pauses), so that opening a note after a restart does not decode the whole recording again. An entry belongs to one version
/// of a file (<see cref="Stamp"/>: type, size and time, which a rename keeps and an edit changes) and to one question (waveform
/// resolution, with or without the click filter). <paramref name="maker"/> names the way it was measured (<see cref="Measuring"/>):
/// entries made another way are not used. The folder stays small: <see cref="Prune"/> drops the entries of recordings that are
/// gone, and beyond <paramref name="max"/> entries the ones used longest ago go.
/// </summary>
public sealed class AnalysisStore(string dir, string maker = "", int max = 2000)
{
    public sealed record Entry(float[] Peaks, double Gain, double GainTrimmed, (double Start, double End)? Keep, int Thumps, IReadOnlyList<Pause>? Pauses = null);

    /// <summary>
    /// The way recordings are measured. Raise it whenever the same recording would give another waveform, gain, trim, thump count or
    /// pauses (ClickFilter, SilenceTrim, Loudness, Pauses, AudioTools.Analyze): every recording is then measured once more. It used
    /// to be the id of the build, and every new version of Jotter forgot what it knew about all recordings.
    /// </summary>
    public const string Measuring = "1";

    const int Magic = 0x4A414E32;   // "JAN2"
    const string Ending = ".analysis";

    /// <summary>Where the app keeps the entries. A Debug build has its own place: with another audio folder it would drop all of ours.</summary>
    public static string DefaultDir { get; } = Path.Combine(Path.GetDirectoryName(Settings.LogPath)!, "analysis");

    /// <summary>Tells one version of a recording from another. The name is not part of it: a renamed note keeps its entry.</summary>
    public static string Stamp(FileInfo file) => $"{file.Extension.TrimStart('.').ToLowerInvariant()}-{file.Length}-{file.LastWriteTimeUtc.Ticks}";

    /// <summary>The question an entry answers; part of its file name.</summary>
    public static string Question(int slices, bool declick, bool findThumps) => $"{slices}{(declick ? "d" : "")}{(findThumps ? "t" : "")}";

    readonly object gate = new();
    int written;
    bool othersGone;   // the entries of another way of measuring were dropped; this one writes none

    string PathOf(string stamp, string question) => Path.Combine(dir, $"{stamp}.{question}{Ending}");

    /// <summary>The entry for this version of a file; null when there is none or it cannot be used (then it is measured again).</summary>
    public Entry? Read(string stamp, string question)
    {
        var path = PathOf(stamp, question);
        try
        {
            lock (gate)
            {
                if (!File.Exists(path)) return null;
                Entry entry;
                using (var r = new BinaryReader(File.OpenRead(path)))
                {
                    if (r.ReadInt32() != Magic || r.ReadString() != maker) return null;
                    var count = r.ReadInt32();
                    if (count < 0 || count > 100_000) return null;
                    var peaks = new float[count];
                    for (int i = 0; i < count; i++) peaks[i] = r.ReadSingle();
                    double gain = r.ReadDouble(), gainTrimmed = r.ReadDouble();
                    (double, double)? keep = r.ReadBoolean() ? (r.ReadDouble(), r.ReadDouble()) : null;
                    var thumps = r.ReadInt32();
                    var silent = r.ReadInt32();
                    if (silent < 0 || silent > 100_000) return null;
                    var pauses = new Pause[silent];
                    for (int i = 0; i < silent; i++) pauses[i] = new(r.ReadInt32(), r.ReadInt32());
                    entry = new Entry(peaks, gain, gainTrimmed, keep, thumps, pauses);
                }
                try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // used now: not the next to go
                return entry;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException) { return null; }
    }

    public void Write(string stamp, string question, Entry entry)
    {
        var path = PathOf(stamp, question);
        var tmp = path + ".tmp";
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(dir);
                using (var w = new BinaryWriter(File.Create(tmp)))
                {
                    w.Write(Magic); w.Write(maker);
                    w.Write(entry.Peaks.Length);
                    foreach (var p in entry.Peaks) w.Write(p);
                    w.Write(entry.Gain); w.Write(entry.GainTrimmed);
                    w.Write(entry.Keep != null);
                    if (entry.Keep is { } keep) { w.Write(keep.Start); w.Write(keep.End); }
                    w.Write(entry.Thumps);
                    w.Write(entry.Pauses?.Count ?? 0);
                    foreach (var p in entry.Pauses ?? []) { w.Write(p.Start); w.Write(p.End); }
                }
                File.Move(tmp, path, overwrite: true);
                // Now and then, not at every write: listing the folder costs more than the entry.
                if (++written % 50 == 1) DropOldest();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only a memory of what can be measured again.
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    void DropOldest()
    {
        var entries = new DirectoryInfo(dir).GetFiles("*" + Ending);
        if (entries.Length <= max) return;
        foreach (var f in entries.OrderBy(f => f.LastWriteTimeUtc).Take(entries.Length - max))
            try { f.Delete(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Drops the entries whose recording is no longer in <paramref name="audioFolder"/> (deleted, edited, replaced, another folder),
    /// those that were measured another way, and what a crash left half written. A folder that is away or cannot be read says
    /// nothing about its recordings: then nothing is dropped. Returns how many entries went.
    /// </summary>
    public int Prune(string audioFolder)
    {
        try
        {
            lock (gate)
            {
                if (!Directory.Exists(dir)) return 0;
                // The entries first: a recording that arrives in between is then in the second list, not only in the first.
                var entries = new DirectoryInfo(dir).GetFiles("*" + Ending);
                var stamps = new DirectoryInfo(audioFolder).EnumerateFiles().Where(f => NoteFiles.IsAudio(f.Name)).Select(Stamp).ToHashSet(StringComparer.Ordinal);
                int dropped = 0;
                foreach (var f in entries)
                {
                    var name = f.Name[..^Ending.Length];
                    var dot = name.LastIndexOf('.');
                    if (dot > 0 && stamps.Contains(name[..dot]) && (othersGone || IsOurs(f.FullName))) continue;
                    try { f.Delete(); dropped++; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                othersGone = true;
                foreach (var f in new DirectoryInfo(dir).GetFiles("*" + Ending + ".tmp"))
                    try { f.Delete(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                DropOldest();
                return dropped;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    bool IsOurs(string path)
    {
        try
        {
            using var r = new BinaryReader(File.OpenRead(path));
            return r.ReadInt32() == Magic && r.ReadString() == maker;
        }
        catch (Exception ex) when (ex is EndOfStreamException or FormatException) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }   // in use: it is looked at when it is read
    }
}
