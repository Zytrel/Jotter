using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// The notes that this PC transcribed with the local model only because the online service was away for a moment, waiting to be
/// transcribed again online. The list stays on this PC: with several devices on one Drive folder, only the one that made the
/// local transcript does it again. What made a transcript is recorded in <see cref="TranscriptSources"/>; this only holds the work to do.
/// </summary>
public sealed class CloudRedoQueue(string? path = null, Func<DateTime>? clock = null)
{
    /// <param name="Key">The transcript as the local model wrote it (<see cref="TranscriptSource.Key"/>). Any other text means that
    /// it was edited or replaced since, and is left alone.</param>
    /// <param name="Titled">The title was made from that transcript, so it is made again as well; false for a name the user gave.</param>
    /// <param name="Attempts">Tries that reached the service; each may cost quota.</param>
    /// <param name="Stopped">Not tried again until the settings change: "Account", "Rejected" or "Attempts".</param>
    public sealed record Entry(string Folder, string Name, string Key, bool Titled, int Attempts = 0, string? Stopped = null);

    /// <summary>A note to transcribe again now. <see cref="KeepName"/>: the title is the user's, only the text is replaced.</summary>
    public sealed record Work(Entry Entry, string AudioPath, bool KeepName)
    {
        public string TranscriptPath => Path.ChangeExtension(AudioPath, ".txt");
    }

    sealed class State
    {
        public List<Entry> Entries { get; set; } = [];
        public int Failures { get; set; }
        public DateTime NextTry { get; set; }
    }

    public const int MaxAttempts = 10;
    static readonly int[] WaitMinutes = [2, 5, 15, 30, 60];
    static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(60);
    static readonly TimeSpan LongestOfflineWait = TimeSpan.FromMinutes(10);   // no request gets through, so looking more often costs nothing

