using System.Text;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>File names like "2026-12-03 0505h (2) - Title.m4a". The first recording of a minute has no counter.</summary>
public static class NoteNaming
{
    static readonly Regex Done = new(@"^\d{4}-\d{2}-\d{2} \d{4}h( \(\d+\))? - .+$", RegexOptions.Compiled);

    public static bool IsAlreadyNamed(string fileNameWithoutExtension) => Done.IsMatch(fileNameWithoutExtension);

    public static string Prefix(DateTime t) => t.ToString("yyyy-MM-dd HHmm") + "h";

    public static string Build(DateTime t, int counter, string title)
    {
        var c = counter <= 1 ? "" : $" ({counter})";
        return $"{Prefix(t)}{c} - {SanitizeTitle(title)}";
    }

    /// <summary>Next free counter for this minute (1 = no counter shown).</summary>
    public static int NextCounter(DateTime t, IEnumerable<string> existingNamesWithoutExtension)
    {
        var p = Prefix(t);
        var used = new HashSet<int>();
        foreach (var n in existingNamesWithoutExtension)
        {
            if (!n.StartsWith(p, StringComparison.Ordinal)) continue;
            var m = Regex.Match(n[p.Length..], @"^ \((\d+)\) - ");
            if (m.Success) used.Add(int.Parse(m.Groups[1].Value));
            else if (n[p.Length..].StartsWith(" - ")) used.Add(1);
        }
        var i = 1;
        while (used.Contains(i)) i++;
        return i;
    }

    public static string SanitizeTitle(string title)
    {
        var sb = new StringBuilder();
        var bad = "<>:\"/\\|?*".ToCharArray();
        foreach (var ch in title.Trim()) sb.Append(Array.IndexOf(bad, ch) >= 0 ? ' ' : ch);
        var s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim().TrimEnd('.');
        if (s.Length > 70) s = s[..70].TrimEnd();
        return s.Length == 0 ? "Note" : s;
    }
}
