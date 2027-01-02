namespace Jotter.Core;

public interface IAudioTools
{
    /// <summary>Decodes the file to 16 kHz mono WAV for Whisper.</summary>
    Stream DecodeTo16kWav(string path);
    /// <summary>Normalizes the loudness of the file in place, keeping its format. On failure the original must stay untouched.</summary>
    void NormalizeInPlace(string path);
    /// <summary>
    /// Normalizes and/or cuts silence at the start and end in one pass, keeping the format. Platforms that cannot trim only normalize.
    /// On failure the original must stay untouched.
    /// </summary>
    void EditInPlace(string path, bool normalize, bool trim, string? backupPath = null) { if (normalize) NormalizeInPlace(path); }
    /// <summary>
    /// For a note that is transcribed again: adds the edits that are switched on but missing, by the receipt of the recording.
    /// Leaves a recording alone that the user restored, and one that could not be brought back afterwards (<paramref name="backup"/>
    /// copies it and returns null without a backup folder). Returns whether the audio was changed.
    /// </summary>
    bool AddMissingEdits(string path, bool normalize, bool trim, Func<string?> backup) => false;
    /// <summary>Whether <see cref="EditInPlace"/> also turns down thumps (setting "Filter clicks"); then it has work to do with both edits off.</summary>
    bool Declick => false;
    /// <summary>Whether <see cref="EditInPlace"/> also turns down steady background noise (setting "Remove noise").</summary>
    bool Denoise => false;
}

public record ProcessResult(string? NewPath, bool Deleted);

public sealed class NoSpeechException(string message) : InvalidOperationException(message);

/// <summary>The caller did not want the new transcript; the note keeps the one it has.</summary>
public sealed class TranscriptRefusedException() : InvalidOperationException("The new transcript is not better than the one there is.");

/// <summary>The caller did not allow the note to be replaced now; nothing was changed.</summary>
public sealed class NoteInUseException() : InvalidOperationException("The note is in use.");

/// <summary>Fully automatic processing of new recordings: transcribe, delete if no speech, normalize, title, rename, write .txt.</summary>
public class NoteProcessor(IAudioTools audio, ITranscriber transcriber, ITitleGenerator titles, ITranscriptCorrector? corrector = null, Action<ProgressInfo>? report = null, OriginalBackup? backup = null)
{
    /// <summary>Bring new recordings to an even volume (setting "Normalize volume").</summary>
    public bool Normalize { get; init; } = true;
    /// <summary>Cut silence at the start and end of new recordings (setting "Trim silence").</summary>
    public bool Trim { get; init; }
    /// <summary>Starred recordings are never deleted, and a star goes along when a note is renamed.</summary>
    public Stars? Stars { get; init; }
    /// <summary>Called with the path of every transcript written from a recording, and whether the note got its title from it (false: the name was kept).</summary>
    public Action<string, bool>? TranscriptWritten { get; init; }
    /// <summary>Called with the name of every note that has just got the title made for it (without folder and extension).</summary>
    public Action<string>? TitleWritten { get; init; }
    /// <summary>
    /// What made the transcript that was heard a moment ago, as a note the app can read again (nothing this class looks into). It
    /// stays with the transcript (<see cref="Heard.Source"/>) and comes back through <see cref="FinishingWith"/> right before the
    /// note is written: a transcript that waited for its title is then noted with its own source, not with that of the recording heard last.
    /// </summary>
    public Func<string?>? HeardWith { get; init; }
    /// <summary>See <see cref="HeardWith"/>.</summary>
    public Action<string?>? FinishingWith { get; init; }

    /// <summary>The words of the transcript that was heard a moment ago with their times; empty when there are none (an online service).</summary>
    public Func<IReadOnlyList<TimedWord>>? WordsHeard { get; init; }
    /// <summary>Keeps those times for reading along.</summary>
    public WordTimes? WordTimes { get; init; }

    public static readonly string[] Extensions = [".m4a", ".mp3", ".wav", ".aac", ".ogg", ".flac"];

    /// <summary>
    /// One listing of the folder (full paths). The Find* helpers take it, so a scan reads the directory once instead of once per
    /// helper and per file (which matters for big, synced folders).
    /// </summary>
    public static string[] ListFiles(string folder) => Directory.GetFiles(folder);

    static bool IsAudio(string path) => NoteFiles.IsAudio(path);

