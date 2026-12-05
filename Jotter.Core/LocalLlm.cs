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

    public LocalLlm(string modelDir)
    {
        Directory.CreateDirectory(modelDir);
        modelPath = Path.Combine(modelDir, ModelFile);
    }

    async Task<bool> EnsureAsync(CancellationToken ct)
    {
        if (weights != null) return true;
        if (failed) return false;
        try
        {
            if (!File.Exists(modelPath))
            {
                using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
                var tmp = modelPath + ".part";
                await using (var s = await http.GetStreamAsync(ModelUrl, ct))
                await using (var f = File.Create(tmp))
                    await s.CopyToAsync(f, ct);
                File.Move(tmp, modelPath, true);
            }
            weights = LLamaWeights.LoadFromFile(new ModelParams(modelPath) { ContextSize = 2048, GpuLayerCount = 99 });
            return true;
        }
        catch (OperationCanceledException) { throw; }
        catch { failed = true; return false; }   // no model / no runtime: use the fallbacks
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
        catch { return null; }
        finally { gate.Release(); }
    }

    public string Generate(string transcript) => GenerateAsync(transcript).GetAwaiter().GetResult();

    public async Task<string> GenerateAsync(string transcript, CancellationToken ct = default)
    {
        var text = transcript.Length > 3000 ? transcript[..3000] : transcript;
        var answer = await AskAsync(
            "You write short titles for voice notes. Answer with the title only: 3 to 7 words, in the same language as the note, no quotes, no trailing period.",
            text, 24, ct);
        return CleanTitle(answer) ?? fallback.Generate(transcript);
    }

    public async Task<string> CorrectAsync(string transcript, CancellationToken ct = default)
    {
        if (!transcript.Contains("(\"")) return transcript;   // nothing marked as unclear
        var answer = await AskAsync(
            "You correct speech-to-text transcripts. Passages the recognizer was unsure about are written as (\"word\"?). " +
            "Replace each such passage with the most likely correct word given the context and keep the original in parentheses directly behind it, " +
            "like: correctedword (\"word\"?). Do not change anything else. Answer with the full transcript only.",
            transcript, Math.Min(1500, transcript.Length / 2 + 200), ct);
        return IsSafeCorrection(transcript, answer) ? answer! : transcript;
    }

    /// <summary>Accepts a correction only if it stays close to the original (the LLM must not rewrite or shorten the note).</summary>
    public static bool IsSafeCorrection(string original, string? corrected)
    {
        if (string.IsNullOrWhiteSpace(corrected)) return false;
        var ratio = (double)corrected.Length / original.Length;
        return ratio is > 0.8 and < 1.6 && corrected.Contains("(\"");
    }

    public static string? CleanTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var line = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim().Trim('"', '„', '“', '”', '\'', '.', ' ');
        if (line.StartsWith("Title:", StringComparison.OrdinalIgnoreCase)) line = line[6..].Trim().Trim('"');
        return line.Length is >= 3 and <= 90 ? line : null;
    }

    public void Dispose() { weights?.Dispose(); gate.Dispose(); }
}
