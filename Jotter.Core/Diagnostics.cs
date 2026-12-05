using System.Text;

namespace Jotter.Core;

/// <summary>Very small thread-safe file log. Nothing is logged until <see cref="Init"/> is called.</summary>
public static class Log
{
    static readonly object Gate = new();
    static string? path;

    public static string? Path => path;

    public static void Init(string file)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        path = file;
        // Keep the log small: start over when it grows beyond 2 MB.
        try { if (File.Exists(file) && new FileInfo(file).Length > 2_000_000) File.Delete(file); } catch { }
        Info("--- Jotter started ---");
    }

    public static void Info(string message) => Write("INFO ", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex == null ? message : $"{message}: {ex}");

    static void Write(string level, string message)
    {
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

public enum ProgressKind { DownloadingWhisper, DownloadingLlm, LoadingModel, Transcribing, Normalizing, Correcting, Titling, Renaming }

/// <summary>Current processing phase; <see cref="Percent"/> is -1 when unknown. The UI turns it into a localized text.</summary>
public record ProgressInfo(ProgressKind Kind, int Percent = -1);

/// <summary>Downloads a model file with percent progress; the file appears only when complete.</summary>
public static class ModelDownloader
{
    public static async Task EnsureAsync(string url, string path, ProgressKind kind, Action<ProgressInfo>? report, CancellationToken ct, bool replace = false)
    {
        if (File.Exists(path) && !replace) return;   // size/consistency is checked by the caller, which may ask the user before replacing it
        Log.Info($"Downloading {url}");
        var tmp = path + ".part";
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? -1;
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(tmp))
        {
            var buf = new byte[1 << 20];
            long done = 0; int last = -2, n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                var pct = total > 0 ? (int)(done * 100 / total) : -1;
                if (pct != last) { last = pct; report?.Invoke(new ProgressInfo(kind, pct)); }
            }
        }
        var written = new FileInfo(tmp).Length;
        if (total > 0 && written != total)
        {
            File.Delete(tmp);
            throw new IOException($"Download incomplete: got {written} of {total} bytes. Please try again.");
        }
        File.Move(tmp, path, true);
        Log.Info($"Download finished: {path} ({written} bytes)");
    }
}
