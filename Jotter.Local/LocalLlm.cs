using System.Text;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// Small local LLM (GGUF via LLamaSharp, graphics card with CPU fallback). Generates titles and corrects unclear passages.
/// The model is downloaded on first use. Every failure falls back to the plain transcript / heuristic title.
/// </summary>
public sealed class LocalLlm : IAsyncTitleGenerator, ITranscriptCorrector, IDisposable
{
    public const string ModelUrl = "https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf";
    const long MinBytes = 1_900_000_000;
    public const string ModelFile = "qwen2.5-3b-instruct-q4_k_m.gguf";

    readonly string modelPath;
    readonly HeuristicTitleGenerator fallback = new();
    readonly SemaphoreSlim gate = new(1, 1);
    LLamaWeights? weights;
    bool failed;

    /// <summary>True once the model could not be loaded: this instance uses the fallbacks from then on, a new one tries again.</summary>
    public bool Failed => failed;

    readonly Action<ProgressInfo>? report;
    readonly ModelRepairPrompt? askRepair;
    readonly ModelDownload download;
    readonly IGpuBackend gpuBackend;

    readonly int gpuLayers;
    int loadedLayers;   // 0 also when the card was too full at loading time
    /// <summary>False: the model was asked to stay on the CPU, because the card is needed for the speech model.</summary>
    public bool UsesGpu => gpuLayers > 0;
    /// <summary>
    /// The loaded model was given to the graphics card: false before loading, when the card was too full, and when the loaded
    /// native library is the CPU one (it is the fallback when the graphics card runtime cannot be loaded).
    /// </summary>
    public bool OnGpu => weights != null && loadedLayers > 0 && NativeApi.llama_supports_gpu_offload();

    readonly bool gpuOnly;
    /// <summary>
    /// With "graphics card only": the model is not loaded, because the card has too little free memory right now. Not
    /// remembered as a failure: the next request looks again.
    /// </summary>
    public bool NoRoom { get; private set; }

    /// <param name="gpuOnly">Never on the CPU: without room on the card (or without the card runtime) there is no answer.</param>
    public LocalLlm(string modelDir, Action<ProgressInfo>? report = null, ModelRepairPrompt? askRepair = null, IGpuBackend? gpuBackend = null, bool useGpu = true, ModelDownload? download = null,
        bool gpuOnly = false)
    {
        this.gpuOnly = gpuOnly && useGpu;
        this.report = report;
        this.askRepair = askRepair;
        this.download = download ?? ((url, path, kind, ct) => ModelDownloader.EnsureAsync(url, path, kind, report, ct));
        gpuLayers = useGpu ? 99 : 0;
        this.gpuBackend = gpuBackend ?? new VulkanBackend();
        Directory.CreateDirectory(modelDir);
        modelPath = Path.Combine(modelDir, ModelFile);
    }

    /// <summary>True if the file was deleted with the user's agreement (it is then downloaded again).</summary>
    async Task<bool> DeleteIfUserAgreesAsync(string reason)
    {
        if (askRepair == null || !File.Exists(modelPath) || !await askRepair(modelPath, reason)) return false;
        try { File.Delete(modelPath); return true; }
        catch (Exception ex) { Log.Error("Could not delete " + modelPath, ex); return false; }
    }

