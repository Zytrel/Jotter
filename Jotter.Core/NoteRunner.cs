namespace Jotter.Core;

/// <summary>Where a recording that still has to be handled stands; finished ones have no entry.</summary>
public enum NoteStatus { Waiting, Failed, Working }

/// <summary>What one scan of the folder found to do: new recordings, named ones without transcript, and transcript-only notes.</summary>
public sealed class ScanPlan
{
    /// <summary>All files to handle, in the order they are processed.</summary>
    public List<string> Todo { get; } = [];
    /// <summary>Named recordings without transcript: transcript only, never renamed.</summary>
    public HashSet<string> TranscribeOnly { get; } = new(FileNames.Comparer);
    /// <summary>Transcript-only notes: title and date from the text.</summary>
    public HashSet<string> Retitle { get; } = new(FileNames.Comparer);
    // Older versions left transcripts alongside unnamed recordings. Replace those as before, but keep a text arriving after the scan.
    internal HashSet<string> ExistingTexts { get; } = new(FileNames.Comparer);

    /// <summary>How many files <c>leave</c> took out of the plan.</summary>
    public int Left { get; private set; }

    /// <param name="skip">Recordings the user cancelled: left alone until they change or the app starts again.</param>
    /// <param name="leave">Files that are not to be handled at all (old recordings that "Delete old recordings" takes next).</param>
    public static ScanPlan Build(IReadOnlyCollection<string> files, NoSpeechMemory noSpeech, NoSpeechMemory? skip = null, Func<string, bool>? leave = null)
    {
        var plan = new ScanPlan();
        plan.Todo.AddRange(NoteProcessor.FindNew(files).Where(f => !noSpeech.Contains(f)));
        if (plan.Todo.Count > 0) plan.ExistingTexts.UnionWith(files.Where(NoteIds.IsTranscript));
        foreach (var f in NoteProcessor.FindUntranscribed(files).Where(f => !noSpeech.Contains(f))) { plan.TranscribeOnly.Add(f); plan.Todo.Add(f); }
        foreach (var f in NoteProcessor.FindUnnamedOrphanTranscripts(files).Where(f => !noSpeech.Contains(f))) { plan.Retitle.Add(f); plan.Todo.Add(f); }
        if (skip != null) plan.Todo.RemoveAll(skip.Contains);
        if (leave != null) plan.Left = plan.Todo.RemoveAll(f => leave(f));
        if (plan.Left > 0) { plan.TranscribeOnly.IntersectWith(plan.Todo); plan.Retitle.IntersectWith(plan.Todo); }
        return plan;
    }

    /// <summary>
    /// Leaves only the recordings that are wanted now, and no transcript-only notes: for a run that uses nothing but the online
    /// transcription. The others wait for the next full run.
    /// </summary>
    public ScanPlan OnlyRecordings(Func<string, bool> wanted)
    {
        Todo.RemoveAll(f => Retitle.Contains(f) || !wanted(f));
        TranscribeOnly.IntersectWith(Todo);
        Retitle.Clear();
        return this;
    }

    /// <summary>What the list marks: by name without extension, whether a note to handle waits or failed (and is unchanged since).</summary>
    public Dictionary<string, NoteStatus> Statuses(NoSpeechMemory failedFiles)
    {
        var statuses = new Dictionary<string, NoteStatus>(FileNames.Comparer);
        foreach (var path in Todo) statuses[Path.GetFileNameWithoutExtension(path)] = failedFiles.Contains(path) ? NoteStatus.Failed : NoteStatus.Waiting;
        return statuses;
    }
}

/// <summary>Outcome of <see cref="NoteRunner.RunAsync"/>.</summary>
public sealed record RunResult(int Errors, string LastError, bool ModelLoadBlocked);

