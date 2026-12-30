using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// The two text jobs (title, correction of unclear passages) on top of any "ask a model" function, so the local model and
/// the API backends share prompts and safety checks. <paramref name="ask"/> returns null (or throws) when the model fails.
/// </summary>
public sealed class TextTasks(Func<string, string, int, CancellationToken, Task<string?>> ask, ITitleGenerator fallbackTitles, bool wordByWord = false)
    : IAsyncTitleGenerator, ITranscriptCorrector
{
    public const string TitlePrompt =
        "You write short titles for voice notes. Answer with the title only: 2 to 6 words that name the main topic, written in the language of the note (a German note gets a German title, an English note an English one). Write normal words with spaces between them and normal capitalisation; never join words together. No quotes, no trailing period. If the note covers several things, name only the most important one.";

    /// <summary>
    /// The small local model often answers all in lowercase, and for a note about several things it lists them all or
    /// glues them together ("WearAndroidListSync"); the examples make it write normally and pick one topic.
    /// </summary>
    public const string LocalTitlePrompt = TitlePrompt +
        "\nExamples:\nNote: ich muss noch die reifen wechseln lassen bevor es schneit\nTitle: Reifen vor dem Schnee wechseln" +
        "\nNote: remind me to send Tom the photos from the trip\nTitle: Send Tom the trip photos" +
        "\nNote: Neue Idee für den Garten. Das Hochbeet an die Südseite stellen, damit die Tomaten mehr Sonne bekommen. Die Regentonne noch anschließen. Und beim Kompost einen Deckel bauen.\nTitle: Hochbeet an die Südseite stellen";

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

    /// <summary>
    /// True for a style failure of the recognizer: a longer text with (almost) no capital letters and no sentence punctuation,
    /// or a short one with none at all. Same rule as the Android app.
    /// </summary>
    public static bool IsUncased(string text)
    {
        int letters = 0, upper = 0, punct = 0;
        foreach (var c in text)
        {
            if (char.IsLetter(c)) { letters++; if (char.IsUpper(c)) upper++; }
            else if (c is '.' or '!' or '?' or ',' or ';' or ':') punct++;
        }
        if (text.Length >= 80 && letters >= 60) return upper * 100 < letters && punct * 100 < letters;
        return upper == 0 && punct == 0 && text.Any(char.IsLower);   // scripts without case have nothing to restore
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

    public async Task<string> GenerateAsync(string transcript, CancellationToken ct = default) =>
        await TitleOrNullAsync(transcript, ct) ?? fallbackTitles.Generate(transcript);

    /// <summary>The title of the model; null when it gives none that can be used.</summary>
    public async Task<string?> TitleOrNullAsync(string transcript, CancellationToken ct = default)
    {
        var text = transcript.Length > 3000 ? transcript[..3000] : transcript;
        var prompt = wordByWord ? LocalTitlePrompt : TitlePrompt;
        var title = CleanTitle(await ask(prompt, text, 24, ct));
        if (title != null && !IsUsableTitle(title, transcript))
        {
            // One more try (answers vary; a longer prompt for it made the local model worse). Odd again: the plain title.
            title = CleanTitle(await ask(prompt, text, 24, ct));
            if (title != null && !IsUsableTitle(title, transcript)) title = null;
        }
        return title != null ? FixCase(title, transcript) : null;
    }

    /// <summary>
    /// The local model sees about 2000 tokens at once, question and answer together: a longer text is corrected piece by
    /// piece. The pieces are cut after sentences, and only those with a mark are asked about.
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
        if (wordByWord) return await CorrectWordsAsync(transcript, ct);
        var pieces = SplitAfterSentences(transcript);
        var result = new System.Text.StringBuilder();
        foreach (var piece in pieces)
        {
            var body = piece.TrimEnd();
            if (body.Contains("(\""))
            {
                var answer = (await ask(CorrectPrompt, body, Math.Min(1500, body.Length / 2 + 200), ct))?.Trim();
                if (answer != null) answer = UnclearMarker.Restyle(answer, Straight);   // a model may answer with other quotation marks
                // A piece of a longer text must also keep its words: a lost or repeated sentence at a seam would go unnoticed.
                if (IsSafeCorrection(body, answer) && (pieces.Count == 1 || KeepsWords(body, answer!))) body = answer!;
            }
            result.Append(body).Append(piece.AsSpan(piece.TrimEnd().Length));   // the space or line break after it stays
        }
        return result.ToString();
    }

    /// <summary>
    /// Cuts into pieces of at most <paramref name="size"/> characters, after a sentence or line where there is one, otherwise
    /// between words (never inside a mark, which holds no space). Put together again, the pieces are exactly the text.
    /// </summary>
    public static List<string> SplitAfterSentences(string text, int size = 1200)
    {
        var pieces = new List<string>();
        int start = 0, sentenceEnd = 0;
        foreach (Match word in Regex.Matches(text, @"\S+\s*"))
        {
            var end = word.Index + word.Length;
            while (end - start > size && word.Index > start)
            {
                var cut = sentenceEnd > start ? sentenceEnd : word.Index;
                pieces.Add(text[start..cut]);
                start = cut;
            }
            var w = word.Value.TrimEnd();
            // The question mark of ("word"?) ends no sentence.
            if (word.Value.Contains('\n') || Regex.IsMatch(w, "[.!?…][\"'“”)]*$") && !w.EndsWith("\"?)")) sentenceEnd = end;
        }
        if (start < text.Length) pieces.Add(text[start..]);
        return pieces;
    }

    // ---- The small local model: asked for one word at a time ----

    public const string WordPrompt =
        "You proofread one word of a sentence written down by a speech recognizer. The word may be misspelled or misheard. " +
        "Answer with the correctly spelled word that fits the sentence, in the language of the sentence, and nothing else.";

    /// <summary>
    /// Asked for the whole transcript, the local model mostly leaves the required form out, and a section takes most of a
    /// minute. So it only names one word per mark, from the sentence around it, and Jotter writes the result itself: nothing
    /// else can change, and a word that is not close to what was heard is not taken.
    /// </summary>
    async Task<string> CorrectWordsAsync(string transcript, CancellationToken ct)
    {
        var result = new System.Text.StringBuilder();
        // Build the model's plain text once. Skipped marks also shift the following words in it.
        var plain = Mark.Replace(transcript, "$1");
        var removed = 0;
        var done = 0;
        foreach (Match mark in Mark.Matches(transcript))
        {
            ct.ThrowIfCancellationRequested();
            var heard = mark.Groups[1].Value;
            var start = mark.Index - removed;
            removed += mark.Length - heard.Length;
            if (heard.Length < 3 || heard.Any(char.IsDigit)) continue;   // too short to judge; a wrong number is the worst
            var user = $"Sentence: {SentenceAround(plain, start, heard.Length)}\nUnsure word: {heard}";
            var answer = (await ask(WordPrompt, user, 12, ct))?.Trim().Split('\n')[0];
            var word = Regex.Replace(answer ?? "", @"^\W+|\W+$", "");
            if (!IsCloseWord(heard, word)) continue;
            result.Append(transcript, done, mark.Index - done).Append(word).Append(' ').Append(mark.Value);
            done = mark.Index + mark.Length;
        }
        return result.Append(transcript.AsSpan(done)).ToString();
    }

    static readonly Regex Mark = new("\\(\"([^\"\\n]+)\"\\?\\)");

    /// <summary>The sentence or line with the mark (at most 200 characters on each side), all marks as their plain words.</summary>
    static string SentenceAround(string text, int index, int length)
    {
        var before = text[Math.Max(0, index - 200)..index];
        var next = index + length;
        var after = text.Substring(next, Math.Min(200, text.Length - next));
        var start = Regex.Match(before, @"[.!?…]\s|\n", RegexOptions.RightToLeft);
        if (start.Success) before = before[(start.Index + start.Length)..];
        var end = Regex.Match(after, @"[.!?…](?=\s|$)|\n");
        if (end.Success) after = after[..(end.Index + 1)];
        return string.Concat(before.AsSpan(), text.AsSpan(index, length), after.AsSpan()).Trim();
    }

    /// <summary>One other word, spelled almost like the heard one: one letter different in a short word, two in a longer one.</summary>
    public static bool IsCloseWord(string heard, string answer)
    {
        if (answer.Length == 0 || answer.Any(c => !char.IsLetter(c) && c is not ('-' or '\'' or '’'))) return false;
        var (a, b) = (heard.ToLowerInvariant(), answer.ToLowerInvariant());
        if (a == b) return false;
        var row = Enumerable.Range(0, b.Length + 1).ToArray();   // edit distance, one row at a time
        for (var i = 1; i <= a.Length; i++)
            for (int j = 1, diagonal = row[0]++; j <= b.Length; j++)
                (row[j], diagonal) = (Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)), row[j]);
        return row[b.Length] <= (a.Length < 7 ? 1 : 2);
    }

    static List<string> PlainWords(string text) =>
        Regex.Replace(text, "\\(\"[^\"]*\"\\?\\)", " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(Skeleton).Where(w => w.Length > 0).ToList();

    /// <summary>
    /// True when the corrected piece still has the words outside the marks, in their order (two may differ), starts and
    /// ends like the original and brings little more than the replacements.
    /// </summary>
    static bool KeepsWords(string original, string corrected)
    {
        var (a, b) = (PlainWords(original), PlainWords(corrected));
        var common = new int[b.Count + 1];   // longest common subsequence, one row at a time
        foreach (var word in a)
            for (int j = 1, diagonal = 0; j <= b.Count; j++)
                (common[j], diagonal) = (word == b[j - 1] ? diagonal + 1 : Math.Max(common[j], common[j - 1]), common[j]);
        var marks = Regex.Matches(original, "\\(\"").Count;
        const int slack = 2;
        return a.Count - common[b.Count] <= slack && b.Count - common[b.Count] <= marks + slack
            && (a.Count == 0 || b.Count > 0 && (b.Contains(a[^1]) && b.LastIndexOf(a[^1]) >= b.Count - 3 && b.IndexOf(a[0]) is >= 0 and < 3));
    }

    /// <summary>Accepts a correction only if it stays close to the original (the model must not rewrite or shorten the note).</summary>
    public static bool IsSafeCorrection(string original, string? corrected)
    {
        if (string.IsNullOrWhiteSpace(corrected)) return false;
        var ratio = (double)corrected.Length / original.Length;
        return ratio is > 0.8 and < 1.6 && corrected.Contains("(\"");
    }

    /// <summary>
    /// Capitalises a title the model wrote in lowercase: a word the transcript writes with capitals inside a sentence (a
    /// German noun, a name, "iPhone") gets that spelling, and the title starts with a capital. Words the model wrote with
    /// a capital stay as they are.
    /// </summary>
    public static string FixCase(string title, string transcript)
    {
        var seen = new Dictionary<string, (string Spelling, int Score)>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Word.Matches(transcript))
        {
            var word = m.Value;
            var mixed = word.Skip(1).Any(char.IsUpper);   // "iPhone", "DKMS": meant like that anywhere
            var before = transcript.AsSpan(0, m.Index).TrimEnd(" \t\r\"'„“”(");
            var startsSentence = before.IsEmpty || ".!?…:\n".Contains(before[^1]);
            if (startsSentence && !mixed) continue;   // the capital there says nothing about the word
            var (spelling, score) = seen.GetValueOrDefault(word, (word, 0));
            var capital = word.Any(char.IsUpper);
            seen[word] = (capital ? word : spelling, score + (capital ? 1 : -1));
        }
        title = Word.Replace(title, m =>
            !m.Value.Any(char.IsUpper) && seen.TryGetValue(m.Value, out var known) && known.Score > 0 ? known.Spelling : m.Value);
        var first = title.Split(' ')[0];
        return first.Any(char.IsUpper) ? title : char.ToUpper(title[0]) + title[1..];
    }

    static readonly Regex Word = new(@"[\p{L}\p{M}\p{N}]+");

    /// <summary>
    /// False for an answer that is no title a person would write: words glued together ("WearAndroidListSyncOptimizeSync"),
    /// more than eight words (the model listed the whole note), or letters of a script the note does not use. A glued word
    /// the note itself contains is a name and fine, and so are short names like "GitHub", "OneDrive" or "WhatsApp".
    /// Same rule as the Android app.
    /// </summary>
    public static bool IsUsableTitle(string title, string transcript)
    {
        var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 8) return false;
        foreach (var word in words)
        {
            var humps = 0;
            for (var i = 1; i < word.Length; i++) if (char.IsLower(word[i - 1]) && char.IsUpper(word[i])) humps++;
            if (humps >= 2 && word.Length >= 12 && !transcript.Contains(word, StringComparison.Ordinal)) return false;
        }
        return !title.Any(IsEastAsian) || transcript.Any(IsEastAsian);
    }

    static bool IsEastAsian(char c) => c >= '\u2E80' && char.IsLetter(c);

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