    async Task<bool> EnsureAsync(CancellationToken ct)
    {
        if (weights != null) return true;
        if (failed) return false;
        try
        {
            if (File.Exists(modelPath) && new FileInfo(modelPath).Length < MinBytes
                && !await DeleteIfUserAgreesAsync($"The file is incomplete ({new FileInfo(modelPath).Length / 1_000_000} MB), probably from an interrupted download."))
                throw new InvalidOperationException("The AI model file is incomplete.");

            for (var round = 0; ; round++)
            {
                await download(ModelUrl, modelPath, ProgressKind.DownloadingLlm, ct);
                report?.Invoke(new ProgressInfo(ProgressKind.LoadingLlm));
                try
                {
                    gpuBackend.PrepareTextModel();   // must run before anything touches LLama.Native (ModelParams does)
                    NoRoom = false;
                    if (gpuLayers > 0 && !gpuBackend.HasRoom(MinBytes / 1_000_000 + 700))
                    {
                        if (gpuOnly)
                        {
                            Log.Info("\"Graphics card only\" is selected and the card is full: the AI model is not loaded (simple titles, no corrections)");
                            NoRoom = true;
                            return false;
                        }
                        loadedLayers = 0;
                    }
                    else loadedLayers = gpuLayers;
                    weights = LLamaWeights.LoadFromFile(new ModelParams(modelPath) { ContextSize = ContextTokens, GpuLayerCount = loadedLayers });
                    Log.Info($"AI model loaded (GPU layers requested: {loadedLayers}; the GPU build uses the graphics card when it can)");
                    if (gpuOnly && !OnGpu)
                    {
                        // The card runtime could not be loaded and the CPU library stood in: that is not what was asked for.
                        weights.Dispose(); weights = null; failed = true;
                        Log.Error("\"Graphics card only\" is selected, but the AI model cannot use the card on this PC (simple titles, no corrections)");
                        return false;
                    }
                    return true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException && round == 0)
                {
                    Log.Error("Loading the AI model failed", ex);
                    if (ModelErrors.IsNativeLibraryFailure(ex))
                    {
                        // Not the file's fault (the GPU build needs its runtime): never offer to delete and re-download it.
                        if (gpuBackend.FindProblem() is { } problem) Log.Info($"{gpuBackend.Name} check for the AI model: {problem}");
                        throw;
                    }
                    if (!await DeleteIfUserAgreesAsync(ex.Message)) throw;
                }
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { failed = true; Log.Error("Local AI model unavailable, using fallbacks", ex); return false; }
    }

    /// <summary>
    /// Loads the model ahead of the first question, and has it read the instructions of the question to come, if given.
    /// False when it cannot be loaded (<see cref="Failed"/>).
    /// </summary>
    public async Task<bool> LoadAsync(CancellationToken ct, string? system = null)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!await EnsureAsync(ct)) return false;
            if (system != null)
            {
                // Only a head start: the question reads them itself when this did not work.
                try { await Task.Run(() => Begin(system, new LLamaBatch(), 0, ct), ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.Error("Reading the instructions ahead failed", ex); }
            }
            return true;
        }
        finally { gate.Release(); }
    }

