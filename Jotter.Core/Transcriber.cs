using System.Text.RegularExpressions;
using Whisper.net;
using Whisper.net.Ggml;
using Whisper.net.LibraryLoader;

namespace Jotter.Core;

public enum WhisperDevice { Auto, Gpu, Cpu }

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

/// <summary>Local Whisper; uses the graphics card through an <see cref="IGpuBackend"/> and falls back to the CPU automatically. The model is downloaded on first use.</summary>
public sealed class WhisperTranscriber : ITranscriber, IAsyncDisposable
{
    readonly string modelPath;
    readonly GgmlType type;
    readonly string language;
    readonly Action<ProgressInfo>? report;
    readonly ModelRepairPrompt? askRepair;
    readonly WhisperDevice device;
    readonly Action<string>? onGpuFailed;
    readonly IGpuBackend gpuBackend;
    readonly List<WhisperFactory> abandoned = [];   // contexts of timed-out runs stay alive: disposing them while native code still runs could crash
    WhisperFactory? factory;
    bool usingGpu;
    /// <summary>True once the model is loaded and runs on the GPU (the CUDA runtime was really loaded).</summary>
    public bool UsingGpu => usingGpu;
    public bool Loaded => factory != null;

    // Same files as Whisper.net's own downloader, but with progress reporting.
    public const string ModelUrlBase = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    /// <param name="language">Whisper language code such as "de" or "en", or "auto" for detection.</param>
    /// <param name="device">Auto: GPU if possible, CPU if the GPU fails or hangs. Gpu: GPU only. Cpu: CPU only.</param>
    /// <param name="onGpuFailed">Called (with a message) when the GPU run timed out and Jotter switched to the CPU.</param>
    public WhisperTranscriber(string modelDir, string language = "auto", GgmlType type = GgmlType.LargeV3Turbo, Action<ProgressInfo>? report = null,
        ModelRepairPrompt? askRepair = null, WhisperDevice device = WhisperDevice.Auto, Action<string>? onGpuFailed = null,
        IGpuBackend? gpuBackend = null)
    {
        this.report = report;
        this.askRepair = askRepair;
        this.language = language;
        this.type = type;
        this.device = device;
        this.onGpuFailed = onGpuFailed;
        this.gpuBackend = gpuBackend ?? new CudaBackend();
        Directory.CreateDirectory(modelDir);
        modelPath = Path.Combine(modelDir, $"ggml-{type}.bin");
    }

    /// <summary>Smaller than this (about 95% of the real size) means the file is incomplete, e.g. an interrupted download.</summary>
    public static long MinBytes(GgmlType t) => t switch
    {
        GgmlType.LargeV3Turbo => 1_550_000_000, GgmlType.LargeV3 => 2_900_000_000, GgmlType.Medium => 1_400_000_000,
        GgmlType.Small => 440_000_000, GgmlType.Base => 130_000_000, GgmlType.Tiny => 70_000_000, _ => 0
    };

    Task DownloadAsync(CancellationToken ct) =>
        ModelDownloader.EnsureAsync(ModelUrlBase + $"ggml-{Slug(type)}.bin", modelPath, ProgressKind.DownloadingWhisper, report, ct);

    /// <summary>Asks the user to delete the model file; true if it was deleted (the caller then downloads it again).</summary>
    async Task<bool> DeleteIfUserAgreesAsync(string reason)
    {
        if (askRepair == null || !await askRepair(modelPath, reason)) return false;
        try { File.Delete(modelPath); return true; }
        catch (Exception ex) { Log.Error("Could not delete " + modelPath, ex); return false; }
    }

    ModelLoadException? setupFailure;

    /// <summary>True once downloading or loading the model failed: this instance never tries again, so one bad model cannot cause a retry storm.</summary>
    public bool Failed => setupFailure != null;

