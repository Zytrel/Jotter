namespace Jotter.Core;

public interface IAudioTools
{
    /// <summary>Decodes the file to 16 kHz mono WAV for Whisper.</summary>
    Stream DecodeTo16kWav(string path);
    /// <summary>Normalizes the loudness of the file in place (m4a stays m4a).</summary>
    void NormalizeInPlace(string path);
}

public record ProcessResult(string OriginalPath, string? NewPath, string Transcript, bool Deleted);

/// <summary>Fully automatic processing of new recordings: transcribe, delete if no speech, normalize, title, rename, write .txt.</summary>
public class NoteProcessor(IAudioTools audio, ITranscriber transcriber, ITitleGenerator titles, ITranscriptCorrector? corrector = null, Action<ProgressInfo>? report = null)
{
    public static readonly string[] Extensions = [".m4a", ".mp3", ".wav", ".aac", ".ogg", ".flac"];

    public static IEnumerable<string> FindNew(string folder) =>
        Directory.EnumerateFiles(folder)
            .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .Where(f => !NoteNaming.IsAlreadyNamed(Path.GetFileNameWithoutExtension(f)))
            .OrderBy(File.GetLastWriteTime);

    public async Task<ProcessResult> ProcessAsync(string path, CancellationToken ct = default)
    {
        Log.Info($"Processing {path}");
        string text;
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        await using (var wav = (Stream)audio.DecodeTo16kWav(path))
            text = await transcriber.TranscribeAsync(wav, ct);

        // No (meaningful) speech: delete the recording.
        if (text.Count(char.IsLetter) < 3) { Log.Info("No speech, deleting " + path); File.Delete(path); return new(path, null, text, true); }

        report?.Invoke(new ProgressInfo(ProgressKind.Normalizing));
        audio.NormalizeInPlace(path);
        if (corrector != null) report?.Invoke(new ProgressInfo(ProgressKind.Correcting));
        if (corrector != null) text = await corrector.CorrectAsync(text, ct);

        var folder = Path.GetDirectoryName(path)!;
        // Prefer the time in the file name ("Recording 2026-12-05 15-52"); copied files carry the copy time otherwise.
        var when = NoteNaming.TimeFromFileName(Path.GetFileNameWithoutExtension(path))
            ?? (File.GetCreationTime(path) < File.GetLastWriteTime(path) ? File.GetCreationTime(path) : File.GetLastWriteTime(path));
        var existing = Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).OfType<string>();
        report?.Invoke(new ProgressInfo(ProgressKind.Titling));
        var name = NoteNaming.Build(when, NoteNaming.NextCounter(when, existing), await TitleAsync(text, ct));

        var newPath = Path.Combine(folder, name + Path.GetExtension(path));
        File.Move(path, newPath);
        await File.WriteAllTextAsync(Path.Combine(folder, name + ".txt"), text, ct);
        Log.Info($"Renamed to {newPath}");
        return new(path, newPath, text, false);
    }

    /// <summary>
    /// Transcribes an already processed note again (audio is not changed) and overwrites its .txt. Never deletes or renames anything.
    /// Throws if no speech is found, so a good transcript is not replaced by an empty one.
    /// </summary>
    public async Task<string> RetranscribeAsync(string audioPath, CancellationToken ct = default)
    {
        Log.Info($"Re-transcribing {audioPath}");
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        string text;
        await using (var wav = (Stream)audio.DecodeTo16kWav(audioPath))
            text = await transcriber.TranscribeAsync(wav, ct);
        if (text.Count(char.IsLetter) < 3) throw new InvalidOperationException("No speech found; the existing transcript was kept.");
        if (corrector != null) { report?.Invoke(new ProgressInfo(ProgressKind.Correcting)); text = await corrector.CorrectAsync(text, ct); }
        await File.WriteAllTextAsync(Path.ChangeExtension(audioPath, ".txt"), text, ct);
        return text;
    }

    /// <summary>Gives a note a new title (date, time and counter stay). Returns the new audio path, or null if nothing changed.</summary>
    public async Task<string?> RetitleAsync(string audioPath, string transcript, CancellationToken ct = default)
    {
        report?.Invoke(new ProgressInfo(ProgressKind.Titling));
        var oldName = Path.GetFileNameWithoutExtension(audioPath);
        var newName = NoteNaming.ReplaceTitle(oldName, await TitleAsync(transcript, ct));
        if (newName == null || newName == oldName) return null;
        var folder = Path.GetDirectoryName(audioPath)!;
        var newAudio = Path.Combine(folder, newName + Path.GetExtension(audioPath));
        if (File.Exists(newAudio)) return null;
        File.Move(audioPath, newAudio);
        var oldTxt = Path.Combine(folder, oldName + ".txt");
        if (File.Exists(oldTxt)) File.Move(oldTxt, Path.Combine(folder, newName + ".txt"), true);
        Log.Info($"Renamed to {newAudio}");
        return newAudio;
    }

    /// <summary>The title is made from the text without the ("word"?) marks.</summary>
    async Task<string> TitleAsync(string text, CancellationToken ct)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(text, @"\s*\(""[^""]*""\?\)", "");
        return titles is IAsyncTitleGenerator a ? await a.GenerateAsync(clean, ct) : titles.Generate(clean);
    }
}
