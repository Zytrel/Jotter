using System.Text.Json;
using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// Which speech model counts as the stronger one. Only a strictly stronger model replaces a transcript, so a note cannot go back
/// and forth between models, or between devices with different ones.
/// </summary>
public static class ModelStrength
{
    /// <summary>
    /// An online service, whichever model it runs: below the big local models, which the user prefers to it, but not below the
    /// smaller ones, which are clearly less accurate.
    /// </summary>
    const int Online = 4;

    /// <summary>The place of a local model; null for one this version does not know.</summary>
    public static int? Of(string model) => model.ToLowerInvariant() switch
    {
        "tiny" => 1,
        "base" => 2,
        "small" => 3,
        "medium" => 4,
        // On trial: measured on German speech, Turbo did better on a long piece (5.2 against 6.6 % wrong words) but worse on single
        // sentences (7.8 against 5.4 %). It ranks higher so that it redoes what the phone made with Parakeet.
        "parakeet-v3" or "parakeet v3" => 5,   // the second is what the phone calls it
        "large-v3-turbo" => 6,
        "large-v3" => 7,
        _ => null,
    };

    /// <summary>Is the model stronger than what made this transcript? False when one of them is not known.</summary>
    public static bool Beats(string model, TranscriptSource made) => Of(model) > (made.Cloud ? Online : Of(made.Model));
}

/// <summary>
/// "Retranscribe with a stronger model": finds the notes whose transcript is from a weaker model or an online service, and that
/// nobody edited (<see cref="TranscriptSources.IsAsMade"/>). There is no list of work to keep: what made a transcript says
/// whether there is something to do. Only the notes where the stronger model did no better are remembered.
/// </summary>
public sealed class StrongerRedo(string? path = null)
{
    /// <param name="Key">The transcript as it was found; any other text is left alone.</param>
    public sealed record Work(string AudioPath, string Key, TranscriptSource Made)
    {
        public string TranscriptPath => Path.ChangeExtension(AudioPath, ".txt");
    }

    /// <summary>After so many errors a note waits for the next start.</summary>
    public const int MaxErrors = 3;

