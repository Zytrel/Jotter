namespace Jotter.Core;

/// <summary>
/// The two text jobs (title, correction of unclear passages) on top of any "ask a model" function, so the local model and
/// the API backends share prompts and safety checks. <paramref name="ask"/> returns null (or throws) when the model fails.
/// </summary>
public sealed class TextTasks(Func<string, string, int, CancellationToken, Task<string?>> ask, ITitleGenerator fallbackTitles) : IAsyncTitleGenerator, ITranscriptCorrector
{
    public const string TitlePrompt =
        "You write short titles for voice notes. Answer with the title only: 3 to 7 words, in the same language as the note, no quotes, no trailing period.";

    public const string CorrectPrompt =
        "You correct speech-to-text transcripts. Passages the recognizer was unsure about are written as (\"word\"?). " +
        "Replace each such passage with the most likely correct word given the context and keep the original in parentheses directly behind it, " +
        "like: correctedword (\"word\"?). Do not change anything else. Answer with the full transcript only.";

    public string Generate(string transcript) => GenerateAsync(transcript).GetAwaiter().GetResult();

    public async Task<string> GenerateAsync(string transcript, CancellationToken ct = default)
    {
        var text = transcript.Length > 3000 ? transcript[..3000] : transcript;
        var answer = await ask(TitlePrompt, text, 24, ct);
        return CleanTitle(answer) ?? fallbackTitles.Generate(transcript);
    }

    public async Task<string> CorrectAsync(string transcript, CancellationToken ct = default)
    {
        if (!transcript.Contains("(\"")) return transcript;   // nothing marked as unclear
        var answer = await ask(CorrectPrompt, transcript, Math.Min(1500, transcript.Length / 2 + 200), ct);
        return IsSafeCorrection(transcript, answer) ? answer! : transcript;
    }

    /// <summary>Accepts a correction only if it stays close to the original (the model must not rewrite or shorten the note).</summary>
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
}
