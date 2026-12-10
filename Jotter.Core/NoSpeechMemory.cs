namespace Jotter.Core;

/// <summary>
/// Remembers (until the app closes) which named recordings without a transcript turned out to contain no speech, so that every
/// following scan does not decode and transcribe them again. A recording that changes (size or time) is checked again.
/// The same memory also holds the files that failed, so that Jotter's own file changes do not start them over and over.
/// </summary>
public sealed class NoSpeechMemory
{
    readonly Dictionary<string, (long Length, DateTime Written)> known = new(StringComparer.OrdinalIgnoreCase);

    static (long, DateTime) Stamp(string path) { var f = new FileInfo(path); return (f.Length, f.LastWriteTimeUtc); }

    public void Add(string path)
    {
        try { lock (known) known[path] = Stamp(path); } catch (IOException) { }
    }

    public bool Contains(string path)
    {
        lock (known)
        {
            if (!known.TryGetValue(path, out var s)) return false;
            try { if (Stamp(path) == s) return true; } catch (IOException) { }
            known.Remove(path);
            return false;
        }
    }
}
