using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>A passage of a transcript with a mark for an unclear word, and the words that stay once it is accepted.</summary>
public sealed record UnclearPassage(int Start, int Length, string Keep)
{
    public int End => Start + Length;
}

/// <summary>
/// Finds the marked passages of a transcript that a click accepts: "Monday (“Mundy”?)" becomes "Monday". The text does not
/// say where a correction begins, or whether there is one at all, so the words before the mark count as one only when they
/// resemble what was heard; otherwise the mark alone is the passage and the heard word stays. Same rules as the Android app.
/// </summary>
public static class UnclearPassages
{
    // With any quotation marks, as UnclearMarker writes them; or the form without brackets some older transcripts have.
    static readonly Regex Mark = new("""\(["„“”«»'‘’‚]([^()\n]+?)["“”«»'‘’]\?\)|(?<!\()["„“]([^()"„“”\n]+)["“”]\?(?!\))""", RegexOptions.Compiled);

    const int MostWords = 4;

    public static List<UnclearPassage> Find(string text)
    {
        var found = new List<UnclearPassage>();
        var from = 0;   // a correction never reaches into the passage before
        foreach (Match m in Mark.Matches(text))
        {
            var bracketed = m.Groups[1].Success;
            var heard = (bracketed ? m.Groups[1] : m.Groups[2]).Value.Trim();
            if (heard.Length == 0) continue;
            var start = CorrectionStart(text, from, m.Index, heard);
            // Without brackets it may just as well be a question that ends with a quotation: only a mark behind a correction.
            if (start < 0 && !bracketed) continue;
            var end = m.Index + m.Length;
            found.Add(start < 0 ? new(m.Index, m.Length, heard) : new(start, end - start, text[start..m.Index].TrimEnd()));
            from = end;
        }
        return found;
    }

    /// <summary>Where the correction before the mark at <paramref name="mark"/> begins, or -1 when the words there are none.</summary>
    static int CorrectionStart(string text, int from, int mark, string heard)
    {
        var end = mark;
        if (end > from && text[end - 1] == ' ') end--;
        var wanted = Letters(heard);
        if (wanted.Length < 2) return -1;
        var (best, bestShare) = (-1, 1.0);
        var pos = end;
        for (var words = 0; words < MostWords; words++)
        {
            var start = pos;
            while (start > from && !char.IsWhiteSpace(text[start - 1])) start--;
            // Punctuation behind a word, except the hyphens and dots inside it, separates it from the mark.
            if (start == pos || !char.IsLetterOrDigit(text[pos - 1])) break;
            var candidate = Letters(text[start..end]);
            var longer = Math.Max(candidate.Length, wanted.Length);
            var distance = Distance(candidate, wanted);
            // Of two letters all must be right, of three one may differ, of longer words half.
            var close = wanted.Length == 2 ? distance == 0 : wanted.Length == 3 ? distance <= 1 : distance * 2 <= longer;
            var share = (double)distance / longer;
            if (close && share < bestShare) (best, bestShare) = (start, share);
            if (start == from || text[start - 1] != ' ') break;
            pos = start - 1;
        }
        if (best < 0) return -1;
        while (!char.IsLetterOrDigit(text[best])) best++;   // an opening quotation mark or bracket stays outside
        return best;
    }

    static string Letters(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    /// <summary>How many letters have to be changed, added or removed to turn one word into the other.</summary>
    static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();   // one row at a time
        for (var i = 1; i <= a.Length; i++)
            for (int j = 1, diagonal = row[0]++; j <= b.Length; j++)
                (row[j], diagonal) = (Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)), row[j]);
        return row[b.Length];
    }
}
