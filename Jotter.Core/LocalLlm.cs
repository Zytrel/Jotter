using System.Text;
using LLama;
using LLama.Common;
using LLama.Sampling;

namespace Jotter.Core;

/// <summary>Fixes transcript passages that Whisper marked as unclear, e.g. ("word"?).</summary>
public interface ITranscriptCorrector { Task<string> CorrectAsync(string transcript, CancellationToken ct = default); }

/// <summary>
/// Small local LLM (GGUF via LLamaSharp, CUDA with CPU fallback). Generates titles and corrects unclear passages.
/// The model is downloaded on first use. Every failure falls back to the plain transcript / heuristic title.
/// </summary>
public sealed class LocalLlm : IAsyncTitleGenerator, ITranscriptCorrector, IDisposable
{
    public const string ModelUrl = "https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf";
    public const string ModelFile = "qwen2.5-3b-instruct-q4_k_m.gguf";

    readonly string modelPath;
    readonly HeuristicTitleGenerator fallback = new();
    readonly SemaphoreSlim gate = new(1, 1);
    LLamaWeights? weights;
    bool failed;

    readonly Action<ProgressInfo>? report;

    public LocalLlm(string modelDir, Action<ProgressInfo>? report = null)
    {
        this.report = report;
        Directory.CreateDirectory(modelDir);
        modelPath = Path.Combine(modelDir, ModelFile);
    }

    async Task<bool> EnsureAsync(CancellationToken ct)
    {
        if (weights != null) return true;
        if (failed) return false;
        try
        {
            await ModelDownloader.EnsureAsync(ModelUrl, modelPath, ProgressKind.DownloadingLlm, report, ct, 1_900_000_000);
            report?.Invoke(new ProgressInfo(ProgressKind.LoadingModel));
            weights = LLamaWeights.LoadFromFile(new ModelParams(modelPath) { ContextSize = 2048, GpuLayerCount = 99 });
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { failed = true; Log.Error("Local AI model unavailable, using fallbacks", ex); return false; }
    }

    /// <summary>Runs one instruction through the chat template and returns the answer text.</summary>
    async Task<string?> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (!await EnsureAsync(ct)) return null;
            var prompt = $"<|im_start|>system\n{system}<|im_end|>\n<|im_start|>user\n{user}<|im_end|>\n<|im_start|>assistant\n";
            var ex = new StatelessExecutor(weights!, new ModelParams(modelPath) { ContextSize = 2048, GpuLayerCount = 99 });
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

    TextTasks Tasks => tasks ??= new TextTasks(AskAsync, fallback);
    TextTasks? tasks;

    public string Generate(string transcript) => Tasks.Generate(transcript);
    public Task<string> GenerateAsync(string transcript, CancellationToken ct = default) => Tasks.GenerateAsync(transcript, ct);
    public Task<string> CorrectAsync(string transcript, CancellationToken ct = default) => Tasks.CorrectAsync(transcript, ct);

    public void Dispose() { weights?.Dispose(); gate.Dispose(); }
}
