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

    /// <summary>The pauses before trying again after a failure that usually passes (server busy, gateway timeout, lost connection).</summary>
    static readonly TimeSpan[] RetryPauses = [.. new[] { 2, 5, 15, 30, 60 }.Select(s => TimeSpan.FromSeconds(s))];
    const int RetriesWhenUnreachable = 3;   // no answer at all, e.g. offline: a smaller model that is there should not wait for long
    const int MostAttempts = 30;
    const string Passing = "passing";       // marks an exception in its Data: worth another attempt

    /// <summary>
    /// Fetches the file if it is not there. A passing failure is tried again after a pause and goes on where it stopped, when the
    /// server allows that. A cancel or the final failure leaves no partial file behind.
    /// </summary>
    public static async Task EnsureAsync(string url, string path, ProgressKind kind, Action<ProgressInfo>? report, CancellationToken ct, bool replace = false,
        HttpMessageHandler? handler = null, IReadOnlyList<TimeSpan>? pauses = null)
    {
        if (File.Exists(path) && !replace) return;   // size/consistency is checked by the caller, which may ask the user before replacing it
        Log.Info($"Downloading {url}");
        pauses ??= RetryPauses;
        var tmp = path + ".part";
        using var http = ApiHttp.Create(Timeout.InfiniteTimeSpan, handler);
        var part = new Part();
        try
        {
            for (int attempt = 1, failures = 0; ; attempt++)
            {
                var before = part.Done;
                try
                {
                    await AttemptAsync(http, url, tmp, part, p => report?.Invoke(new ProgressInfo(kind, p)), ct);
                    File.Move(tmp, path, true);
                    Log.Info($"Download finished: {path} ({part.Done} bytes)");
                    return;
                }
                catch (Exception ex) when (ex.Data.Contains(Passing) && !ct.IsCancellationRequested)
                {
                    if (part.Done - before > 1 << 20) failures = 0;   // it got somewhere: the patience starts again
                    var unreachable = ex is HttpRequestException { StatusCode: null } && part.Done == 0;
                    var most = unreachable ? Math.Min(RetriesWhenUnreachable, pauses.Count) : pauses.Count;
                    if (failures >= most || attempt >= MostAttempts) throw;
                    var pause = pauses[failures++];
                    if (ex.Data["retryAfter"] is TimeSpan asked && asked > pause) pause = asked < TimeSpan.FromMinutes(1) ? asked : TimeSpan.FromMinutes(1);
                    Log.Info($"Download failed ({ex.Message}); trying again in {pause.TotalSeconds:0} s");
                    report?.Invoke(new ProgressInfo(kind, part.Percent));   // the download is still on, also before the first byte
                    await Task.Delay(pause, ct);
                }
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is not OperationCanceledException)
        {
            DeletePartial(tmp);
            throw new OperationCanceledException(ex.Message, ex, ct);   // cancelled while the connection broke: that is no failure
        }
        catch
        {
            DeletePartial(tmp);
            throw;
        }
    }

    /// <summary>What is known about the partial file between two attempts of one download.</summary>
    sealed class Part
    {
        public long Done, Total = -1;
        public System.Net.Http.Headers.RangeConditionHeaderValue? Version;   // to go on only with the same file
        public int Percent => Total > 0 ? (int)(Done * 100 / Total) : -1;
    }

    static async Task AttemptAsync(HttpClient http, string url, string tmp, Part part, Action<int> percent, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (part.Done > 0 && part.Version != null)
        {
            request.Headers.Range = new(part.Done, null);
            request.Headers.IfRange = part.Version;   // a changed file is sent whole
        }
        HttpResponseMessage resp;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            limit.CancelAfter(StallTimeout);
            try { resp = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Mark(new IOException("Download failed: the server did not answer.")); }
            catch (HttpRequestException ex) { Mark(ex); throw; }
        }
        using var response = resp;
        var status = (int)resp.StatusCode;
        if (status is 408 or 429 or >= 500)
        {
            var error = Mark(new HttpRequestException($"Response status code does not indicate success: {status} ({resp.ReasonPhrase}).", null, resp.StatusCode));
            if (resp.Headers.RetryAfter?.Delta is { } wait) error.Data["retryAfter"] = wait;
            throw error;
        }
        resp.EnsureSuccessStatusCode();

        var range = resp.Content.Headers.ContentRange;
        var goOn = resp.StatusCode == System.Net.HttpStatusCode.PartialContent;
        if (goOn && (request.Headers.Range == null || range?.From != part.Done || range.Length != part.Total))
        {
            part.Done = 0; part.Version = null;
            throw Mark(new IOException("Download failed: the server sent another part than asked for."));
        }
        if (!goOn)
        {
            part.Done = 0;
            part.Total = resp.Content.Headers.ContentLength ?? -1;
            part.Version = resp.Headers.ETag is { IsWeak: false } tag ? new(tag)
                : resp.Content.Headers.LastModified is { } changed ? new(changed) : null;
        }
        else Log.Info($"Download goes on at {part.Done} bytes");

        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(tmp, goOn ? FileMode.Append : FileMode.Create, FileAccess.Write);
        await CopyAsync(src, dst, part, percent, StallTimeout, ct);
    }

    /// <summary>
    /// Copies the stream to "path.part" and moves it to <paramref name="path"/> only when complete. On any failure, a stall or a
    /// cancel, the partial file is deleted.
    /// </summary>
    public static async Task<long> SaveAsync(Stream src, string path, long total, Action<int>? percent, TimeSpan stallTimeout, CancellationToken ct)
    {
        var tmp = path + ".part";
        try
        {
            var part = new Part { Total = total };
            await using (var dst = File.Create(tmp)) await CopyAsync(src, dst, part, percent, stallTimeout, ct);
            File.Move(tmp, path, true);
            return part.Done;
        }
        catch
        {
            DeletePartial(tmp);
            throw;
        }
    }

    /// <summary>Appends the stream to the partial file. Failures of the source are marked as passing, failures of the disk are not.</summary>
    static async Task CopyAsync(Stream src, Stream dst, Part part, Action<int>? percent, TimeSpan stallTimeout, CancellationToken ct)
    {
        var buf = new byte[1 << 20];
        int last = -2, n;
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            stall.CancelAfter(stallTimeout);
            try { n = await src.ReadAsync(buf, stall.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            { throw Mark(new IOException($"Download stalled: no data for {stallTimeout.TotalSeconds:0} seconds. Please try again.")); }
            catch (Exception ex) when (ex is IOException or HttpRequestException) { Mark(ex); throw; }
            if (n <= 0) break;
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            part.Done += n;
            var pct = part.Percent;
            if (pct != last) { last = pct; percent?.Invoke(pct); }
        }
        if (part.Total > 0 && part.Done != part.Total) throw Mark(new IOException($"Download incomplete: got {part.Done} of {part.Total} bytes. Please try again."));
    }

    static T Mark<T>(T ex) where T : Exception { ex.Data[Passing] = true; return ex; }

    static void DeletePartial(string tmp)
    {
        try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception ex) { Log.Error("Could not delete the partial download " + tmp, ex); }
    }
}
