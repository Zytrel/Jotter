using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// Transcripts that wait for their title: in a collected run (<see cref="NoteRunner"/>) the speech model first hears all recordings,
/// and nothing is written into the audio folder before a note is complete. Kept here, in a file of the app outside that folder
/// (so there is nothing for Drive to sync), a run that is stopped, a closed app or a crash in between does not cost the
/// transcription a second time: the next run takes the text from here and only makes the title.
/// A text counts for exactly the file it was heard from (path, length and time); one that waited too long is dropped.
/// </summary>
public sealed class HeardStore(string? file = null)
{
    sealed record Saved(string Path, long Length, long Ticks, string Text, string? Backup, string? Source, long HeardTicks, string? PreviousTranscript);

    /// <summary>Where the app keeps the waiting transcripts.</summary>
    public static string DefaultFile { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "heard.json");

    /// <summary>After this time a waiting transcript is not used any more (the settings it was made with may be long gone).</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(14);

    readonly object gate = new();
    Dictionary<string, Saved>? entries;

    Dictionary<string, Saved> Known
    {
        get
        {
            if (entries != null) return entries;
            entries = new(FileNames.Comparer);
            if (file == null) return entries;
            try
            {
                if (!File.Exists(file)) return entries;
                foreach (var s in JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(file)) ?? [])
                    if (s is { Path: not null, Text: not null }) entries[s.Path] = s;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                Log.Error("Reading the waiting transcripts failed; those recordings are transcribed again", ex);
            }
            return entries;
        }
    }

    void Save()
    {
        if (file == null) return;
        try
        {
            if (entries!.Count == 0) { if (File.Exists(file)) File.Delete(file); return; }   // no texts left lying around
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.WriteAllText(file, JsonSerializer.Serialize(entries.Values));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Saving the waiting transcripts failed", ex); }
    }

    /// <summary>Keeps the transcript of a recording until its note is written.</summary>
    public void Add(NoteProcessor.Heard heard)
    {
        if (heard.Done != null) return;
        lock (gate)
        {
            Known[heard.Path] = new(heard.Path, heard.Before.Item1, heard.Before.Item2.Ticks, heard.Text, heard.BackupPath, heard.Source, DateTime.UtcNow.Ticks, heard.PreviousTranscript);
            Save();
        }
    }

    /// <summary>The waiting transcript of this recording; null when there is none or the file is not the one it was heard from any more.</summary>
    public NoteProcessor.Heard? Find(string path)
    {
        lock (gate)
        {
            if (!Known.TryGetValue(path, out var s)) return null;
            var before = (s.Length, new DateTime(s.Ticks, DateTimeKind.Utc));
            try
            {
                var f = new FileInfo(path);
                if (f.Exists && (f.Length, f.LastWriteTimeUtc) == before && DateTime.UtcNow.Ticks - s.HeardTicks < KeepFor.Ticks
                    && NoteProcessor.TranscriptDigest(path) == s.PreviousTranscript)
                    return new(path, s.Text, before, s.Backup, null) { Source = s.Source, PreviousTranscript = s.PreviousTranscript };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }   // not readable now: asked again next time
            Known.Remove(path);
            Save();
            return null;
        }
    }

    public void Remove(string path)
    {
        lock (gate) { if (Known.Remove(path)) Save(); }
    }

    /// <summary>Forgets the transcripts whose recording is gone or changed (processed in another way, deleted, edited). A folder that is away says nothing about its files.</summary>
    public void Prune()
    {
        List<string> paths;
        lock (gate)
        {
            // Too old counts wherever the recording is, so nothing stays here for good.
            var old = Known.Values.Where(s => DateTime.UtcNow.Ticks - s.HeardTicks >= KeepFor.Ticks).Select(s => s.Path).ToList();
            foreach (var p in old) Known.Remove(p);
            if (old.Count > 0) Save();
            paths = Known.Keys.ToList();
        }
        foreach (var p in paths)
        {
            try { if (!Directory.Exists(Path.GetDirectoryName(p))) continue; } catch (Exception ex) when (ex is IOException or ArgumentException) { continue; }
            Find(p);
        }
    }
}