    public static IEnumerable<string> FindNew(string folder) => FindNew(ListFiles(folder));

    public static IEnumerable<string> FindNew(IReadOnlyCollection<string> files) =>
        files
            .Where(IsAudio)
            .Where(f => !NoteNaming.IsAlreadyNamed(Path.GetFileNameWithoutExtension(f)))
            .OrderBy(File.GetLastWriteTime);

    /// <summary>
    /// Recordings that already have a final-looking name (made by hand, by an older version or by the recorder app) but no transcript.
    /// They are transcribed without being renamed or deleted.
    /// </summary>
    public static IEnumerable<string> FindUntranscribed(string folder) => FindUntranscribed(ListFiles(folder));

    public static IEnumerable<string> FindUntranscribed(IReadOnlyCollection<string> files)
    {
        var all = files.ToHashSet(FileNames.Comparer);
        return files
            .Where(IsAudio)
            .Where(f => NoteNaming.IsAlreadyNamed(Path.GetFileNameWithoutExtension(f)))
            .Where(f => !all.Contains(Path.ChangeExtension(f, ".txt")))
            .OrderBy(File.GetLastWriteTime);
    }

    /// <summary>
    /// True when a scan would have something to do: a recording or transcript-only note that is neither known to be silent nor
    /// known to have failed (and unchanged since). Used to pick up files that arrive while Jotter is running.
    /// </summary>
    public static bool HasPending(string folder, NoSpeechMemory noSpeech, NoSpeechMemory failed, NoSpeechMemory? cancelled = null)
    {
        var files = ListFiles(folder);
        return FindNew(files)
            .Concat(FindUntranscribed(files)).Concat(FindUnnamedOrphanTranscripts(files))
            .Where(f => !noSpeech.Contains(f))   // new recordings are only in there when they are starred: silent, but kept
            .Any(f => !failed.Contains(f) && cancelled?.Contains(f) != true);
    }

    /// <summary>
    /// Transcripts (.txt) whose recording is gone (renamed by an older version, deleted by hand, moved away). They are listed read-only
    /// so the text is not lost from sight. Returns the names without extension.
    /// </summary>
    public static IEnumerable<string> FindOrphanTranscripts(string folder) => FindOrphanTranscripts(ListFiles(folder));

    public static IEnumerable<string> FindOrphanTranscripts(IReadOnlyCollection<string> files)
    {
        var audioNames = files.Where(IsAudio).Select(f => Path.GetFileNameWithoutExtension(f)).ToHashSet(FileNames.Comparer);
        return files
            .Where(f => Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(n => !audioNames.Contains(n));
    }

    /// <summary>Transcript-only notes whose name is not in the note format yet ("Recording 2026-12-06 06-21.txt"): they get a title and a date.</summary>
    public static IEnumerable<string> FindUnnamedOrphanTranscripts(string folder) => FindUnnamedOrphanTranscripts(ListFiles(folder));

    public static IEnumerable<string> FindUnnamedOrphanTranscripts(IReadOnlyCollection<string> files)
    {
        var orphans = FindOrphanTranscripts(files).Where(n => !NoteNaming.IsAlreadyNamed(n)).ToHashSet(FileNames.Comparer);
        return files.Where(f => Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase) && orphans.Contains(Path.GetFileNameWithoutExtension(f)));
    }

    /// <summary>
    /// Makes a title from the text of a transcript-only note and renames the .txt to "yyyy-MM-dd HHmm (n) - Title.txt" (date and time
    /// from the name, e.g. "Recording 2026-12-06 06-21", otherwise from the file times). Never overwrites: a taken name gets the next counter.
    /// Returns the new path. Throws <see cref="NoSpeechException"/> when the text is empty.
    /// </summary>
    public async Task<string> RetitleTranscriptAsync(string txtPath, CancellationToken ct = default)
    {
        Log.Info($"Titling transcript-only note {txtPath}");
        var text = File.ReadAllText(txtPath);
        if (text.Count(char.IsLetter) < 3) throw new NoSpeechException("The transcript has no text to make a title from.");
        report?.Invoke(new ProgressInfo(ProgressKind.Titling));
        var title = await TitleAsync(text, ct);
        ct.ThrowIfCancellationRequested();
        var folder = Path.GetDirectoryName(txtPath)!;
        var oldName = Path.GetFileNameWithoutExtension(txtPath);
        // A sync may have supplied the recording, or edited the text while the model was working.
        if (NoteFiles.FindAudio(folder, oldName) != null || File.ReadAllText(txtPath) != text) throw new NoteInUseException();
        var others = Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(n => !FileNames.Same(n, oldName));
        var name = NoteNaming.RenamedFor(oldName, title, others, File.GetCreationTime(txtPath), File.GetLastWriteTime(txtPath));
        var newPath = Path.Combine(folder, name + ".txt");
        if (name == oldName || File.Exists(newPath)) return txtPath;   // never overwrite another note
        File.Move(txtPath, newPath);
        Stars?.Move(oldName, name);
        TitleWritten?.Invoke(name);
        Log.Info($"Renamed to {newPath}");
        return newPath;
    }