    /// <summary>Runs one instruction through the chat template and returns the answer text.</summary>
    public async Task<string?> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!await EnsureAsync(ct)) return null;
            return await Task.Run(() => Infer(system, user, maxTokens, ct), ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Error("Local AI request failed", ex); return null; }
        finally { gate.Release(); }
    }

    // One context for all requests, and what the model has read stays in it. The instructions (with their examples) are the
    // same for every title and for every correction, and reading them is most of the time a short note takes on a CPU: they
    // are read once per kind of request and kept (Instructions), and a request only has its own text read.
    LLamaContext? context;
    readonly List<LLamaToken> read = [];   // the tokens the context holds, in order
    readonly Dictionary<string, Instructions> known = [];
    bool keepStates = true;                // off after a state could not be saved or put back: then they are read again each time
    static readonly LLamaSeqId Sequence = LLamaSeqId.Zero;

    /// <summary>The instructions of one kind of request as the model reads them, and the model's memory after reading them.</summary>
    sealed record Instructions(LLamaToken[] Tokens) { public LLamaContext.SequenceState? State; }

    /// <summary>How many tokens of the last request were not read again, for the log and the tests.</summary>
    public int LastReused { get; private set; }

    string Infer(string system, string user, int maxTokens, CancellationToken ct)
    {
        var head = Head(system).Tokens;
        LLamaToken[] tokens = [.. head, .. context!.Tokenize($"{user}{EndOfTurn}\n<|im_start|>assistant\n", addBos: false, special: true)];
        if (tokens.Length >= ContextTokens) throw new InvalidOperationException($"The request is too long for the AI model ({tokens.Length} tokens).");
        try
        {
            var batch = new LLamaBatch();
            var same = 0;
            while (same < read.Count && same < tokens.Length - 1 && read[same] == tokens[same]) same++;
            if (same < head.Length) same = Begin(system, batch, same, ct);   // other instructions than last time
            else LastReused = same;
            Forget(same);
            Read(batch, tokens, same, logitsLast: true, ct);

            using var sampling = new DefaultSamplingPipeline { Temperature = 0.2f };
            var decoder = new StreamingTokenDecoder(context);
            var vocab = context.Vocab;
            var answer = new StringBuilder();
            for (var made = 0; made < maxTokens && read.Count < ContextTokens; made++)
            {
                ct.ThrowIfCancellationRequested();
                var token = sampling.Sample(context.NativeHandle, batch.TokenCount - 1);
                if (token.IsEndOfGeneration(vocab)) break;
                decoder.Add(token);
                answer.Append(decoder.Read());
                if (answer.ToString().Contains(EndOfTurn)) break;
                batch.Clear();
                batch.Add(token, read.Count, Sequence, true);
                Decode(batch);
                read.Add(token);
            }
            return answer.ToString().Replace(EndOfTurn, "").Trim();
        }
        catch
        {
            // Whatever went wrong, the context may hold something else than the list says: start from nothing next time.
            try { context.NativeHandle.MemoryClear(true); } catch { }
            read.Clear();
            throw;
        }
    }

    Instructions Head(string system)
    {
        context ??= weights!.CreateContext(new ModelParams(modelPath) { ContextSize = ContextTokens, GpuLayerCount = loadedLayers });
        if (!known.TryGetValue(system, out var start))
            known[system] = start = new(context.Tokenize($"<|im_start|>system\n{system}{EndOfTurn}\n<|im_start|>user\n", special: true));
        return start;
    }

    /// <summary>
    /// Leaves the context holding exactly these instructions: from the kept memory, or by reading them (from the first
    /// <paramref name="same"/> tokens on, which the context already holds). Returns their length.
    /// </summary>
    int Begin(string system, LLamaBatch batch, int same, CancellationToken ct)
    {
        var start = Head(system);
        if (Restore(start)) LastReused = start.Tokens.Length;
        else
        {
            LastReused = same = Math.Min(same, read.Count);   // a failed restore leaves the context empty
            Forget(same);
            try { Read(batch, start.Tokens, same, logitsLast: false, ct); }
            catch
            {
                try { context!.NativeHandle.MemoryClear(true); } catch { }
                read.Clear();
                throw;
            }
            Save(start);
        }
        return start.Tokens.Length;
    }

    /// <summary>Drops what the context holds after the first <paramref name="keep"/> tokens.</summary>
    void Forget(int keep)
    {
        if (keep >= read.Count) return;
        context!.NativeHandle.MemorySequenceRemove(Sequence, keep, -1);
        read.RemoveRange(keep, read.Count - keep);
    }

    /// <summary>Has the model read <paramref name="tokens"/> from <paramref name="from"/> on, which is where the context ends.</summary>
    void Read(LLamaBatch batch, LLamaToken[] tokens, int from, bool logitsLast, CancellationToken ct)
    {
        var size = (int)context!.BatchSize;
        for (var at = from; at < tokens.Length; at += size)
        {
            ct.ThrowIfCancellationRequested();
            var part = tokens.AsSpan(at, Math.Min(size, tokens.Length - at));
            batch.Clear();
            batch.AddRange(part, at, Sequence, logitsLast && at + part.Length == tokens.Length);
            Decode(batch);
            read.AddRange(part);
        }
    }

    void Save(Instructions start)
    {
        if (!keepStates) return;
        try { start.State = context!.GetState(Sequence); }
        catch (Exception ex) { keepStates = false; Log.Error("The AI model's memory could not be saved; instructions are read again each time", ex); }
    }

    /// <summary>Puts the memory after these instructions back into the emptied context. False: they have to be read.</summary>
    bool Restore(Instructions start)
    {
        if (!keepStates || start.State == null) return false;
        Forget(0);
        try
        {
            context!.LoadState(start.State, Sequence);
            read.AddRange(start.Tokens);
            return true;
        }
        catch (Exception ex)
        {
            keepStates = false;
            Log.Error("The AI model's memory could not be put back; instructions are read again each time", ex);
            context!.NativeHandle.MemoryClear(true);
            read.Clear();
            return false;
        }
    }

    void Decode(LLamaBatch batch)
    {
        var result = context!.Decode(batch);
        if (result != DecodeResult.Ok) throw new InvalidOperationException($"The AI model could not read the request ({result}).");
    }

    const int ContextTokens = 2048;
    const string EndOfTurn = "<|im_end|>";

    TextTasks Tasks => tasks ??= new TextTasks(AskAsync, fallback, wordByWord: true);
    TextTasks? tasks;

    public string Generate(string transcript) => Tasks.Generate(transcript);
    public Task<string> GenerateAsync(string transcript, CancellationToken ct = default) => Tasks.GenerateAsync(transcript, ct);
    public Task<string> CorrectAsync(string transcript, CancellationToken ct = default) => Tasks.CorrectAsync(transcript, ct);

    public void Dispose()
    {
        foreach (var start in known.Values) start.State?.Dispose();
        context?.Dispose(); weights?.Dispose(); gate.Dispose();
    }
}