    /// <summary>
    /// Makes the model ready once. A failure (download, missing CUDA, damaged file) is remembered and thrown again for every later call
    /// without touching the disk, network or GPU again. A new instance (the Retry button) tries again.
    /// </summary>
    async Task EnsureAsync(CancellationToken ct)
    {
        if (factory != null) return;
        if (setupFailure != null) throw setupFailure;
        try { await EnsureCoreAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            setupFailure = ex as ModelLoadException ?? new ModelLoadException(ex.Message, ex);
            throw setupFailure;
        }
    }

    async Task EnsureCoreAsync(CancellationToken ct)
    {
        var min = MinBytes(type);
        if (File.Exists(modelPath) && new FileInfo(modelPath).Length < min)
        {
            var reason = $"The file is incomplete ({SizeOf(modelPath)}, expected at least {min / 1_000_000} MB), probably from an interrupted download.";
            Log.Error($"Whisper model {modelPath}: {reason}");
            if (!await DeleteIfUserAgreesAsync(reason))
                throw new InvalidOperationException($"The Whisper model file is incomplete ({SizeOf(modelPath)}). Delete {modelPath} and start again to download it.");
        }
        await DownloadAsync(ct);

        // Per round: try the preferred device(s). If all fail, ask the user whether the file should be deleted and downloaded
        // again (one retry); nothing is deleted without a yes.
        // The GPU build of Whisper needs a runtime on this PC that is not shipped. Check first, so the user gets the
        // real reason instead of a silent CPU run or a misleading "model damaged" question.
        var tryGpu = device != WhisperDevice.Cpu;
        if (tryGpu)
        {
            if (gpuBackend.FindProblem() is { } msg)
            {
                Log.Info($"{gpuBackend.Name} check: {msg}");
                if (device == WhisperDevice.Gpu) throw new InvalidOperationException("\"Graphics card only\" is selected, but " + msg);
                tryGpu = false;
                onGpuFailed?.Invoke(msg + " Jotter uses the CPU instead.");
            }
            else Log.Info($"{gpuBackend.Name} check passed");
        }
        Exception? first = null;
        for (var round = 0; round < 2; round++)
        {
            report?.Invoke(new ProgressInfo(ProgressKind.LoadingModel));
            foreach (var useGpu in !tryGpu ? new[] { false } : device == WhisperDevice.Gpu ? new[] { true } : new[] { true, false })
            {
                try
                {
                    Load(useGpu);
                    if (useGpu && !usingGpu && device == WhisperDevice.Auto) onGpuFailed?.Invoke($"The {gpuBackend.Name} runtime is not usable on this PC (loaded: {RuntimeOptions.LoadedLibrary}). Jotter uses the CPU instead. Model: {type}.");
                    else if (!useGpu && device == WhisperDevice.Auto) onGpuFailed?.Invoke($"The model could not be loaded on the graphics card (see log). Jotter uses the CPU instead. Model: {type}.");
                    return;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    first ??= ex;
                    Log.Error($"Loading the Whisper model failed (gpu={useGpu})", ex);
                }
            }
            // A native runtime problem (missing DLLs) is not fixed by downloading the model again: do not offer to delete it.
            if (round == 1 || (first != null && ModelErrors.IsNativeLibraryFailure(first))
                || !await DeleteIfUserAgreesAsync($"{first?.Message} ({SizeOf(modelPath)})")) break;
            await DownloadAsync(ct);
        }
        throw new InvalidOperationException(
            $"The Whisper model could not be loaded ({SizeOf(modelPath)} at {modelPath}). Cause: {first?.Message}. " +
            "Details are in the log file; the Visual C++ runtime or a graphics driver problem can also cause this.", first);
    }

