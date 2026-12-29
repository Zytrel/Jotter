using Whisper.net;
using Whisper.net.LibraryLoader;

using Jotter.Core;

namespace Jotter.Local;

public enum WhisperDevice { Auto, Gpu, Cpu }

/// <summary>Local Whisper; uses the graphics card through an <see cref="IGpuBackend"/> and falls back to the CPU automatically. The model is downloaded on first use.</summary>
public sealed class WhisperTranscriber : ITranscriber, IAsyncDisposable
{
    readonly string modelDir;
    readonly SpeechModel preferred;
    readonly SpeechModel? cpuModel;   // smaller model for CPU runs; null: the same model everywhere
    SpeechModel type;                 // the model in use
    string modelPath = "";
    readonly string language;
    readonly Action<ProgressInfo>? report;
    readonly ModelRepairPrompt? askRepair;
    readonly ModelDownload download;
    readonly WhisperDevice device;
    readonly Action<string, bool>? onGpuFailed;
    readonly IGpuBackend gpuBackend;
    readonly Action<string, bool>? onText;
    readonly List<WhisperFactory> abandoned = [];   // contexts of timed-out runs stay alive: disposing them while native code still runs could crash
    WhisperFactory? factory;
    bool usingGpu;
    /// <summary>True once the model is loaded and runs on the GPU (the Vulkan runtime was really loaded).</summary>
    public bool UsingGpu => usingGpu;
    public bool Loaded => factory != null;
    /// <summary>The model that is loaded (or will be tried first): the CPU one after a fallback.</summary>
    public SpeechModel ActiveModel => type;
    /// <summary>The words of the last transcript with their times.</summary>
    public IReadOnlyList<TimedWord> Words { get; private set; } = [];

    // Same files as Whisper.net's own downloader, but with progress reporting.
    const string ModelUrlBase = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";
    // A fixed version: the file format has to fit the Parakeet engine that ships with Jotter.
    const string ParakeetUrl = "https://huggingface.co/ggml-org/parakeet-GGUF/resolve/35156454d1a39de06863303dd209fd2bed6ee079/ggml-parakeet-tdt-0.6b-v3-q8_0.bin";

    public static string UrlOf(SpeechModel t) => IsParakeet(t) ? ParakeetUrl : ModelUrlBase + $"ggml-{Slug(t)}.bin";

    /// <summary>NVIDIA's Parakeet instead of Whisper: another engine, which finds the language by itself.</summary>
    public static bool IsParakeet(SpeechModel t) => t == SpeechModel.ParakeetV3;

    /// <param name="language">Whisper language code such as "de" or "en", or "auto" for detection.</param>
    /// <param name="device">Auto: GPU if possible, CPU if the GPU fails or hangs. Gpu: GPU only. Cpu: CPU only.</param>
    /// <param name="onGpuFailed">Called in "Auto" when Jotter uses the CPU instead, with a message; true if the graphics card hung.</param>
    /// <param name="cpuModel">Model for CPU runs when <paramref name="type"/> is too big for the CPU.</param>
    /// <param name="onText">Called with every piece of the transcript as soon as it is heard, on a worker thread. True for the first piece of a
    /// run: a recording can be heard a second time (on the CPU, after the card failed), and what came before does not count then.</param>
    public WhisperTranscriber(string modelDir, string language = "auto", SpeechModel type = SpeechModel.LargeV3Turbo, Action<ProgressInfo>? report = null,
        ModelRepairPrompt? askRepair = null, WhisperDevice device = WhisperDevice.Auto, Action<string, bool>? onGpuFailed = null,
        IGpuBackend? gpuBackend = null, SpeechModel? cpuModel = null, ModelDownload? download = null, Action<string, bool>? onText = null)
    {
        this.report = report;
        this.askRepair = askRepair;
        this.download = download ?? ((url, path, kind, ct) => ModelDownloader.EnsureAsync(url, path, kind, report, ct));
        this.language = language;
        this.onText = onText;
        preferred = type;
        this.cpuModel = cpuModel;
        this.modelDir = modelDir;
        this.device = device;
        this.onGpuFailed = onGpuFailed;
        this.gpuBackend = gpuBackend ?? new VulkanBackend();
        Directory.CreateDirectory(modelDir);
        Use(type);
    }

    void Use(SpeechModel t) { type = t; modelPath = Path.Combine(modelDir, FileName(t)); }

