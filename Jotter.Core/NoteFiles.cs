namespace Jotter.Core;

/// <summary>The notes of an audio folder: a note is a recording and/or a transcript with the same name.</summary>
public static class NoteFiles
{
    public static bool IsAudio(string path) => NoteProcessor.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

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
    public static string? FindAudio(string folder, string name) => Directory.EnumerateFiles(folder, name + ".*").FirstOrDefault(IsAudio);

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
        if (audio == null)
        {
            if (File.Exists(txtTarget) && !sameFile) return false;
            File.Move(txt, txtTarget);
            return true;
        }
        var target = Path.Combine(folder, newName + Path.GetExtension(audio));
        // Checked before anything moves, so a taken transcript name cannot leave the note half renamed.
        if (!sameFile && (File.Exists(target) || (File.Exists(txt) && File.Exists(txtTarget)))) return false;
        File.Move(audio, target);
        if (File.Exists(txt)) File.Move(txt, txtTarget);
        return true;
    }

    /// <summary>Moves the recording and the transcript to the trash.</summary>
    public static void Delete(string folder, string name)
    {
        if (FindAudio(folder, name) is { } audio) Trash.Remove(audio);
        var txt = TranscriptPath(folder, name);
        if (File.Exists(txt)) Trash.Remove(txt);
    }
}
