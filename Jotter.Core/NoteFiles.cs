namespace Jotter.Core;

/// <summary>The notes of an audio folder: a note is a recording and/or a transcript with the same name.</summary>
public static class NoteFiles
{
    public static bool IsAudio(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return NoteProcessor.Extensions.Contains(ext) && !IsNormalizeTemp(path, ext);
    }

    /// <summary>
    /// The temporary file of loudness normalization ("Note.m4a.tmp.m4a"). It normally lives for seconds, but one left behind by a
    /// crash or power loss must not show up as a note of its own or be processed as a new recording.
    /// </summary>
    static bool IsNormalizeTemp(string path, string ext) => Path.GetFileNameWithoutExtension(path).EndsWith(ext + ".tmp", StringComparison.OrdinalIgnoreCase);

    public static int CountRecordings(string folder) => Directory.EnumerateFiles(folder).Count(IsAudio);

    /// <summary>Names of all notes (recordings and transcript-only ones), newest name first.</summary>
    public static List<string> Names(string folder) => Names(NoteProcessor.ListFiles(folder));

    /// <summary>The same from a listing that was already made (see <see cref="NoteProcessor.ListFiles"/>).</summary>
    public static List<string> Names(IReadOnlyCollection<string> files) =>
        files
            .Where(IsAudio)
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Concat(NoteProcessor.FindOrphanTranscripts(files))
            .OrderByDescending(n => n)
            .ToList();

    /// <summary>The recording of the note, or null for a transcript-only note.</summary>
    /// <remarks>
    /// The pattern "name.*" also matches longer names that only start with this one ("Title.m4a" for "Title.v2.m4a", or the
    /// normalization temp file), so the name is compared exactly; otherwise Delete could remove another note's recording.
    /// </remarks>
    public static string? FindAudio(string folder, string name) =>
        !Directory.Exists(folder) ? null :   // a folder that is gone (or a Drive working copy not created yet) has no recordings
        Directory.EnumerateFiles(folder, name + ".*").FirstOrDefault(f => IsAudio(f) && FileNames.Same(Path.GetFileNameWithoutExtension(f), name));

    public static string TranscriptPath(string folder, string name) => Path.Combine(folder, name + ".txt");

    /// <summary>
    /// The name a note gets when the user enters <paramref name="input"/>. Named notes: only the title changes. Date, time and
    /// counter stay, so the note never looks new to the next scan.
    /// </summary>
    public static string RenameTarget(string folder, string oldName, string input)
    {
        if (!NoteNaming.IsAlreadyNamed(oldName)) return NoteNaming.SanitizeTitle(input);
        var file = FindAudio(folder, oldName) ?? TranscriptPath(folder, oldName);
        var others = Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(n => !FileNames.Same(n, oldName));
        return NoteNaming.RenamedFor(oldName, input, others, File.GetCreationTime(file), File.GetLastWriteTime(file));
    }

    /// <summary>Renames the recording and its transcript. Returns false, and changes nothing, when the new name is taken.</summary>
    public static bool Rename(string folder, string oldName, string newName)
    {
        var audio = FindAudio(folder, oldName);
        var txt = TranscriptPath(folder, oldName);
        var txtTarget = TranscriptPath(folder, newName);
        // Only the case changes: where case is ignored the target is reported as existing, but it is the same file.
        var sameFile = FileNames.Same(oldName, newName);
        // Every audio format shares the same transcript name, even if neither recording has a transcript yet.
        if (!sameFile && (File.Exists(txtTarget) || FindAudio(folder, newName) != null)) return false;
        if (audio == null)
        {
            File.Move(txt, txtTarget);
            return true;
        }
        var target = Path.Combine(folder, newName + Path.GetExtension(audio));
        var paired = File.Exists(txt);
        File.Move(audio, target);
        try { if (paired) File.Move(txt, txtTarget); }
        catch
        {
            try { File.Move(target, audio); }
            catch (Exception undo) { Log.Error("Could not restore the original name " + audio, undo); }
            throw;
        }
        return true;
    }

    /// <summary>Moves the recording and the transcript to the trash.</summary>
    public static void Delete(string folder, string name, Stars? stars = null)
    {
        if (stars?.IsStarred(name) == true) throw new InvalidOperationException("Starred notes cannot be deleted.");
        if (FindAudio(folder, name) is { } audio) Trash.Remove(audio);
        var txt = TranscriptPath(folder, name);
        if (File.Exists(txt)) Trash.Remove(txt);
    }
}