    readonly string path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "cloud-redo.json");
    readonly Func<DateTime> now = clock ?? (() => DateTime.UtcNow);
    readonly object gate = new();
    State? state;

    State Now
    {
        get
        {
            if (state != null) return state;
            try { if (File.Exists(path)) state = JsonSerializer.Deserialize<State>(File.ReadAllText(path)); }
            catch (Exception ex) { Log.Error("Reading the list of notes to transcribe again failed", ex); }
            return state ??= new();
        }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(state));
        }
        catch (Exception ex) { Log.Error("Saving the list of notes to transcribe again failed", ex); }
    }

    static TimeSpan Wait(int failures) => TimeSpan.FromMinutes(WaitMinutes[Math.Clamp(failures, 0, WaitMinutes.Length - 1)]);

    /// <summary>The local model stood in for the service, which is expected back.</summary>
    public void Add(string transcriptPath, string key, bool titled)
    {
        lock (gate)
        {
            var s = Now;
            s.Entries.RemoveAll(e => e.Key == key);
            s.Entries.Add(new(Path.GetDirectoryName(transcriptPath)!, Path.GetFileNameWithoutExtension(transcriptPath), key, titled));
            var first = now() + Wait(0);
            if (s.NextTry < first) s.NextTry = first;
            Save();
        }
        Log.Info("Transcribed locally because the online service is away; it is transcribed again when the service is back: " + transcriptPath);
    }

    static bool Waiting(Entry e, string folder) => e.Stopped == null && FileNames.Same(e.Folder, Path.TrimEndingDirectorySeparator(folder));

    /// <summary>Is there a note to try now?</summary>
    public bool IsDue(string folder)
    {
        lock (gate)
        {
            var s = Now; var t = now();
            // A time further ahead than any wait comes from a clock that was set back.
            return s.Entries.Any(e => Waiting(e, folder)) && (t >= s.NextTry || s.NextTry > t + LongestWait);
        }
    }

    /// <summary>
    /// The next notes to transcribe again, the least tried first. Notes that were edited, replaced, deleted or transcribed by
    /// another device since then are dropped from the list.
    /// </summary>
    /// <param name="wanted">False for a recording that is not to go to the service any more: it keeps its local transcript and leaves the list.</param>
    public List<Work> Take(string folder, TranscriptSources sources, int max = 5, Func<string, bool>? wanted = null)
    {
        var work = new List<Work>();
        if (!Directory.Exists(folder)) return work;   // a drive that is away says nothing about its notes
        List<Entry> waiting;
        lock (gate) waiting = Now.Entries.Where(e => Waiting(e, folder)).OrderBy(e => e.Attempts).ToList();
        foreach (var e in waiting)
        {
            if (work.Count >= max) break;
            try
            {
                if (sources.Get(e.Key).Source is { Fallback: true } && Find(e) is { } w)
                {
                    if (wanted?.Invoke(w.AudioPath) != false) work.Add(w);
                    else { Log.Info("Not transcribed again, only long recordings go to the online service now: " + e.Name); Done(e); }
                }
                else { Log.Info("Not transcribed again, the note was changed or removed: " + e.Name); Done(e); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info($"{e.Name} cannot be read now: {ex.Message}"); }
        }
        return work;
    }

    static Work? Find(Entry e)
    {
        var stamp = TranscriptSource.NoteStamp(e.Name);
        foreach (var name in Directory.EnumerateFiles(e.Folder, "*.txt").Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(n => TranscriptSource.NoteStamp(n) == stamp).OrderByDescending(n => FileNames.Same(n, e.Name)))
            if (KeyOf(Path.Combine(e.Folder, name + ".txt")) == e.Key && NoteFiles.FindAudio(e.Folder, name) is { } audio)
                return new(e, audio, KeepName: !e.Titled || !FileNames.Same(name, e.Name));
        return null;
    }

    static string KeyOf(string txt) => TranscriptSource.Key(Path.GetFileNameWithoutExtension(txt), TranscriptSources.Md5Of(txt));

    /// <summary>Is the transcript still the one the local model wrote?</summary>
    public static bool Untouched(Work w)
    {
        try { return File.Exists(w.TranscriptPath) && KeyOf(w.TranscriptPath) == w.Entry.Key; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Done(Entry entry)
    {
        lock (gate) { if (Now.Entries.RemoveAll(e => e.Key == entry.Key) > 0) Save(); }
    }

    /// <summary>A try failed. What passes by itself makes the whole list wait longer each time; anything else stops this note.</summary>
    public void Failed(Entry entry, CloudFailure why)
    {
        lock (gate)
        {
            var s = Now;
            var i = s.Entries.FindIndex(e => e.Key == entry.Key);
            if (i < 0) return;
            var e = s.Entries[i];
            if (why != CloudFailure.Offline) e = e with { Attempts = e.Attempts + 1 };
            if (!why.Passes()) e = e with { Stopped = why.ToString() };
            else
            {
                if (e.Attempts >= MaxAttempts) e = e with { Stopped = "Attempts" };
                var wait = Wait(++s.Failures);
                s.NextTry = now() + (why == CloudFailure.Offline && wait > LongestOfflineWait ? LongestOfflineWait : wait);
            }
            s.Entries[i] = e;
            Save();
        }
    }

    /// <summary>The service just transcribed something: the waiting notes can follow at once.</summary>
    public void ServiceWorks()
    {
        lock (gate)
        {
            var s = Now;
            if (s.Entries.Count == 0 && s.Failures == 0) return;
            s.Failures = 0; s.NextTry = default;
            for (var i = 0; i < s.Entries.Count; i++) if (s.Entries[i].Stopped == nameof(CloudFailure.Account)) s.Entries[i] = s.Entries[i] with { Stopped = null };
            Save();
        }
    }

    /// <summary>The settings of the service changed (another key, another model): everything gets a new chance.</summary>
    public void Reset()
    {
        lock (gate)
        {
            var s = Now;
            if (s.Entries.Count == 0) return;
            s.Failures = 0; s.NextTry = default;
            s.Entries = s.Entries.Select(e => e with { Attempts = 0, Stopped = null }).ToList();
            Save();
        }
    }
}

/// <summary>Works through the due notes of a <see cref="CloudRedoQueue"/>, without any UI.</summary>
public static class CloudRedo
{
    /// <param name="processor">Must use the online service only: a second local transcript would gain nothing.</param>
    /// <param name="mayReplace">Asked right before a note is changed, e.g. false while the user edits it; it is tried again later.</param>
    /// <param name="onDone">(old audio path, result) after a note was replaced.</param>
    public static async Task RunAsync(CloudRedoQueue queue, IReadOnlyList<CloudRedoQueue.Work> todo, NoteProcessor processor,
        Func<bool> shouldStop, CancellationToken ct, Func<CloudRedoQueue.Work, bool>? mayReplace = null,
        Action<int, int, string>? onStart = null, Action<string, NoteProcessor.RetranscribeResult>? onDone = null)
    {
        for (var i = 0; i < todo.Count; i++)
        {
            if (shouldStop()) return;
            var w = todo[i];
            onStart?.Invoke(i + 1, todo.Count, w.AudioPath);
            bool May() => CloudRedoQueue.Untouched(w) && (mayReplace == null || mayReplace(w));
            try
            {
                var result = await Task.Run(async () => w.KeepName
                    ? new NoteProcessor.RetranscribeResult(await processor.RetranscribeAsync(w.AudioPath, ct, May), w.AudioPath)
                    : await processor.RetranscribeAndRenameAsync(w.AudioPath, ct, May));
                queue.Done(w.Entry);
                onDone?.Invoke(w.AudioPath, result);
            }
            catch (NoteInUseException) { Log.Info("Left for later, the note is in use or was changed: " + w.AudioPath); }
            catch (NoSpeechException) { Log.Info("The online service found no speech, the local transcript stays: " + w.AudioPath); queue.Done(w.Entry); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                var why = CloudFailures.Of(ex);
                Log.Info($"Transcribing again online failed ({why}: {ex.Message}); the local transcript stays: {w.AudioPath}");
                queue.Failed(w.Entry, why);
                if (why.Passes()) return;   // the others would fail the same way
            }
        }
    }
}
