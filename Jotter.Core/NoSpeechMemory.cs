using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// Remembers which recordings that stay (named ones without a transcript, starred ones) turned out to contain no speech, so that
/// every following scan does not decode and transcribe them again. A recording that changes (size or time) is checked again.
/// With <paramref name="file"/> the memory outlasts the app: without it, each of them was transcribed again at every start.
/// The same class also holds the files that failed (never kept in a file: a new start is a new chance), so that Jotter's own
/// file changes do not start them over and over.
/// </summary>
public sealed class NoSpeechMemory(string? file = null)
{
    sealed record Saved(string Path, long Length, long Ticks);

    /// <summary>Where the app keeps the memory.</summary>
    public static string DefaultFile { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "no-speech.json");

    Dictionary<string, (long Length, DateTime Written)>? entries;

    Dictionary<string, (long Length, DateTime Written)> Known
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
                {
                    // Recordings that are gone are forgotten; a folder that is away (another drive) says nothing about its files.
                    if (File.Exists(s.Path) || !Directory.Exists(Path.GetDirectoryName(s.Path))) entries[s.Path] = (s.Length, new DateTime(s.Ticks, DateTimeKind.Utc));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
            {
                Log.Error("Reading the list of recordings without speech failed; they are checked again", ex);
            }
            return entries;
        }
    }

    void Save()
    {
        if (file == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.WriteAllText(file, JsonSerializer.Serialize(entries!.Select(e => new Saved(e.Key, e.Value.Length, e.Value.Written.Ticks))));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Saving the list of recordings without speech failed", ex); }
    }

    readonly object gate = new();

    static (long, DateTime) Stamp(string path) { var f = new FileInfo(path); return (f.Length, f.LastWriteTimeUtc); }

    public void Add(string path)
    {
        try { lock (gate) { Known[path] = Stamp(path); Save(); } } catch (IOException) { }
    }

    public bool Contains(string path)
    {
        lock (gate)
        {
            if (!Known.TryGetValue(path, out var s)) return false;
            try { if (Stamp(path) == s) return true; } catch (IOException) { }
            Known.Remove(path);
            Save();
            return false;
        }
    }
}
