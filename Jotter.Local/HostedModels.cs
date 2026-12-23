using Whisper.net.Ggml;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>A running helper process, seen from Jotter.</summary>
public interface IHostLink : IDisposable
{
    Stream ToHost { get; }
    Stream FromHost { get; }
    /// <summary>Ends the process. Disposing does the same.</summary>
    void Kill();
}

/// <param name="cpuOnly">The helper must not touch the graphics card.</param>
public delegate IHostLink HostLauncher(bool cpuOnly);

/// <summary>The helper process ended without an answer.</summary>
public sealed class HostDiedException() : InvalidOperationException("The model helper process ended unexpectedly.");

/// <summary>One helper process and the talk with it: started on first use, gone after a crash, a hang or <see cref="Dispose"/>.</summary>
sealed class HostConnection(HostLauncher launch, bool cpuOnly = false) : IDisposable
{
    static readonly TimeSpan CancelLimit = TimeSpan.FromSeconds(15);
    readonly SemaphoreSlim gate = new(1, 1);
    IHostLink? link;

    public async Task<HostMessage> RequestAsync(HostMessage request, byte[]? data, TimeSpan silence, Action<HostMessage> onEvent,
        ModelRepairPrompt? askRepair, ModelDownload download, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var fresh = link == null;
            var host = link ??= launch(cpuOnly);
            try { Send(host, request, data); }
            catch (HostDiedException) when (!fresh)
            {
                // It was gone before this request: not this recording's doing.
                host = link = launch(cpuOnly);
                Send(host, request, data);
            }
            var cancel = new TaskCompletionSource();
            using var registration = ct.Register(() => cancel.TrySetResult());
            var cancelSent = false;
            while (true)
            {
                var read = Task.Run(() => HostFrames.Read(host.FromHost));
                var limit = cancelSent ? CancelLimit : silence;
                using var timer = new CancellationTokenSource();
                var waits = new List<Task> { read, Task.Delay(limit, timer.Token) };
                if (!cancelSent) waits.Add(cancel.Task);
                var first = await Task.WhenAny(waits);
                timer.Cancel();
                if (first == cancel.Task)
                {
                    // Give it the chance to stop by itself and keep the loaded model; the pending read is taken up again.
                    cancelSent = true;
                    try { Send(host, new() { Op = "cancel" }); } catch (HostDiedException) { }
                    first = await Task.WhenAny(read, Task.Delay(CancelLimit));
                }
                if (first != read)
                {
                    Drop();
                    ct.ThrowIfCancellationRequested();
                    throw new TimeoutException($"No answer from the model helper for {limit.TotalSeconds:0} seconds.");
                }
                if (await read is not var (message, _))
                {
                    Drop();
                    ct.ThrowIfCancellationRequested();
                    throw new HostDiedException();
                }
                switch (message.Op)
                {
                    case "log": if (message.Kind == "ERROR") Log.Error("Helper: " + message.Text); else Log.Info("Helper: " + message.Text); break;
                    case "repair":
                        var yes = !ct.IsCancellationRequested && askRepair != null && await askRepair(message.Path!, message.Text!);
                        Send(host, new() { Op = "answer", Flag = yes });
                        break;
                    case "download":
                        try
                        {
                            await download(message.Text!, message.Path!, Enum.Parse<ProgressKind>(message.Kind!), ct);
                            Send(host, new() { Op = "answer", Flag = true });
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            Send(host, new() { Op = "cancel" });   // first, so that the helper does not take this for a failed download
                            Send(host, new() { Op = "answer" });
                        }
                        catch (Exception ex)
                        {
                            Log.Error("Downloading " + message.Text + " failed", ex);
                            Send(host, new() { Op = "answer", Text = ex.Message });
                        }
                        break;
                    case "result":
                        ct.ThrowIfCancellationRequested();
                        return message;
                    case "error":
                        ct.ThrowIfCancellationRequested();
                        if (message.Kind == "cancelled") throw new OperationCanceledException();
                        throw message.Kind == "load" ? new ModelLoadException(message.Text!, new InvalidOperationException(message.Text)) : new InvalidOperationException(message.Text);
                    default: onEvent(message); break;
                }
            }
        }
        finally { gate.Release(); }
    }

    void Send(IHostLink host, HostMessage message, byte[]? data = null)
    {
        try { HostFrames.Write(host.ToHost, message, data); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { Drop(); throw new HostDiedException(); }
    }

    /// <summary>Ends the process; the next request starts a new one.</summary>
    public void Drop() => Interlocked.Exchange(ref link, null)?.Dispose();

    public void Dispose() => Drop();
}