    readonly string path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "stronger-redo.json");
    readonly object gate = new();
    readonly Dictionary<string, int> errors = new();
    readonly Dictionary<string, (long Length, DateTime Written, string Key)> keys = new(FileNames.Comparer);   // so that a look reads only the texts that are new
    Dictionary<string, string>? settled;   // transcript, and the model that did no better

    Dictionary<string, string> Settled
    {
        get
        {
            if (settled != null) return settled;
            try { if (File.Exists(path)) settled = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)); }
            catch (Exception ex) { Log.Error("Reading the list of notes that stay as they are failed", ex); }
            return settled ??= new();
        }
    }

    /// <summary>The notes the model can do better, the newest first.</summary>
    /// <param name="leave">Recordings to leave out.</param>
    /// <param name="keep">Recordings whose transcript is to stay as it is, by what made it. Only asked about those the model could do better.</param>
    public List<Work> Find(string folder, TranscriptSources sources, string model, Func<string, bool>? leave = null, Func<string, TranscriptSource, bool>? keep = null)
    {
        var work = new List<Work>();
        if (ModelStrength.Of(model) is not { } strength || !Directory.Exists(folder)) return work;
        var files = NoteProcessor.ListFiles(folder);
        var texts = files.Where(f => Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase)).ToHashSet(FileNames.Comparer);
        foreach (var audio in files.Where(NoteFiles.IsAudio).OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(audio);
            if (!NoteNaming.IsAlreadyNamed(name) || !texts.Contains(Path.ChangeExtension(audio, ".txt"))) continue;   // the scan takes those
            if (KeyOf(Path.ChangeExtension(audio, ".txt")) is not { } key || !sources.IsAsMade(key)
                || sources.Get(key).Source is not { } made || !ModelStrength.Beats(model, made)) continue;
            lock (gate)
                if (errors.GetValueOrDefault(key) >= MaxErrors || (Settled.TryGetValue(key, out var tried) && ModelStrength.Of(tried) >= strength)) continue;
            if (leave?.Invoke(audio) != true && keep?.Invoke(audio, made) != true) work.Add(new(audio, key, made));
        }
        return work;
    }

    string? KeyOf(string txt)
    {
        try
        {
            var f = new FileInfo(txt);
            var (length, written) = (f.Length, f.LastWriteTimeUtc);
            lock (gate) if (keys.TryGetValue(txt, out var known) && (known.Length, known.Written) == (length, written)) return known.Key;
            var key = TranscriptSource.Key(Path.GetFileNameWithoutExtension(txt), TranscriptSources.Md5Of(txt));
            lock (gate) keys[txt] = (length, written, key);
            return key;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Is the transcript still the one that was found? Reads the file itself.</summary>
    public static bool Untouched(Work w)
    {
        try { return File.Exists(w.TranscriptPath) && TranscriptSource.Key(Path.GetFileNameWithoutExtension(w.TranscriptPath), TranscriptSources.Md5Of(w.TranscriptPath)) == w.Key; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>The model did no better: not tried again, except with a stronger one.</summary>
    void Settle(Work w, string model)
    {
        lock (gate)
        {
            Settled[w.Key] = model;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                AtomicFile.WriteAllText(path, JsonSerializer.Serialize(settled));
            }
            catch (Exception ex) { Log.Error("Saving the list of notes that stay as they are failed", ex); }
        }
    }

    /// <param name="Replaced">How many notes got a new transcript.</param>
    /// <param name="Blocked">The model itself is not to be had now (it cannot be loaded, or a weaker one stood in for it): the other notes would end the same way.</param>
    public sealed record Outcome(int Replaced, bool Blocked);

    /// <summary>Works through the notes without any UI. Only the text is replaced: title, file name, star and read mark stay.</summary>
    /// <param name="processor">Must use the local model only.</param>
    /// <param name="used">What made the transcript that <paramref name="processor"/> heard last.</param>
    /// <param name="mayReplace">Asked right before a note is changed, e.g. false while the user edits it; it is tried again later.</param>
    public async Task<Outcome> RunAsync(IReadOnlyList<Work> todo, NoteProcessor processor, Func<TranscriptSource?> used, Func<bool> shouldStop,
        CancellationToken ct, Func<Work, bool>? mayReplace = null, Action<int, int, string>? onStart = null, Action<Work, string>? onDone = null)
    {
        var replaced = 0;
        for (var i = 0; i < todo.Count; i++)
        {
            if (shouldStop()) break;
            var w = todo[i];
            if (!File.Exists(w.AudioPath)) continue;   // deleted meanwhile
            onStart?.Invoke(i + 1, todo.Count, w.AudioPath);
            string? by = null; var weaker = false;
            bool Better(string text)
            {
                by = used()?.Model;
                if (by == null || !ModelStrength.Beats(by, w.Made)) { weaker = true; return false; }
                // Far less text than before: the model lost a part of the recording.
                return text.Count(char.IsLetter) * 2 >= File.ReadAllText(w.TranscriptPath).Count(char.IsLetter);
            }
            bool May()
            {
                if (!Untouched(w) || mayReplace?.Invoke(w) == false) return false;
                new OriginalBackup(Path.Combine(Path.GetDirectoryName(w.AudioPath)!, DriveSync.ReplacedFolder)).Backup(w.TranscriptPath);
                return true;
            }
            try
            {
                var text = await Task.Run(() => processor.RetranscribeAsync(w.AudioPath, ct, May, Better));
                replaced++;
                Log.Info($"Transcribed again with a stronger model ({w.Made.Details} before, {by} now): {w.AudioPath}");
                onDone?.Invoke(w, text);
            }
            catch (NoteInUseException) { Log.Info("Left for later, the note is in use or was changed: " + w.AudioPath); }
            catch (TranscriptRefusedException) when (weaker)
            {
                Log.Info($"The stronger model is not available now ({by ?? "unknown"} was used); the transcripts stay: {w.AudioPath}");
                return new(replaced, true);
            }
            catch (Exception ex) when (ex is TranscriptRefusedException or NoSpeechException)
            {
                Log.Info($"The stronger model found less than the transcript has, which stays: {w.AudioPath}");
                if ((used()?.Model ?? by) is { } model) Settle(w, model);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (ModelLoadException ex) { Log.Error("Transcribing again: the speech model could not be loaded", ex); return new(replaced, true); }
            catch (Exception ex)
            {
                if (!File.Exists(w.AudioPath)) continue;
                Log.Error("Transcribing again with a stronger model failed, the transcript stays: " + w.AudioPath, ex);
                lock (gate) errors[w.Key] = errors.GetValueOrDefault(w.Key) + 1;
                break;   // e.g. the graphics card is full right now: the others wait
            }
        }
        return new(replaced, false);
    }
}