    void Load(bool useGpu)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"Loading Whisper model {Path.GetFileName(modelPath)} ({SizeOf(modelPath)}), requested device: {(useGpu ? "GPU" : "CPU")}");
        // Flash attention is switched off explicitly: it is the least tested path on older GPUs.
        factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseGpu = useGpu, UseFlashAttention = false });
        // Whisper.net silently falls back to the CPU library when the GPU runtime cannot be loaded (missing DLLs, old card/driver).
        usingGpu = useGpu && gpuBackend.IsLoadedRuntime(RuntimeOptions.LoadedLibrary?.ToString() ?? "");
        if (useGpu && !usingGpu) Log.Info($"GPU requested but the loaded native runtime is {RuntimeOptions.LoadedLibrary}: running on CPU");
        Log.Info($"Whisper model loaded in {sw.Elapsed.TotalSeconds:0.0} s; native runtime: {RuntimeOptions.LoadedLibrary}; running on {(usingGpu ? "GPU" : "CPU")}");
    }

    static string SizeOf(string path) => File.Exists(path) ? $"{new FileInfo(path).Length / 1_000_000} MB" : "missing";

    public static string FileName(GgmlType t) => $"ggml-{t}.bin";

    public static string Slug(GgmlType t) => t switch
    {
        GgmlType.LargeV3Turbo => "large-v3-turbo",
        GgmlType.LargeV3 => "large-v3",
        GgmlType.Medium => "medium",
        GgmlType.Small => "small",
        GgmlType.Base => "base",
        GgmlType.Tiny => "tiny",
        _ => throw new NotSupportedException($"Model {t} is not supported")
    };

    /// <summary>16 kHz mono 16-bit WAV: 32000 bytes per second (the 44-byte header is ignored).</summary>
    static double Seconds(long wavBytes) => Math.Max(0, wavBytes - 44) / 32000.0;

    /// <summary>
    /// GPU runs get a watchdog (a hanging graphics driver would otherwise block forever): about 60 s plus twice the audio length.
    /// CPU runs get a very generous limit so that even a slow PC finishes, but a real hang still ends with an error.
    /// </summary>
    static TimeSpan Limit(bool gpu, double seconds) => TimeSpan.FromSeconds(gpu ? 60 + 2 * seconds : 300 + 10 * seconds);

    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        await EnsureAsync(ct);
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        using var buffer = new MemoryStream();
        await wav.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var seconds = Seconds(bytes.Length);

        try { return await RunAsync(bytes, seconds, ct); }
        catch (TimeoutException ex) when (usingGpu && device == WhisperDevice.Auto)
        {
            // The GPU did not answer in time: keep that context alive (it is stuck), load the model on the CPU and run again.
            Log.Error($"GPU transcription timed out after {Limit(true, seconds).TotalSeconds:0} s, switching to the CPU", ex);
            abandoned.Add(factory!); factory = null;
            Load(false);
            onGpuFailed?.Invoke($"GPU transcription did not finish in time (graphics driver or GPU problem). Jotter switched to the CPU, which is slower. Model: {type}.");
            return await RunAsync(bytes, seconds, ct);
        }
    }

    async Task<string> RunAsync(byte[] wavBytes, double seconds, CancellationToken ct)
    {
        var f = factory!;
        var gpu = usingGpu;
        var limit = Limit(gpu, seconds);
        Log.Info($"Transcribing {seconds:0.0} s of audio on the {(gpu ? "GPU" : "CPU")} ({type}, language {language}, limit {limit.TotalSeconds:0} s)");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var text = await Watchdog.RunAsync(async token =>
        {
            await using var p = f.CreateBuilder().WithLanguage(language).Build();
            var parts = new List<string>();
            await foreach (var seg in p.ProcessAsync(new MemoryStream(wavBytes), token))
                parts.Add(seg.Tokens is { Length: > 0 } t
                    ? UnclearMarker.Render(t.Select(x => (x.Text ?? "", x.Probability)))
                    : seg.Text);
            return string.Join(' ', parts);
        }, limit, ct);
        Log.Info($"Transcription finished in {sw.Elapsed.TotalSeconds:0.0} s ({text.Length} characters)");
        text = Regex.Replace(text, @"\[[A-Z_ ]+\]|\([A-Za-z ]+\)", " "); // [BLANK_AUDIO], (Musik) ...
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    public ValueTask DisposeAsync() { factory?.Dispose(); return ValueTask.CompletedTask; }   // abandoned contexts are left to process exit
}
