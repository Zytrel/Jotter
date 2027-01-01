using System.Text;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>A word of the speech model and when it begins in the recording.</summary>
public readonly record struct TimedWord(int StartMs, string Word)
{
    /// <summary>
    /// The model's tokens joined to words; a token that begins with a space (or "▁") starts a new word. The times are those of
    /// the tokens in seconds, <paramref name="offsetMs"/> is where the piece they were heard in begins.
    /// </summary>
    public static List<TimedWord> Join(IEnumerable<(string Text, double Seconds)> tokens, int offsetMs)
    {
        var words = new List<TimedWord>();
        var word = new StringBuilder();
        var at = 0;
        void End()
        {
            var text = word.ToString().Trim();
            if (text.Length > 0) words.Add(new(at, text));
            word.Clear();
        }
        foreach (var (text, seconds) in tokens)
        {
            if (text.StartsWith(' ') || text.StartsWith('▁')) End();
            if (word.Length == 0) at = Math.Max(offsetMs + (int)(seconds * 1000), 0);
            word.Append(text.Replace('▁', ' '));
        }
        End();
        return words;
    }
}

/// <summary>A piece of a text; the end is not part of it.</summary>
public readonly record struct TextPassage(int Start, int End);

/// <summary>
/// Which passage of a transcript is heard at a moment of the recording. With the words of the model the passages start where
/// their first word was heard, also after the text was corrected here and there; without them the place is estimated from how
/// far into the text the passage begins. Same rules as in the Android app (TextFollow.kt).
/// </summary>
public sealed partial class TextFollow
{
    const int MaxWords = 24;    // longer sentences are cut
    const int LookAhead = 30;

    readonly List<TextPassage> passages = [];
    readonly List<int> starts = [];

    /// <summary>Sentences, long ones cut after <see cref="MaxWords"/> words.</summary>
    public IReadOnlyList<TextPassage> Passages => passages;

    [GeneratedRegex(@"\S+")]
    private static partial Regex Words();

    public TextFollow(string text, IReadOnlyList<TimedWord> words, double durationMs)
    {
        var found = Words().Matches(text);
        var times = words.Count == 0
            ? found.Select(w => (int)(durationMs * w.Index / Math.Max(text.Length, 1))).ToArray()
            : Align(found.Select(w => w.Value).ToList(), words);
        var from = 0;
        for (var i = 0; i < found.Count; i++)
        {
            if (i < found.Count - 1 && !".!?…".Contains(found[i].Value[^1]) && i - from + 1 < MaxWords) continue;
            passages.Add(new(found[from].Index, found[i].Index + found[i].Length));
            starts.Add(times[from]);
            from = i + 1;
        }
        // A later passage with an earlier timestamp already wins for every position at which the earlier one could win.
        // Propagate these times backwards so the binary search also handles out-of-order model output.
        for (int i = starts.Count - 2; i >= 0; i--) starts[i] = Math.Min(starts[i], starts[i + 1]);
    }

    /// <summary>The passage that is heard at this moment; null when the text is empty.</summary>
    public TextPassage? At(double positionMs)
    {
        if (passages.Count == 0) return null;
        int lo = 0, hi = starts.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (starts[mid] <= positionMs) lo = mid + 1;
            else hi = mid;
        }
        return passages[Math.Max(lo - 1, 0)];
    }

    /// <summary>When each word of a text was heard; one that was not heard like this gets the time of the word before it.</summary>
    internal static int[] Align(IReadOnlyList<string> text, IReadOnlyList<TimedWord> heard)
    {
        static string Key(string word) => new(word.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var keys = heard.Select(w => Key(w.Word)).ToArray();
        var times = new int[text.Count];
        int next = 0, last = heard[0].StartMs;
        for (var i = 0; i < text.Count; i++)
        {
            var wanted = Key(text[i]);
            // Only a little ahead: a word that was typed in must not pull the rest of the text far away.
            var found = Array.IndexOf(keys, wanted, next, Math.Min(LookAhead, keys.Length - next));
            if (found >= 0) { last = heard[found].StartMs; next = found + 1; }
            times[i] = last;
        }
        return times;
    }
}