    /// <summary>
    /// Everything that can take long (transcribe, correct, title) is cancellable and changes nothing on disk. Only when the
    /// result is complete, the short "commit" part runs (normalize, rename, write .txt) and is no longer cancelled, so a
    /// cancelled run never leaves a half-finished file, a half-renamed recording or a changed original behind.
    /// </summary>
    public async Task<ProcessResult> ProcessAsync(string path, CancellationToken ct = default, bool onlyIfMissing = false)
    {
        var heard = await HearAsync(path, ct, onlyIfMissing);
        return heard.Done ?? await FinishAsync(heard, ct);
    }

    /// <summary>
    /// A recording after <see cref="HearAsync"/>: its transcript, held in memory until <see cref="FinishAsync"/> writes it.
    /// <see cref="Done"/> is set when there is nothing left to do (no speech: the recording is gone).
    /// </summary>
    public sealed record Heard(string Path, string Text, (long, DateTime) Before, string? BackupPath, ProcessResult? Done)
    {
        /// <summary>What made the transcript (see <see cref="HeardWith"/>).</summary>
        public string? Source { get; init; }
        public string? PreviousTranscript { get; init; }
    }

    /// <summary>
    /// The first half of <see cref="ProcessAsync"/>, all the speech model has to do: the audio edits and the transcript.
    /// Apart from the audio edits nothing changes on disk, so a run that ends before <see cref="FinishAsync"/> leaves a
    /// recording that the next scan takes up again.
    /// </summary>
    public async Task<Heard> HearAsync(string path, CancellationToken ct = default, bool onlyIfMissing = false)
    {
        static string Switch(bool on) => on ? "on" : "off";
        var previous = TranscriptDigest(path);
        if (onlyIfMissing && previous != null) throw new NoteInUseException();
        Log.Info($"Processing {path} (de-click {Switch(audio.Declick)}, remove noise {Switch(audio.Denoise)}, normalize {Switch(Normalize)}, trim {Switch(Trim)})");
        // The audio edits (de-click, noise, normalize, trim) come first, so the transcript is made from the final audio. The edit
        // keeps a receipt of what was done, so a run that is stopped later does not edit the same recording twice.
        string? backupPath = null;
        if (Normalize || Trim || audio.Declick || audio.Denoise)
        {
            await EnsureStableAsync(path, ct);   // never replace a recording that is still being written or synced
            ct.ThrowIfCancellationRequested();
            backupPath = backup?.Backup(path);   // if the copy fails, the error leaves the recording untouched and queued for Retry
            report?.Invoke(new ProgressInfo(ProgressKind.Normalizing));
            // Loudness is a nicety: if it fails (unusual sample rate, codec problem), the recording keeps its original audio and is
            // still transcribed and renamed, instead of failing again on every scan.
            try { audio.EditInPlace(path, Normalize, Trim, backupPath); }
            catch (Exception ex) { Log.Error("Normalizing/trimming failed, keeping the original audio of " + path, ex); }
        }
        var before = Stamp(path);
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        var text = await ListenAsync(path, ct);

        // No (meaningful) speech: delete the recording.
        ct.ThrowIfCancellationRequested();
        if (IsNoSpeech(path, text))
        {
            EnsureUnchanged(path, before);   // a file that is still being written may only look silent so far
            CheckTranscript(path, previous);
            if (Stars?.IsStarred(Path.GetFileNameWithoutExtension(path)) == true) throw new NoSpeechException("No speech found; the recording is starred and was kept.");
            if (backupPath == null) backup?.Backup(path);
            Log.Info("No speech, moving to the recycle bin: " + path);
            Trash.Remove(path);
            var silentTxt = Path.ChangeExtension(path, ".txt");   // unless another recording of the same name still uses it
            if (File.Exists(silentTxt) && !Extensions.Any(x => File.Exists(Path.ChangeExtension(path, x)))) Trash.Remove(silentTxt);
            return new(path, text, before, backupPath, new(null, true));
        }
        return new(path, text, before, backupPath, null) { Source = HeardWith?.Invoke(), PreviousTranscript = previous };
    }

