namespace Jotter.Core;

/// <summary>
/// The two text jobs (title, correction of unclear passages) on top of any "ask a model" function, so the local model and
/// the API backends share prompts and safety checks. <paramref name="ask"/> returns null (or throws) when the model fails.
/// </summary>
public sealed class TextTasks(Func<string, string, int, CancellationToken, Task<string?>> ask, ITitleGenerator fallbackTitles) : IAsyncTitleGenerator, ITranscriptCorrector
{
    public const string TitlePrompt =
        "You write short titles for voice notes. Answer with the title only: 3 to 7 words separated by spaces, in the same language as the note, normal spelling and capitalisation, no quotes, no hyphens between the words, no trailing period.";

    public const string CorrectPrompt =
        "You correct speech-to-text transcripts. Passages the recognizer was unsure about are written as (\"word\"?). " +
        "Replace each such passage with the most likely correct word given the context and keep the original in parentheses directly behind it, " +
        "like: correctedword (\"word\"?). Do not change anything else. Answer with the full transcript only.";

    public const string RestorePrompt =
        "You restore capitalization and punctuation in speech-to-text transcripts that are written in lowercase without punctuation. " +
        "Add capital letters (sentence starts, nouns where the language requires it, names), commas, periods and question marks. " +
        "Do not add, remove, replace or reorder any word. Keep passages like (\"word\"?) unchanged. Answer with the transcript only.";

    /// <summary>A short, properly written sample that steers Whisper's style; null when the language is unknown ("auto").</summary>
    public static string? StylePrompt(string language) => language.ToLowerInvariant() switch
    {
        "de" => "Das ist eine Sprachnotiz. Ich habe heute mit Anna telefoniert, und wir haben den Termin auf Montag verschoben.",
        "en" => "This is a voice note. I spoke with Anna on the phone today, and we moved the appointment to Monday.",
        _ => null,
    };

    /// <summary>True for a longer text with (almost) no capital letters and no sentence punctuation, i.e. a style failure of the recognizer.</summary>
    public static bool IsUncased(string text)
    {
        if (text.Length < 80) return false;
        int letters = 0, upper = 0, punct = 0;
        foreach (var c in text)
        {
            if (char.IsLetter(c)) { letters++; if (char.IsUpper(c)) upper++; }
            else if (c is '.' or '!' or '?' or ',' or ';' or ':') punct++;
        }
        return letters >= 60 && upper * 100 < letters && punct * 100 < letters;
    }

    static string Skeleton(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>Accepts a restored text only if it has exactly the same letters and digits (ignoring case), so no content can change.</summary>
    public static bool IsSafeRestoration(string original, string? restored) =>
        !string.IsNullOrWhiteSpace(restored) && Skeleton(original) == Skeleton(restored);

    /// <summary>Splits at word boundaries into pieces of about <paramref name="size"/> characters.</summary>
    public static List<string> Chunk(string text, int size = 1200)
    {
        var parts = new List<string>();
        var cur = new System.Text.StringBuilder();
        foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (cur.Length > 0 && cur.Length + w.Length + 1 > size) { parts.Add(cur.ToString()); cur.Clear(); }
            if (cur.Length > 0) cur.Append(' ');
            cur.Append(w);
        }
        if (cur.Length > 0) parts.Add(cur.ToString());
        return parts;
    }

    async Task<string> RestoreAsync(string transcript, CancellationToken ct)
    {
        var result = new List<string>();
        foreach (var part in Chunk(transcript.Replace('\n', ' ')))
        {
            var answer = (await ask(RestorePrompt, part, part.Length / 2 + 200, ct))?.Trim();
            result.Add(IsSafeRestoration(part, answer) ? answer! : part);   // a rejected piece stays as it was
        }
        return string.Join(' ', result);
    }

    public string Generate(string transcript) => GenerateAsync(transcript).GetAwaiter().GetResult();

    public async Task<string> GenerateAsync(string transcript, CancellationToken ct = default)
    {
        var text = transcript.Length > 3000 ? transcript[..3000] : transcript;
        var answer = await ask(TitlePrompt, text, 24, ct);
        return CleanTitle(answer) ?? fallbackTitles.Generate(transcript);
    }

    /// <summary>
    /// The model is asked with straight quotation marks in the marks; the answer gets the transcript's own ones back.
    /// </summary>
    public async Task<string> CorrectAsync(string transcript, CancellationToken ct = default)
    {
        var quotes = UnclearMarker.QuotesIn(transcript);
        var corrected = await CorrectPlainAsync(quotes == null ? transcript : UnclearMarker.Restyle(transcript, Straight), ct);
        return quotes == null ? corrected : UnclearMarker.Restyle(corrected, quotes.Value);
    }

    static readonly (string, string) Straight = ("\"", "\"");

    async Task<string> CorrectPlainAsync(string transcript, CancellationToken ct)
    {
        if (IsUncased(transcript)) transcript = await RestoreAsync(transcript, ct);
        if (!transcript.Contains("(\"")) return transcript;   // nothing marked as unclear
        var answer = await ask(CorrectPrompt, transcript, Math.Min(1500, transcript.Length / 2 + 200), ct);
        if (answer != null) answer = UnclearMarker.Restyle(answer, Straight);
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
        // Small models sometimes answer with a slug ("dkms-los-schicken"): turn it back into words.
        if (!line.Contains(' ') && line.Count(c => c is '-' or '_') >= 2)
        {
            line = string.Join(' ', line.Split('-', '_', StringSplitOptions.RemoveEmptyEntries));
            line = char.ToUpper(line[0]) + line[1..];
        }
        return line.Length is >= 3 and <= 90 && line.Any(char.IsLetterOrDigit) ? line : null;
    }
}
