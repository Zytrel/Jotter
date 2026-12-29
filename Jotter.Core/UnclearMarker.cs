using System.Text;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// Marks words Whisper was unsure about as ("word"?). Tokens are merged into words (a token that starts with a space
/// begins a new word); a word is unclear if its least certain token is below the threshold. The quotation marks follow the
/// language of the transcript; older transcripts have straight ones and keep them.
/// </summary>
public static class UnclearMarker
{
    public const float DefaultThreshold = 0.35f;

    // A mark with any kind of quotation marks: a language model does not always give back the ones it got.
    static readonly Regex Mark = new("""\(["„“”«»'‘’‚]([^()]*?)["“”«»'‘’]\?\)""", RegexOptions.Compiled);

    /// <summary>„word“ for German, “word” for every other language.</summary>
    public static (string Open, string Close) Quotes(string? language) =>
        language?.StartsWith("de", StringComparison.OrdinalIgnoreCase) == true ? ("„", "“") : ("“", "”");

    /// <summary>The quotation marks of the first mark in the text, or null when it has no mark.</summary>
    public static (string Open, string Close)? QuotesIn(string text)
    {
        var m = Mark.Match(text);
        return m.Success ? (m.Value[1].ToString(), m.Value[^3].ToString()) : null;
    }

    /// <summary>Puts these quotation marks into every mark; quotation marks anywhere else stay as they are.</summary>
    public static string Restyle(string text, (string Open, string Close) quotes) =>
        Mark.Replace(text, m => "(" + quotes.Open + m.Groups[1].Value + quotes.Close + "?)");

    /// <summary>The words as they were heard, without the marks around the unsure ones.</summary>
    public static string Plain(string text) => Mark.Replace(text, m => m.Groups[1].Value);

    /// <summary>A token of the model that stands for no text, such as "[_BEG_]" or "<|de|>".</summary>
    public static bool IsSpecial(string token) => token.StartsWith('[') && token.EndsWith(']') || token.StartsWith("<|");

    public static string Render(IEnumerable<(string Text, float Probability)> tokens, string? language = null, float threshold = DefaultThreshold)
    {
        var (open, close) = Quotes(language);
        var sb = new StringBuilder();
        var word = new StringBuilder();
        var min = 1f;

        void Flush()
        {
            if (word.Length == 0) return;
            var w = word.ToString();
            var core = w.Trim();
            var letters = core.Count(char.IsLetter);
            if (letters >= 2 && min < threshold)
            {
                var m = Regex.Match(core, @"^(\W*)(.*?)(\W*)$");
                sb.Append(w[..(w.Length - w.TrimStart().Length)]).Append(m.Groups[1].Value)
                  .Append('(').Append(open).Append(m.Groups[2].Value).Append(close).Append("?)").Append(m.Groups[3].Value);
            }
            else sb.Append(w);
            word.Clear(); min = 1f;
        }

        foreach (var (text, p) in tokens)
        {
            if (IsSpecial(text)) continue;
            if (text.StartsWith(' ')) Flush();
            word.Append(text);
            min = Math.Min(min, p);
        }
        Flush();
        return sb.ToString();
    }
}