    /// <summary>The second half of <see cref="ProcessAsync"/>, all the text model has to do, and the commit: correction, title, new name, transcript.</summary>
    public async Task<ProcessResult> FinishAsync(Heard heard, CancellationToken ct = default)
    {
        var (path, text, before, backupPath, _) = heard;
        FinishingWith?.Invoke(heard.Source);
        if (corrector != null) report?.Invoke(new ProgressInfo(ProgressKind.Correcting));
        if (corrector != null) text = await CorrectAsync(corrector, text, ct);

        var folder = Path.GetDirectoryName(path)!;
        report?.Invoke(new ProgressInfo(ProgressKind.Titling));
        var title = await TitleAsync(text, ct);

        // Point of no return: from here on nothing is cancelled any more.
        ct.ThrowIfCancellationRequested();
        EnsureUnchanged(path, before);   // the transcript would only cover part of a recording that grew meanwhile
        backupPath ??= backup?.Backup(path);   // if the copy fails, the error leaves the recording untouched and queued for Retry
        // The time in the file name wins ("Recording 2026-12-05 15-52", or "2026-12-11 1930 (2)" from the phone or the watch, whose
        // counter stays too); copied or synced files carry the copy time otherwise. Same rule as the Android app.
        var oldName = Path.GetFileNameWithoutExtension(path);
        var existing = Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(n => !FileNames.Same(n, oldName));
        var name = NoteNaming.RenamedFor(oldName, title, existing, File.GetCreationTime(path), File.GetLastWriteTime(path));

        var newPath = Path.Combine(folder, name + Path.GetExtension(path));
        CheckTranscript(path, heard.PreviousTranscript);
        File.Move(path, newPath);
        try { AtomicFile.WriteAllText(Path.Combine(folder, name + ".txt"), text); }
        catch (Exception ex)
        {
            // A renamed recording counts as done and is never processed again, so without its transcript it would stay
            // without one: give it back its old name, then it is picked up again by the next scan (Retry).
            Log.Error("Writing the transcript failed, restoring the original name of " + path, ex);
            try { File.Move(newPath, path); } catch (Exception undo) { Log.Error("Could not restore the original name " + path, undo); }
            throw;
        }
        // An earlier version may have written a transcript under the old name (e.g. "Recording 2026-12-06 06-21.txt"); the new one replaces it,
        // otherwise it would stay behind without a recording.
        var staleTxt = Path.ChangeExtension(path, ".txt");
        if (!FileNames.Same(staleTxt, Path.Combine(folder, name + ".txt")) && File.Exists(staleTxt))
        {
            try { File.Delete(staleTxt); Log.Info("Removed the superseded transcript " + staleTxt); }
            catch (Exception ex) { Log.Error("Could not delete the old transcript " + staleTxt, ex); }
        }
        Log.Info($"Renamed to {newPath}");
        Stars?.Move(oldName, name);
        TranscriptWritten?.Invoke(Path.Combine(folder, name + ".txt"), true);
        TitleWritten?.Invoke(name);
        return new(newPath, false);
    }

    /// <summary>The transcript of a recording as the model heard it, with a new paragraph where the speaker paused after a sentence.</summary>
    async Task<string> ListenAsync(string path, CancellationToken ct)
    {
        await using var wav = audio.DecodeTo16kWav(path);
        var text = Annotations.Strip(await transcriber.TranscribeAsync(wav, ct));
        if (WordsHeard?.Invoke() is not { Count: > 0 } words || !wav.CanSeek) return text;
        wav.Position = 0;
        var levels = PhantomText.WindowsOf(wav);
        text = Pauses.Paragraphs(text, words, Pauses.Find(levels));   // after the clean-up, which makes one line of everything
        WordTimes?.Write(text, words, levels.Count * Pauses.WindowMs);
        return text;
    }

    async Task<string> CorrectAsync(ITranscriptCorrector by, string text, CancellationToken ct)
    {
        var corrected = await by.CorrectAsync(text, ct);
        if (corrected != text) WordTimes?.Move(text, corrected);
        return corrected;
    }