    /// <summary>Smaller than this (about 95% of the real size) means the file is incomplete, e.g. an interrupted download.</summary>
    public static long MinBytes(SpeechModel t) => t switch
    {
        SpeechModel.LargeV3Turbo => 1_550_000_000, SpeechModel.LargeV3 => 2_900_000_000, SpeechModel.Medium => 1_400_000_000,
        SpeechModel.Small => 440_000_000, SpeechModel.Base => 130_000_000, SpeechModel.Tiny => 70_000_000,
        SpeechModel.ParakeetV3 => 635_000_000, _ => 0
    };

    Task DownloadAsync(CancellationToken ct) =>
        download(UrlOf(type), modelPath, ProgressKind.DownloadingWhisper, ct);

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
    /// Makes the model ready once. A failure (download, missing runtime, damaged file) is remembered and thrown again for every later call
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

    /// <summary>Makes sure the file of the model in use is there and complete, downloading it if needed.</summary>
    async Task FetchAsync(CancellationToken ct)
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
    }

    bool HasComplete(SpeechModel t) => IsComplete(modelDir, t);

    /// <summary>The model file is there and not cut off.</summary>
    public static bool IsComplete(string modelDir, SpeechModel t)
    {
        var file = new FileInfo(Path.Combine(modelDir, FileName(t)));
        return file.Exists && file.Length >= MinBytes(t);
    }

    /// <summary>Switches to the model for that device and fetches it if it is not the one already fetched.</summary>
    async Task SelectAsync(bool useGpu, CancellationToken ct)
    {
        var wanted = useGpu || cpuModel == null ? preferred : cpuModel.Value;
        if (wanted == type) return;
        Use(wanted);
        await FetchAsync(ct);
    }

    async Task EnsureCoreAsync(CancellationToken ct)
    {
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
                onGpuFailed?.Invoke(msg + " Jotter uses the CPU instead.", false);
            }
            else Log.Info($"{gpuBackend.Name} check passed");
            if (tryGpu && !gpuBackend.HasRoom(WhisperModels.NeededMb(preferred)))
            {
                const string full = "the graphics card does not have enough free memory.";
                if (device == WhisperDevice.Gpu) throw new InvalidOperationException("\"Graphics card only\" is selected, but " + full);
                tryGpu = false;
                onGpuFailed?.Invoke("Jotter uses the CPU: " + full, false);
            }
        }

        Use(tryGpu || cpuModel == null ? preferred : cpuModel.Value);
        try { await FetchAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException && cpuModel is { } small && type != small && HasComplete(small))
        {
            // E.g. offline, which is when the local model stands in for the online service: use what is already there.
            Log.Error($"Whisper model {type} is not available, using {small}", ex);
            Use(small);
        }

        // Per round: try the preferred device(s). If all fail, ask the user whether the file should be deleted and downloaded
        // again (one retry); nothing is deleted without a yes.
        var fetched = type;
        Exception? first = null;
        for (var round = 0; round < 2; round++)
        {
            report?.Invoke(new ProgressInfo(ProgressKind.LoadingModel));
            foreach (var useGpu in !tryGpu ? new[] { false } : device == WhisperDevice.Gpu ? new[] { true } : new[] { true, false })
            {
                try
                {
                    if (useGpu) Use(fetched); else await SelectAsync(false, ct);
                    Load(useGpu);
                    if (useGpu && !usingGpu && device == WhisperDevice.Auto)
                    {
                        var wasType = type;
                        onGpuFailed?.Invoke($"The {gpuBackend.Name} runtime is not usable on this PC (loaded: {LoadedRuntime}). Jotter uses the CPU instead. Model: {cpuModel ?? type}.", false);
                        if (cpuModel is { } small && small != wasType) { factory!.Dispose(); factory = null; await SelectAsync(false, ct); Load(false); }
                    }
                    else if (!useGpu && tryGpu && device == WhisperDevice.Auto) onGpuFailed?.Invoke($"The model could not be loaded on the graphics card (see log). Jotter uses the CPU instead. Model: {type}.", false);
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
            fetched = type;
        }
        throw new InvalidOperationException(
            $"The Whisper model could not be loaded ({SizeOf(modelPath)} at {modelPath}). Cause: {first?.Message}. " +
            "Details are in the log file; the Visual C++ runtime or a graphics driver problem can also cause this.", first);
    }

    /// <summary>Video memory one run takes on top of the loaded model.</summary>
    static long RunMb(SpeechModel t) => t == SpeechModel.LargeV3 ? 800 : 600;

    void Load(bool useGpu)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"Loading Whisper model {Path.GetFileName(modelPath)} ({SizeOf(modelPath)}), requested device: {(useGpu ? "GPU" : "CPU")}");
        if (!IsParakeet(type)) WhisperVulkan.Prepare();
        // Flash attention is switched off explicitly: it is the least tested path on older GPUs (Parakeet has no such option).
        factory = WhisperFactory.FromPath(modelPath, IsParakeet(type)
            ? new WhisperFactoryOptions { UseGpu = useGpu, ModelFamily = WhisperModelFamily.Parakeet }
            : new WhisperFactoryOptions { UseGpu = useGpu, UseFlashAttention = false });
        // Whisper.net silently falls back to the CPU library when the GPU runtime cannot be loaded (missing DLLs, old card/driver).
        usingGpu = useGpu && gpuBackend.IsLoadedRuntime(LoadedRuntime);
        if (useGpu && !usingGpu) Log.Info($"GPU requested but the loaded native runtime is {LoadedRuntime}: running on CPU");
        Log.Info($"Whisper model loaded in {sw.Elapsed.TotalSeconds:0.0} s; native runtime: {LoadedRuntime}; running on {(usingGpu ? "GPU" : "CPU")}");
    }

    /// <summary>The native library the engine of the model in use has loaded.</summary>
    string LoadedRuntime => (IsParakeet(type) ? RuntimeOptions.LoadedParakeetLibrary : RuntimeOptions.LoadedLibrary)?.ToString() ?? "";

    static string SizeOf(string path) => File.Exists(path) ? $"{new FileInfo(path).Length / 1_000_000} MB" : "missing";

    public static string FileName(SpeechModel t) => $"ggml-{t}.bin";

    public static string Slug(SpeechModel t) => t switch
    {
        SpeechModel.LargeV3Turbo => "large-v3-turbo",
        SpeechModel.LargeV3 => "large-v3",
        SpeechModel.Medium => "medium",
        SpeechModel.Small => "small",
        SpeechModel.Base => "base",
        SpeechModel.Tiny => "tiny",
        SpeechModel.ParakeetV3 => "parakeet-v3",
        _ => throw new NotSupportedException($"Model {t} is not supported")
    };

    /// <summary>16 kHz mono 16-bit WAV: 32000 bytes per second (the 44-byte header is ignored).</summary>
    public static double Seconds(long wavBytes) => Math.Max(0, wavBytes - 44) / 32000.0;

    /// <summary>
    /// GPU runs get a watchdog (a hanging graphics driver would otherwise block forever): about 60 s plus twice the audio length.
    /// CPU runs get a very generous limit so that even a slow PC finishes, but a real hang still ends with an error: ten times
    /// the audio length for the models up to "small" (measured: 1 to 1.5 times on a 4-core CPU), thirty times for the bigger
    /// ones (measured: 5 to 11 times, so ten was not enough for a long recording on a slower PC).
    /// </summary>
    public static TimeSpan Limit(bool gpu, double seconds, SpeechModel model) =>
        TimeSpan.FromSeconds(gpu ? 60 + 2 * seconds : 300 + (model is SpeechModel.Tiny or SpeechModel.Base or SpeechModel.Small or SpeechModel.ParakeetV3 ? 10 : 30) * seconds);

    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        await EnsureAsync(ct);
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        byte[] bytes;
        if (wav is MemoryStream whole && whole.Position == 0) bytes = whole.ToArray();   // the usual case: no second growing buffer
        else
        {
            using var buffer = new MemoryStream();
            await wav.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        var seconds = Seconds(bytes.Length);

        // Another program may have filled the card since the model was loaded.
        if (usingGpu && device == WhisperDevice.Auto && !gpuBackend.HasRoom(RunMb(type)))
        {
            factory!.Dispose(); factory = null; usingGpu = false;
            await SelectAsync(false, ct);
            Load(false);
            onGpuFailed?.Invoke("Jotter uses the CPU: the graphics card does not have enough free memory.", false);
        }

        try
        {
            var onCard = usingGpu;
            var text = await RunAsync(bytes, seconds, ct);
            // A card short of memory can return nothing, without any error: the recording would count as silent.
            return onCard ? await CardSilence.ConfirmAsync(text, () => CheckOnCpuAsync(bytes, seconds, ct), DropCard) : text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && usingGpu && device == WhisperDevice.Auto)
        {
            var hung = ex is TimeoutException;
            Log.Error(hung ? $"GPU transcription timed out after {Limit(true, seconds, type).TotalSeconds:0} s, switching to the CPU" : "GPU transcription failed, switching to the CPU", ex);
            // A hung context stays alive (native code still runs in it); a failed one has returned, so its memory is freed.
            if (hung) abandoned.Add(factory!); else factory!.Dispose();
            factory = null;
            usingGpu = false;
            await SelectAsync(false, ct);
            Load(false);
            onGpuFailed?.Invoke($"GPU transcription {(hung ? "did not finish in time" : "failed")} (graphics driver or GPU problem). Jotter switched to the CPU, which is slower. Model: {type}.", hung);
            return await RunAsync(bytes, seconds, ct);
        }
    }


    /// <summary>The CPU heard words where the card heard none: the card is not to be trusted any more.</summary>
    void DropCard()
    {
        if (device == WhisperDevice.Gpu)
            throw new InvalidOperationException("The graphics card returned nothing for a recording with speech. The recording is kept.");
        factory?.Dispose(); factory = null; usingGpu = false;
        Use(cpuModel ?? preferred);
        Load(false);
        onGpuFailed?.Invoke("The graphics card returned nothing for a recording with speech. Jotter switched to the CPU.", false);
    }

    /// <summary>Listens again on the CPU; the card's model is set aside and comes back afterwards.</summary>
    async Task<string> CheckOnCpuAsync(byte[] bytes, double seconds, CancellationToken ct)
    {
        Log.Info("The graphics card found no speech, checking on the CPU");
        var (card, cardModel) = (factory!, type);
        factory = null; usingGpu = false;
        try
        {
            await SelectAsync(false, ct);
            Load(false);
            return await RunAsync(bytes, seconds, ct);
        }
        catch (TimeoutException ex) { throw new InvalidOperationException("The check on the CPU did not finish in time.", ex); }   // not a hung card
        finally
        {
            factory?.Dispose(); factory = card; usingGpu = true; Use(cardModel);
        }
    }

    async Task<string> RunAsync(byte[] wavBytes, double seconds, CancellationToken ct)
    {
        var f = factory!;
        var gpu = usingGpu;
        var limit = Limit(gpu, seconds, type);
        Log.Info($"Transcribing {seconds:0.0} s of audio on the {(gpu ? "GPU" : "CPU")} ({type}, language {language}, limit {limit.TotalSeconds:0} s)");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        (var text, Words) = await Watchdog.RunAsync(async token =>
        {
            var parakeet = IsParakeet(type);
            var builder = f.CreateBuilder();
            await using var p = (parakeet ? builder : builder.WithLanguage(language).WithTokenTimestamps()).Build();   // Parakeet refuses both, and gives the times anyway
            var parts = new List<string>();
            var words = new List<TimedWord>();
            var start = parakeet ? ParakeetInput.StartMs(wavBytes) : 0;   // where the piece begins in the recording
            foreach (var piece in parakeet ? ParakeetInput.Pieces(wavBytes) : [wavBytes])
            {
                await foreach (var seg in p.ProcessAsync(new MemoryStream(piece), token))
                {
                    words.AddRange(TimedWord.Join((seg.Tokens ?? []).Where(x => x.Text != null && !UnclearMarker.IsSpecial(x.Text)).Select(x => (x.Text!, x.Start / 100.0)), start));
                    parts.Add(seg.Tokens is not { Length: > 0 } t ? seg.Text
                        : parakeet ? ParakeetInput.Render(t.Select(x => (x.Text ?? "", x.Probability)), language)
                        : UnclearMarker.Render(t.Select(x => (x.Text ?? "", x.Probability)), seg.Language));
                    if (!token.IsCancellationRequested) onText?.Invoke(parts[^1], parts.Count == 1);   // a run given up after a hang may still wake up
                }
                start += (int)(Seconds(piece.Length) * 1000);
            }
            return (string.Join(' ', parts), (IReadOnlyList<TimedWord>)words);
        }, limit, ct);
        Log.Info($"Transcription finished in {sw.Elapsed.TotalSeconds:0.0} s ({text.Length} characters)");
        var kept = Annotations.Strip(text);   // [BLANK_AUDIO], [Musik], (Lachen) ...
        if (kept.Length < text.Trim().Length) Log.Info($"Removed sound annotations; heard: {Shorten(text.Trim())}; kept: {Shorten(kept)}");
        return kept;
    }

    static string Shorten(string s) => s.Length <= 120 ? $"\"{s}\"" : $"\"{s[..120]}…\"";

    public ValueTask DisposeAsync() { factory?.Dispose(); return ValueTask.CompletedTask; }   // abandoned contexts are left to process exit
}
