using System.Text;

namespace Jotter.Core;

/// <summary>A stretch of a recording in milliseconds; the end is not part of it.</summary>
public readonly record struct Pause(int Start, int End);

/// <summary>Where nobody speaks for a while, for the waveform and the paragraphs of a transcript. Same rules as in the Android app (Pauses.kt).</summary>
public static class Pauses
{
    /// <summary>Length of one loudness window, the same as <see cref="SilenceTrim.Window"/>.</summary>
    public const int WindowMs = 20;
    /// <summary>A silence shorter than this is a breath, not a pause.</summary>
    public const int MinMs = 1500;
    const int ClickWindows = 5;   // a sound shorter than 100 ms does not end a pause

    /// <summary>The pauses between speech from the loudness per <see cref="WindowMs"/>; silence at the start and end is none.</summary>
    public static List<Pause> Find(IReadOnlyList<float> levels)
    {
        var (_, threshold) = Limits(levels);
        return Quiet(levels, threshold).Where(q => q.From > 0 && q.To < levels.Count && (q.To - q.From) * WindowMs >= MinMs)
            .Select(q => new Pause(q.From * WindowMs, q.To * WindowMs)).ToList();
    }

    /// <summary>How loud the loud parts are, and up to which level nobody speaks; both 0 when there is no sound at all.</summary>
    internal static (float Loud, float Threshold) Limits(IReadOnlyList<float> levels)
    {
        if (levels.Count == 0) return default;
        var sorted = levels.ToArray();
        Array.Sort(sorted);
        var loud = sorted[(int)(sorted.Length * 0.95)];
        // Above the background noise, but never more than a quarter of the loud parts.
        return loud <= 0 ? default : (loud, Math.Max(loud * 0.06f, Math.Min(sorted[sorted.Length / 10] * 2.5f, loud * 0.25f)));
    }

    /// <summary>Every stretch without speech in windows, however short, also those at the start and end; the end is not part of it.</summary>
    internal static List<(int From, int To)> Quiet(IReadOnlyList<float> levels, float threshold)
    {
        var quiet = new List<(int, int)>();
        if (threshold <= 0) return quiet;
        var quietFrom = -1;   // where the current silence began
        for (var i = 0; i < levels.Count;)
        {
            if (levels[i] <= threshold)
            {
                if (quietFrom < 0) quietFrom = i;
                i++;
                continue;
            }
            var end = i;
            while (end < levels.Count && levels[end] > threshold) end++;
            if (end - i >= ClickWindows)
            {
                if (quietFrom >= 0) quiet.Add((quietFrom, i));
                quietFrom = -1;
            }
            else if (quietFrom < 0) quietFrom = i;
            i = end;
        }
        if (quietFrom >= 0) quiet.Add((quietFrom, levels.Count));
        return quiet;
    }

    /// <summary>
    /// The text with a new paragraph where a sentence was followed by one of the pauses; <paramref name="words"/> are those the
    /// model heard in it, with their times. A pause in the middle of a sentence stays as it is.
    /// </summary>
    public static string Paragraphs(string text, IReadOnlyList<TimedWord> words, IReadOnlyList<Pause> pauses)
    {
        if (pauses.Count == 0 || words.Count == 0) return text;
        var places = new int[words.Count];
        var from = 0;
        for (var i = 0; i < places.Length; i++)
        {
            var at = places[i] = text.IndexOf(words[i].Word, from, StringComparison.Ordinal);
            if (at >= 0) from = at + words[i].Word.Length;
        }
        // Walk the words once, even in a long recording with many pauses. Copy each stretch of text once.
        var next = 0;
        var copied = 0;
        StringBuilder? result = null;
        foreach (var middle in pauses.Select(p => ((long)p.Start + p.End - 1) / 2).Order())
        {
            // Word times are rough: the first word from the middle of the pause on is the one after it.
            while (next < words.Count && words[next].StartMs < middle) next++;
            if (next == words.Count) break;
            var at = places[next];
            if (at <= copied) continue;
            if (at > 1 && text[at - 2] == '(' && "„“”\"".Contains(text[at - 1])) at -= 2;   // the mark of an unclear word
            var end = at;
            while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
            if (end <= copied || end == at || !".!?…".Contains(text[end - 1])) continue;
            result ??= new StringBuilder(text.Length);
            result.Append(text, copied, end - copied).Append("\n\n");
            copied = at;
        }
        return result == null ? text : result.Append(text, copied, text.Length - copied).ToString();
    }
}