    /// <summary>
    /// No words in the transcript, or only a stock phrase that the speech model invented for noise (<see cref="PhantomText"/>).
    /// The audio is only looked at for a stock phrase; if it cannot be read, the text counts as speech.
    /// </summary>
    bool IsNoSpeech(string audioPath, string text)
    {
        if (text.Count(char.IsLetter) < 3) return true;
        if (!PhantomText.IsStockPhrase(text)) return false;
        try
        {
            using var wav = audio.DecodeTo16kWav(audioPath);
            if (PhantomText.HasSound(PhantomText.WindowsOf(wav))) return false;
        }
        catch (Exception ex) { Log.Error("Could not check the audio for speech: " + audioPath, ex); return false; }
        Log.Info("Only background noise; the transcript is a stock phrase of the speech model: " + audioPath);
        return true;
    }

    /// <summary>Throws when the file changes within a moment: it is still being written or synced and must not be edited yet.</summary>
    static async Task EnsureStableAsync(string path, CancellationToken ct)
    {
        var before = Stamp(path);
        await Task.Delay(StableCheck, ct);
        EnsureUnchanged(path, before);
    }

    /// <summary>How long a recording must stay unchanged before its audio is edited (tests shorten it).</summary>
    public static TimeSpan StableCheck { get; set; } = TimeSpan.FromMilliseconds(500);

    static (long Length, DateTime Written) Stamp(string path) { var f = new FileInfo(path); return (f.Length, f.LastWriteTimeUtc); }

