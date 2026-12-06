using System.Text;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// Marks words Whisper was unsure about as ("word"?). Tokens are merged into words (a token that starts with a space
/// begins a new word); a word is unclear if its least certain token is below the threshold.
/// </summary>
public static class UnclearMarker
{
    public const float DefaultThreshold = 0.35f;

    public static string Render(IEnumerable<(string Text, float Probability)> tokens, float threshold = DefaultThreshold)
    {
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
                  .Append("(\"").Append(m.Groups[2].Value).Append("\"?)").Append(m.Groups[3].Value);
            }
            else sb.Append(w);
            word.Clear(); min = 1f;
        }

        foreach (var (text, p) in tokens)
        {
            if (text.StartsWith('[') && text.EndsWith(']') || text.StartsWith("<|")) continue; // special tokens
            if (text.StartsWith(' ')) Flush();
            word.Append(text);
            min = Math.Min(min, p);
        }
        Flush();
        return sb.ToString();
    }
}