/// <summary>
/// The processing queue of one run, without any UI: works through a <see cref="ScanPlan"/> file by file, remembers recordings
/// without speech and failed files, and stops at once when the same model cannot be loaded. The UI reports through callbacks.
/// </summary>
public static class NoteRunner
{
    /// <param name="collect">
    /// First the transcripts of all recordings, then all corrections and titles, instead of recording by recording: for a
    /// graphics card that holds only one of the two models at a time, each is then loaded once per run. The transcripts wait
    /// in memory; a run that ends in between leaves those recordings as they were, for the next scan.
    /// </param>
    /// <param name="kept">
    /// Where the waiting transcripts of a collected run are kept besides the memory, so the next run (after Stop, after the app
    /// was closed or crashed) starts from them instead of transcribing again. Without it they are made again.
    /// </param>
    public static async Task<RunResult> RunAsync(
        ScanPlan plan, NoteProcessor processor, NoSpeechMemory noSpeech, NoSpeechMemory failedFiles,
        Func<bool> shouldStop, CancellationToken ct,
        Action<int, int, string>? onStart = null,        // (1-based index, total, path)
        Action<Exception>? onError = null,
        Action? afterEach = null,
        bool collect = false,
        Action<int, int, string>? onFinishStart = null,  // collect only: the text part of a recording begins
        HeardStore? kept = null,
        Func<Exception, string>? say = null)             // the text of an error for the user; without it, the error's own message
    {
        int errors = 0; string lastError = ""; var blocked = false;
        var todo = plan.Todo;
        var heard = new Dictionary<string, NoteProcessor.Heard>();

        // Recordings the user deleted while they waited (or while they were worked on) are no errors: they are left out
        // with a line in the log, and do not count in "recording 2 of 5". A folder that is away is a real error.
        var gone = new HashSet<int>();
        bool Deleted(string path)
        {
            try { return !File.Exists(path) && Directory.Exists(Path.GetDirectoryName(path)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        }
        void Skip(int i, string path, string when)
        {
            if (!gone.Add(i)) return;
            Log.Info($"Skipped, the recording was deleted {when}: {path}");
            heard.Remove(path);
            kept?.Remove(path);
        }
        int Position(int i) => i + 1 - gone.Count(g => g < i);
        int Total() => todo.Count - gone.Count;

        // One file's step, with everything that can go wrong. False: the run ends here.
        async Task<bool> StepAsync(int i, string path, Func<Task> work)
        {
            try { await work(); }
            catch (NoSpeechException)
            {
                Log.Info("No speech in " + path + ": no transcript written");
                if (plan.TranscribeOnly.Contains(path) || plan.Retitle.Contains(path) ||
                    processor.Stars?.IsStarred(Path.GetFileNameWithoutExtension(path)) == true) noSpeech.Add(path);
            }
            catch (OperationCanceledException) when (shouldStop()) { Log.Info("Stopped during " + path); return false; }
            catch (NoteInUseException)
            {
                // Its files changed meanwhile (edited, or brought by a sync). That is no error: what is there now stays, and
                // the next scan sees whether the note still needs something.
                Log.Info("Left as it is, the note was changed meanwhile: " + path);
                heard.Remove(path);
                kept?.Remove(path);
            }
            catch (Exception ex) when (FindModelLoadFailure(ex) == null && Deleted(path)) { Skip(i, path, "while it was processed (" + ex.Message + ")"); }
            catch (Exception ex)
            {
                errors++; lastError = $"{Path.GetFileName(path)}: {say?.Invoke(ex) ?? ex.Message}"; onError?.Invoke(ex);
                if (ex is not IOException) failedFiles.Add(path);   // file errors (still syncing, locked) are tried again
                Log.Error("Processing failed for " + path, ex);
                if (FindModelLoadFailure(ex) is { } load)
                {
                    // The same model would fail for every remaining recording: stop here with one error; Retry tries again.
                    lastError = load.Message;
                    blocked = true;
                    Log.Info($"Speech model unavailable: stopping this run, {todo.Count - i - 1} recording(s) left for Retry");
                    return false;
                }
            }
            afterEach?.Invoke();
            return true;
        }

        // A new recording whose transcript was written or edited by someone else while it was worked on: that text stays, and the
        // recording gets its title from it. Without the title it would count as new, and the next run would replace the text after all.
        async Task NewAsync(string path, Func<Task> work)
        {
            try { await work(); }
            catch (NoteInUseException) when (HasText(path))
            {
                Log.Info("The transcript was changed meanwhile and stays, only the title is made: " + path);
                await Task.Run(() => processor.RetitleAsync(path, ct));
            }
        }
        static bool HasText(string path)
        {
            var txt = Path.ChangeExtension(path, ".txt");
            return File.Exists(txt) && File.ReadAllText(txt).Count(char.IsLetter) >= 3;
        }

        var ended = false;
        for (int i = 0; i < todo.Count; i++)
        {
            if (shouldStop()) { Log.Info($"Paused: {todo.Count - i} recording(s) left for later"); ended = true; break; }
            var path = todo[i];
            // All that wait, not only this one: the count is right from the next recording on.
            for (int j = i; j < todo.Count; j++) if (Deleted(todo[j])) Skip(j, todo[j], "while it waited");
            if (gone.Contains(i)) { afterEach?.Invoke(); continue; }
            if (collect && plan.Retitle.Contains(path)) continue;   // text only: with the other titles
            onStart?.Invoke(Position(i), Total(), path);
            var go = await StepAsync(i, path, async () =>
            {
                if (plan.Retitle.Contains(path)) await Task.Run(() => processor.RetitleTranscriptAsync(path, ct));
                else if (plan.TranscribeOnly.Contains(path)) await Task.Run(() => processor.RetranscribeAsync(path, ct, onlyIfMissing: true));
                else if (kept?.Find(path) is { } waiting)
                {
                    // Heard in an earlier run that ended before the title: the speech model is not needed for it again.
                    Log.Info("Using the transcript an earlier run made of " + path);
                    if (collect) heard[path] = waiting;
                    else { await NewAsync(path, () => Task.Run(() => processor.FinishAsync(waiting, ct))); kept.Remove(path); }
                }
                else
                {
                    var missing = !plan.ExistingTexts.Contains(Path.ChangeExtension(path, ".txt"));
                    if (!collect) await NewAsync(path, () => Task.Run(() => processor.ProcessAsync(path, ct, onlyIfMissing: missing)));
                    else await NewAsync(path, async () =>
                    {
                        var h = await Task.Run(() => processor.HearAsync(path, ct, onlyIfMissing: missing));
                        if (h.Done == null) { heard[path] = h; kept?.Add(h); }
                    });
                }
            });
            if (!go) { ended = true; break; }
        }

        for (int i = 0; collect && !ended && i < todo.Count; i++)
        {
            var path = todo[i];
            var retitle = plan.Retitle.Contains(path);
            if (gone.Contains(i) || (!retitle && !heard.ContainsKey(path))) continue;
            if (shouldStop()) break;
            if (Deleted(path)) { Skip(i, path, "while it waited for its title"); afterEach?.Invoke(); continue; }
            if (retitle) onStart?.Invoke(Position(i), Total(), path); else onFinishStart?.Invoke(Position(i), Total(), path);
            var go = await StepAsync(i, path, async () =>
            {
                if (retitle) { await Task.Run(() => processor.RetitleTranscriptAsync(path, ct)); return; }
                await NewAsync(path, () => Task.Run(() => processor.FinishAsync(heard[path], ct)));
                heard.Remove(path);
                kept?.Remove(path);
            });
            if (!go) break;
        }
        // Failed ones are counted above; the rest was stopped before its title.
        var open = heard.Keys.Count(p => !failedFiles.Contains(p));
        if (open > 0) Log.Info($"{open} recording(s) have a transcript but no title yet: nothing was written, the next run " + (kept != null ? "continues with their titles" : "does them again"));
        return new RunResult(errors, lastError, blocked);
    }

    static ModelLoadException? FindModelLoadFailure(Exception? ex)
    {
        for (; ex != null; ex = ex.InnerException) if (ex is ModelLoadException m) return m;
        return null;
    }
}
