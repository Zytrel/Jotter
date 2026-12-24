using System.Text;
using LLama;
using LLama.Common;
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
    public bool OnGpu => weights != null && loadedLayers > 0 && LLama.Native.NativeApi.llama_supports_gpu_offload();

    public LocalLlm(string modelDir, Action<ProgressInfo>? report = null, ModelRepairPrompt? askRepair = null, IGpuBackend? gpuBackend = null, bool useGpu = true, ModelDownload? download = null)
    {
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
                    if (gpuLayers > 0 && !gpuBackend.HasRoom(MinBytes / 1_000_000 + 700)) loadedLayers = 0;
                    else loadedLayers = gpuLayers;
                    weights = LLamaWeights.LoadFromFile(new ModelParams(modelPath) { ContextSize = 2048, GpuLayerCount = loadedLayers });
                    Log.Info($"AI model loaded (GPU layers requested: {loadedLayers}; the GPU build uses the graphics card when it can)");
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

    /// <summary>Loads the model ahead of the first question. False when it cannot be loaded (<see cref="Failed"/>).</summary>
    public async Task<bool> LoadAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try { return await EnsureAsync(ct); }
        finally { gate.Release(); }
    }

    /// <summary>Runs one instruction through the chat template and returns the answer text.</summary>
    public async Task<string?> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!await EnsureAsync(ct)) return null;
            var prompt = $"<|im_start|>system\n{system}<|im_end|>\n<|im_start|>user\n{user}<|im_end|>\n<|im_start|>assistant\n";
            var ex = new StatelessExecutor(weights!, new ModelParams(modelPath) { ContextSize = 2048, GpuLayerCount = loadedLayers });
            var inf = new InferenceParams
            {
                MaxTokens = maxTokens,
                AntiPrompts = ["<|im_end|>"],
                SamplingPipeline = new DefaultSamplingPipeline { Temperature = 0.2f }
            };
            var sb = new StringBuilder();
            await foreach (var t in ex.InferAsync(prompt, inf, ct)) sb.Append(t);
            return sb.ToString().Replace("<|im_end|>", "").Trim();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Log.Error("Local AI request failed", ex); return null; }
        finally { gate.Release(); }
    }

    TextTasks Tasks => tasks ??= new TextTasks(AskAsync, fallback, wordByWord: true);
    TextTasks? tasks;

    public string Generate(string transcript) => Tasks.Generate(transcript);
    public Task<string> GenerateAsync(string transcript, CancellationToken ct = default) => Tasks.GenerateAsync(transcript, ct);
    public Task<string> CorrectAsync(string transcript, CancellationToken ct = default) => Tasks.CorrectAsync(transcript, ct);

    public void Dispose() { weights?.Dispose(); gate.Dispose(); }
}
