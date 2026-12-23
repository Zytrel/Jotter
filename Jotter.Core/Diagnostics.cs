using System.Text;

namespace Jotter.Core;

/// <summary>Very small thread-safe file log. Nothing is logged until <see cref="Init"/> is called.</summary>
public static class Log
{
    static readonly object Gate = new();
    static string? path;

    public static string? Path => path;

    /// <summary>A model helper process has no log file: it hands level and message to Jotter.</summary>
    public static Action<string, string>? Forward { get; set; }

    public static void Init(string file)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        path = file;
        // Keep the log small: beyond 2 MB it is moved to "<name>.old.log" (replacing the previous one), so the history right before
        // a problem is not lost.
        try { if (File.Exists(file) && new FileInfo(file).Length > 2_000_000) File.Move(file, OldPath(file), true); } catch { }
        Info("--- Jotter started ---");
    }

    public static string OldPath(string file) => System.IO.Path.ChangeExtension(file, ".old" + System.IO.Path.GetExtension(file));

    public static void Info(string message) => Write("INFO ", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex == null ? message : $"{message}: {ex}");

    static void Write(string level, string message)
    {
        if (Forward is { } forward) { forward(level.Trim(), message); return; }
        if (path == null) return;
        lock (Gate)
        {
            try { File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}", Encoding.UTF8); }
            catch { /* logging must never break processing */ }
        }
    }
}

/// <summary>
/// Asked when a model file looks damaged or cannot be loaded: "delete this file and download it again?".
/// Returns true only if the user agreed. Files are never deleted without that answer.
/// </summary>
public delegate Task<bool> ModelRepairPrompt(string modelPath, string reason);

/// <summary>Fetches a model file that is not there yet (<see cref="ModelDownloader.EnsureAsync"/>).</summary>
public delegate Task ModelDownload(string url, string path, ProgressKind kind, CancellationToken ct);

public enum ProgressKind { DownloadingWhisper, DownloadingLlm, LoadingModel, LoadingLlm, Transcribing, Normalizing, Correcting, Titling, Renaming }

/// <summary>Current processing phase; <see cref="Percent"/> is -1 when unknown. The UI turns it into a localized text.</summary>
public record ProgressInfo(ProgressKind Kind, int Percent = -1);

/// <summary>Decides which progress texts go to the log: no repeated identical lines, and downloads only every 10 percent.</summary>
public sealed class PhaseLogFilter
{
    string? last;

    public bool ShouldLog(ProgressInfo p, string text)
    {
        var key = p.Kind is ProgressKind.DownloadingWhisper or ProgressKind.DownloadingLlm ? $"{p.Kind}:{(p.Percent < 0 ? -1 : p.Percent / 10)}" : text;
        if (key == last) return false;
        last = key;
        return true;
    }
}

/// <summary>Downloads a model file with percent progress; the file appears only when complete.</summary>
public static class ModelDownloader
{
    /// <summary>A download that receives no data for this long fails instead of hanging forever.</summary>
    public static readonly TimeSpan StallTimeout = TimeSpan.FromMinutes(2);

    public static async Task EnsureAsync(string url, string path, ProgressKind kind, Action<ProgressInfo>? report, CancellationToken ct, bool replace = false)
    {
        if (File.Exists(path) && !replace) return;   // size/consistency is checked by the caller, which may ask the user before replacing it
        Log.Info($"Downloading {url}");
        using var http = ApiHttp.Create(Timeout.InfiniteTimeSpan);
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? -1;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        var written = await SaveAsync(src, path, total, pct => report?.Invoke(new ProgressInfo(kind, pct)), StallTimeout, ct);
        Log.Info($"Download finished: {path} ({written} bytes)");
    }

    /// <summary>
    /// Copies the stream to "path.part" and moves it to <paramref name="path"/> only when complete. On any failure, a stall or a
    /// cancel, the partial file is deleted (a model is 1.5 GB or more, and a partial file is never resumed anyway).
    /// </summary>
    public static async Task<long> SaveAsync(Stream src, string path, long total, Action<int>? percent, TimeSpan stallTimeout, CancellationToken ct)
    {
        var tmp = path + ".part";
        try
        {
            long done = 0;
            await using (var dst = File.Create(tmp))
            {
                var buf = new byte[1 << 20];
                int last = -2, n;
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    stall.CancelAfter(stallTimeout);
                    try { n = await src.ReadAsync(buf, stall.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    { throw new IOException($"Download stalled: no data for {stallTimeout.TotalSeconds:0} seconds. Please try again."); }
                    if (n <= 0) break;
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    var pct = total > 0 ? (int)(done * 100 / total) : -1;
                    if (pct != last) { last = pct; percent?.Invoke(pct); }
                }
            }
            if (total > 0 && done != total) throw new IOException($"Download incomplete: got {done} of {total} bytes. Please try again.");
            File.Move(tmp, path, true);
            return done;
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception ex) { Log.Error("Could not delete the partial download " + tmp, ex); }
            throw;
        }
    }
}