/// <summary>Local Whisper in a helper process. When that dies on the graphics card, the recording is finished on the CPU.</summary>
public sealed class HostedTranscriber(HostLauncher launch, string modelDir, string language, GgmlType type, Action<ProgressInfo>? report = null,
    ModelRepairPrompt? askRepair = null, WhisperDevice device = WhisperDevice.Auto, Action<string, bool>? onGpuFailed = null, GgmlType? cpuModel = null,
    ModelDownload? download = null)
    : ITranscriber, IAsyncDisposable
{
    readonly HostConnection host = new(launch);
    ModelLoadException? setupFailure;
    bool dropAfterRun;

    public bool Loaded { get; private set; }
    public bool UsingGpu { get; private set; }
    public GgmlType ActiveModel { get; private set; } = device == WhisperDevice.Cpu ? cpuModel ?? type : type;
    public bool Failed => setupFailure != null;

    Task Download(string url, string path, ProgressKind kind, CancellationToken ct) =>
        download?.Invoke(url, path, kind, ct) ?? ModelDownloader.EnsureAsync(url, path, kind, report, ct);

    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        if (setupFailure != null) throw setupFailure;
        byte[] bytes;
        if (wav is MemoryStream whole && whole.Position == 0) bytes = whole.ToArray();
        else
        {
            using var buffer = new MemoryStream();
            await wav.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        // The helper has its own, tighter limits; this one is for a helper that says nothing at all any more.
        var silence = TimeSpan.FromSeconds(600 + 15 * bytes.Length / 32000.0);
        var request = new HostMessage
        {
            Op = "transcribe", ModelDir = modelDir, Language = language, Model = type.ToString(), CpuModel = cpuModel?.ToString(), Device = device
        };
        try
        {
            try { return Done(await host.RequestAsync(request, bytes, silence, OnEvent, askRepair, Download, ct)); }
            catch (Exception ex) when (ex is HostDiedException or TimeoutException && device != WhisperDevice.Cpu)
            {
                Loaded = UsingGpu = false;
                // Not reported as "hung": that would be remembered in the settings, and this is about one recording only.
                Log.Error("The speech model helper failed", ex);
                if (device == WhisperDevice.Gpu)
                    throw new InvalidOperationException("The graphics card failed (driver problem or not enough video memory). The recording is kept.", ex);
                onGpuFailed?.Invoke("The graphics card failed (driver problem or not enough video memory). This recording is transcribed on the CPU.", false);
                using var cpu = new HostConnection(launch, cpuOnly: true);
                var result = await cpu.RequestAsync(request with { Device = WhisperDevice.Cpu }, bytes, silence, OnEvent, askRepair, Download, ct);
                ActiveModel = Enum.Parse<GgmlType>(result.Model!);
                return result.Text ?? "";
            }
        }
        catch (ModelLoadException ex) { setupFailure = ex; throw; }
        finally
        {
            // A hung context stays in the helper: ending the process is the only clean way to free its memory.
            if (dropAfterRun) { dropAfterRun = false; host.Drop(); Loaded = UsingGpu = false; }
        }
    }

    string Done(HostMessage result)
    {
        Loaded = true; UsingGpu = result.UsingGpu; ActiveModel = Enum.Parse<GgmlType>(result.Model!);
        return result.Text ?? "";
    }

    void OnEvent(HostMessage m)
    {
        if (m.Op == "gpufailed") { dropAfterRun |= m.Flag; onGpuFailed?.Invoke(m.Text!, m.Flag); }
        else if (m.Op == "progress") report?.Invoke(new ProgressInfo(Enum.Parse<ProgressKind>(m.Kind!), m.Number));
    }

    public ValueTask DisposeAsync() { host.Dispose(); Loaded = UsingGpu = false; return ValueTask.CompletedTask; }
}

/// <summary>The local text model in a helper process. When it dies, one more try without the card, then the simple title.</summary>
public sealed class HostedLlm : IAsyncTitleGenerator, ITranscriptCorrector, IDisposable
{
    // Downloading and loading report progress or finish well within this.
    static readonly TimeSpan Silence = TimeSpan.FromMinutes(15);

    readonly HostLauncher launch;
    readonly HostConnection host;
    readonly string modelDir;
    readonly Action<ProgressInfo>? report;
    readonly ModelRepairPrompt? askRepair;
    readonly HeuristicTitleGenerator fallback = new();
    readonly TextTasks tasks;

    public bool Failed { get; private set; }
    public bool UsesGpu { get; }

    public HostedLlm(HostLauncher launch, string modelDir, Action<ProgressInfo>? report = null, ModelRepairPrompt? askRepair = null, bool useGpu = true)
    {
        this.launch = launch;
        this.modelDir = modelDir;
        this.report = report;
        this.askRepair = askRepair;
        UsesGpu = useGpu;
        host = new(launch);
        tasks = new(AskAsync, fallback);
    }

    async Task<string?> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        if (Failed) return null;
        var request = new HostMessage { Op = "ask", ModelDir = modelDir, System = system, Text = user, Number = maxTokens, Flag = UsesGpu };
        void OnEvent(HostMessage m) { if (m.Op == "progress") report?.Invoke(new ProgressInfo(Enum.Parse<ProgressKind>(m.Kind!), m.Number)); }
        try
        {
            HostMessage result;
            try { result = await host.RequestAsync(request, null, Silence, OnEvent, askRepair, Download, ct); }
            catch (Exception ex) when (ex is HostDiedException or TimeoutException)
            {
                Log.Error("The AI model helper failed, trying once without the graphics card", ex);
                using var cpu = new HostConnection(launch, cpuOnly: true);
                result = await cpu.RequestAsync(request with { Flag = false }, null, Silence, OnEvent, askRepair, Download, ct);
            }
            Failed = result.Flag;
            return result.Text;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Error("Local AI request failed", ex); return null; }
    }

    Task Download(string url, string path, ProgressKind kind, CancellationToken ct) => ModelDownloader.EnsureAsync(url, path, kind, report, ct);

    public string Generate(string transcript) => tasks.Generate(transcript);
    public Task<string> GenerateAsync(string transcript, CancellationToken ct = default) => tasks.GenerateAsync(transcript, ct);
    public Task<string> CorrectAsync(string transcript, CancellationToken ct = default) => tasks.CorrectAsync(transcript, ct);

    public void Dispose() => host.Dispose();
}