    // Audio timestamps cannot tell us whether a transcript was edited, added or removed during transcription.
    internal static string? TranscriptDigest(string audioPath)
    {
        var path = Path.ChangeExtension(audioPath, ".txt");
        if (!File.Exists(path)) return null;
        using var input = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input));
    }

    static void CheckTranscript(string audioPath, string? previous)
    {
        if (TranscriptDigest(audioPath) != previous) throw new NoteInUseException();
    }

    /// <summary>
    /// Recordings are often still being written or synced when they show up. If the file changed while it was transcribed,
    /// nothing is deleted or renamed; the error leaves it queued, so the next scan (or Retry) processes the complete file.
    /// </summary>
    static void EnsureUnchanged(string path, (long Length, DateTime Written) before)
    {
        if (Stamp(path) == before) return;
        Log.Info($"{path} changed while it was processed (still being written or synced?); left untouched for the next scan");
        throw new IOException($"{Path.GetFileName(path)} changed while it was processed (probably still being copied). It was left untouched; please try again.");
    }

    /// <summary>
    /// Transcribes an already processed note again (audio is not changed) and overwrites its .txt. Never deletes or renames anything.
    /// Throws if no speech is found, so a good transcript is not replaced by an empty one.
    /// </summary>
    /// <param name="mayReplace">Asked right before anything is written; false leaves the note as it is (<see cref="NoteInUseException"/>).</param>
    /// <param name="accept">Asked with the new transcript as the model heard it; false leaves the note as it is (<see cref="TranscriptRefusedException"/>).</param>
    /// <param name="onlyIfMissing">An automatic scan only fills a gap. A transcript may have arrived while another note was processed.</param>
    public async Task<string> RetranscribeAsync(string audioPath, CancellationToken ct = default, Func<bool>? mayReplace = null, Func<string, bool>? accept = null, bool onlyIfMissing = false)
    {
        var previous = TranscriptDigest(audioPath);
        if (onlyIfMissing && previous != null) throw new NoteInUseException();
        Log.Info($"Re-transcribing {audioPath}");
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        var before = Stamp(audioPath);
        var text = await ListenAsync(audioPath, ct);
        // A recording that is still being written or synced can look silent so far: that must not count as "no speech" (the scan
        // would then remember it as silent and never try again), it is an error that leaves the file queued for the next scan.
        if (IsNoSpeech(audioPath, text)) { EnsureUnchanged(audioPath, before); throw new NoSpeechException("No speech found; the existing transcript was kept."); }
        if (accept?.Invoke(text) == false) throw new TranscriptRefusedException();
        if (corrector != null) { report?.Invoke(new ProgressInfo(ProgressKind.Correcting)); text = await CorrectAsync(corrector, text, ct); }
        ct.ThrowIfCancellationRequested();   // the old transcript stays untouched when cancelled
        EnsureUnchanged(audioPath, before);   // never keep a transcript of a recording that is still being synced
        if (mayReplace?.Invoke() == false) throw new NoteInUseException();
        CheckTranscript(audioPath, previous);
        AtomicFile.WriteAllText(Path.ChangeExtension(audioPath, ".txt"), text);
        TranscriptWritten?.Invoke(Path.ChangeExtension(audioPath, ".txt"), false);
        return text;
    }

    /// <summary>The result of <see cref="RetranscribeAndRenameAsync"/>: the new transcript and the (possibly new) audio path.</summary>
    public sealed record RetranscribeResult(string Text, string AudioPath);

    /// <summary>
    /// Like <see cref="RetranscribeAsync"/>, and also makes a new title and renames the recording and its transcript to
    /// "yyyy-MM-dd HHmm (n) - Title". The time (and counter, if the name already has one in this format) is kept; names in
    /// older formats ("2026-12-06 11-35 - Recording") get the current format. Name and transcript stay when cancelled or on failure.
    /// </summary>
    /// <param name="addMissingEdits">Also do what the switches ask for and the recording has not had yet, before it is transcribed (<see cref="IAudioTools.AddMissingEdits"/>).</param>
    /// <param name="mayReplace">As for <see cref="RetranscribeAsync"/>.</param>
    public async Task<RetranscribeResult> RetranscribeAndRenameAsync(string audioPath, CancellationToken ct = default, Func<bool>? mayReplace = null, bool addMissingEdits = false)
    {
        Log.Info($"Re-transcribing and renaming {audioPath}");
        var previous = TranscriptDigest(audioPath);
        if (addMissingEdits && (Normalize || Trim || audio.Declick || audio.Denoise))
        {
            await EnsureStableAsync(audioPath, ct);   // never replace a recording that is still being synced
            ct.ThrowIfCancellationRequested();
            report?.Invoke(new ProgressInfo(ProgressKind.Normalizing));
            // As for a new recording: without the edits there is still a transcript to make.
            try { audio.AddMissingEdits(audioPath, Normalize, Trim, () => backup?.Backup(audioPath)); }
            catch (Exception ex) { Log.Error("Adding the missing audio edits failed, keeping the audio of " + audioPath, ex); }
        }
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        var before = Stamp(audioPath);
        var text = await ListenAsync(audioPath, ct);
        if (IsNoSpeech(audioPath, text)) throw new NoSpeechException("No speech found; the existing transcript was kept.");
        if (corrector != null) { report?.Invoke(new ProgressInfo(ProgressKind.Correcting)); text = await CorrectAsync(corrector, text, ct); }
        report?.Invoke(new ProgressInfo(ProgressKind.Titling));
        var title = await TitleAsync(text, ct);
        ct.ThrowIfCancellationRequested();   // nothing has changed on disk yet
        EnsureUnchanged(audioPath, before);   // a recording that grew meanwhile would get a transcript of only its first part
        if (mayReplace?.Invoke() == false) throw new NoteInUseException();

        var folder = Path.GetDirectoryName(audioPath)!;
        var oldName = Path.GetFileNameWithoutExtension(audioPath);
        var others = Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(n => !FileNames.Same(n, oldName));
        var name = NoteNaming.RenamedFor(oldName, title, others, File.GetCreationTime(audioPath), File.GetLastWriteTime(audioPath));
        var oldTxt = Path.ChangeExtension(audioPath, ".txt");
        CheckTranscript(audioPath, previous);
        if (name == oldName) { AtomicFile.WriteAllText(oldTxt, text); TranscriptWritten?.Invoke(oldTxt, true); TitleWritten?.Invoke(name); Log.Info("Transcript replaced, the name stays " + oldName); return new(text, audioPath); }

        var newPath = Path.Combine(folder, name + Path.GetExtension(audioPath));
        var newTxt = Path.Combine(folder, name + ".txt");
        if (File.Exists(newPath) || File.Exists(newTxt)) { AtomicFile.WriteAllText(oldTxt, text); TranscriptWritten?.Invoke(oldTxt, true); return new(text, audioPath); }   // never overwrite another note
        File.Move(audioPath, newPath);
        try { AtomicFile.WriteAllText(newTxt, text); }
        catch
        {
            try { File.Move(newPath, audioPath); } catch (Exception undo) { Log.Error("Could not restore the original name " + audioPath, undo); }
            throw;
        }
        try { if (File.Exists(oldTxt)) File.Delete(oldTxt); } catch (Exception ex) { Log.Error("Could not delete the old transcript " + oldTxt, ex); }
        Log.Info($"Renamed to {newPath}");
        Stars?.Move(oldName, name);
        TranscriptWritten?.Invoke(newTxt, true);
        TitleWritten?.Invoke(name);
        return new(text, newPath);
    }

    /// <summary>
    /// The audio edits of a new recording, for a note that only got its transcript so far (<see cref="LaterWork"/>). The transcript
    /// is not touched. If they fail, the recording keeps its original audio.
    /// </summary>
    /// <param name="mayReplace">As for <see cref="RetranscribeAsync"/>.</param>
    public async Task EditLaterAsync(string audioPath, CancellationToken ct = default, Func<bool>? mayReplace = null)
    {
        if (!(Normalize || Trim || audio.Declick || audio.Denoise)) return;
        Log.Info("Audio edits that were left for later: " + audioPath);
        await EnsureStableAsync(audioPath, ct);
        ct.ThrowIfCancellationRequested();
        if (mayReplace?.Invoke() == false) throw new NoteInUseException();
        report?.Invoke(new ProgressInfo(ProgressKind.Normalizing));
        var copy = backup?.Backup(audioPath);   // if the copy fails, the error leaves the recording untouched
        try { audio.EditInPlace(audioPath, Normalize, Trim, copy); }
        catch (Exception ex) { Log.Error("Normalizing/trimming failed, keeping the original audio of " + audioPath, ex); }
    }

    /// <summary>
    /// A new title from the transcript there is: the recording and its transcript are renamed, the text stays. Returns the (possibly
    /// new) path of the recording.
    /// </summary>
    /// <param name="mayReplace">As for <see cref="RetranscribeAsync"/>.</param>
    public async Task<string> RetitleAsync(string audioPath, CancellationToken ct = default, Func<bool>? mayReplace = null)
    {
        var oldTxt = Path.ChangeExtension(audioPath, ".txt");
        if (!File.Exists(oldTxt)) return audioPath;
        report?.Invoke(new ProgressInfo(ProgressKind.Titling));
        var text = File.ReadAllText(oldTxt);
        var title = await TitleAsync(text, ct);
        ct.ThrowIfCancellationRequested();
        if (mayReplace?.Invoke() == false) throw new NoteInUseException();
        // The user or a sync may have changed the text while the model was generating the title. Retry with the new text.
        if (!File.Exists(oldTxt) || File.ReadAllText(oldTxt) != text) throw new NoteInUseException();
        var folder = Path.GetDirectoryName(audioPath)!;
        var oldName = Path.GetFileNameWithoutExtension(audioPath);
        var others = Directory.EnumerateFiles(folder).Select(Path.GetFileNameWithoutExtension).OfType<string>().Where(n => !FileNames.Same(n, oldName));
        var name = NoteNaming.RenamedFor(oldName, title, others, File.GetCreationTime(audioPath), File.GetLastWriteTime(audioPath));
        var newPath = Path.Combine(folder, name + Path.GetExtension(audioPath));
        var newTxt = Path.Combine(folder, name + ".txt");
        if (name == oldName) { TitleWritten?.Invoke(name); return audioPath; }
        if (File.Exists(newPath) || File.Exists(newTxt)) return audioPath;   // never overwrite another note
        File.Move(audioPath, newPath);
        try { File.Move(oldTxt, newTxt); }
        catch
        {
            try { File.Move(newPath, audioPath); } catch (Exception undo) { Log.Error("Could not restore the original name " + audioPath, undo); }
            throw;
        }
        Log.Info($"Renamed to {newPath}");
        Stars?.Move(oldName, name);
        TitleWritten?.Invoke(name);
        return newPath;
    }

    /// <summary>The title is made from the text without the ("word"?) marks.</summary>
    async Task<string> TitleAsync(string text, CancellationToken ct)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(text, @"\s*\([""„“][^""„“”()]*[""“”]\?\)", "");
        var title = titles is IAsyncTitleGenerator a ? await a.GenerateAsync(clean, ct) : titles.Generate(clean);
        // A title without a single letter or digit ("[]", "...") would make a name nobody can find the note by.
        return title.Any(char.IsLetterOrDigit) ? title : new HeuristicTitleGenerator().Generate(clean);
    }
}
