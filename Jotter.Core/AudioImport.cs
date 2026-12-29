namespace Jotter.Core;

/// <summary>
/// Brings an audio file from elsewhere into the audio folder as a note. The file itself stays where it is. The note is called like the
/// file, so it counts as named: it is transcribed, but never renamed, edited or deleted by itself. The Android app does the same.
/// </summary>
public static class AudioImport
{
    /// <summary>
    /// Copies the file into the folder and returns the name of its note; that of the note that holds exactly this audio already when
    /// there is one. Throws when it cannot be copied or is no audio file. Blocks: call off the UI thread.
    /// </summary>
    public static string Add(string folder, string path)
    {
        if (!NoteFiles.IsAudio(path)) throw new NotSupportedException("Not an audio file: " + path);
        var file = new FileInfo(path);
        if (file.Length == 0) throw new InvalidDataException("Empty file: " + path);
        if (Holding(folder, file) is { } there) return there;
        var stem = Path.GetFileNameWithoutExtension(path);
        // A file that once came from Jotter keeps its time and title.
        var own = NoteNaming.IsAlreadyNamed(stem);
        var time = (own ? NoteNaming.RecordedAt(stem) : null) ?? file.LastWriteTime;
        var title = own ? NoteNaming.TitleOf(stem) : string.IsNullOrWhiteSpace(stem) ? "Audio" : stem;
        var arriving = Path.Combine(folder, Guid.NewGuid().ToString("N") + RecordingStore.Arriving);
        try
        {
            File.Copy(path, arriving);
            File.SetAttributes(arriving, FileAttributes.Normal);   // from a CD or a locked folder it comes read-only
            var name = RecordingStore.MoveIn(arriving, folder, time, file.Extension.ToLowerInvariant(), title);
            Log.Info("Audio file added: " + name);
            return name;
        }
        finally { try { File.Delete(arriving); } catch (Exception ex) { Log.Error("Deleting a temporary file failed: " + arriving, ex); } }
    }

    /// <summary>The note with exactly this audio: the file itself when it lies in the folder, else one of the same kind, length and content.</summary>
    static string? Holding(string folder, FileInfo file)
    {
        var same = new DirectoryInfo(folder).EnumerateFiles().Where(f => NoteFiles.IsAudio(f.Name)).ToList();
        if (same.FirstOrDefault(f => FileNames.Same(f.FullName, file.FullName)) is { } itself) return Path.GetFileNameWithoutExtension(itself.Name);
        return same.Where(f => f.Length == file.Length && string.Equals(f.Extension, file.Extension, StringComparison.OrdinalIgnoreCase) && SameContent(f.FullName, file.FullName))
            .Select(f => Path.GetFileNameWithoutExtension(f.Name)).FirstOrDefault();
    }

    static bool SameContent(string a, string b)
    {
        try
        {
            using var x = Open(a); using var y = Open(b);
            byte[] p = new byte[1 << 16], q = new byte[1 << 16];
            while (true)
            {
                int n = x.ReadAtLeast(p, p.Length, false), m = y.ReadAtLeast(q, q.Length, false);
                if (n != m || !p.AsSpan(0, n).SequenceEqual(q.AsSpan(0, m))) return false;
                if (n < p.Length) return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }   // a note that cannot be read right now is not compared
        static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }
}
