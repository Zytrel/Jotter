namespace Jotter.Core;

/// <summary>Runs work in the background and gives up waiting after a timeout (the abandoned work is cancelled, not awaited).</summary>
public static class Watchdog
{
    public static async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> work, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var task = Task.Run(() => work(cts.Token), CancellationToken.None);
        var finished = await Task.WhenAny(task, Task.Delay(timeout, ct));
        if (finished == task) return await task;
        if (ct.IsCancellationRequested)
        {
            // User cancel: the linked token is already cancelled; give the native code a moment to return so nothing disposes
            // the model underneath it.
            try { await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(15))); } catch { }
            _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            ct.ThrowIfCancellationRequested();
        }
        cts.Cancel();
        _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);   // never leave an unobserved exception behind
        throw new TimeoutException($"No result after {timeout.TotalSeconds:0} seconds.");
    }
}

public interface ITranscriber { Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default); }

/// <summary>Fixes transcript passages that Whisper marked as unclear, e.g. ("word"?).</summary>
public interface ITranscriptCorrector { Task<string> CorrectAsync(string transcript, CancellationToken ct = default); }
