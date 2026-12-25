using System.Text;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// File names like "2026-12-03 0505 (2) - Title.m4a". The first recording of a minute has no counter. Until December 2026
/// the time carried an "h" ("0505h"); such names are still read everywhere and lose the "h" when the note gets a new title.
/// </summary>
public static class NoteNaming
{
    static readonly Regex Done = new(@"^\d{4}-\d{2}-\d{2} \d{4}h?( \(\d+\))? - .+$", RegexOptions.Compiled);

    // Older notes renamed by hand or before the " - " scheme ("2026-12-03 0505h Title", "2026-12-03 05-05 Title") also count as named.
    static readonly Regex Legacy = new(@"^\d{4}-\d{2}-\d{2} (\d{4}h?|\d{2}-\d{2})( \(\d+\))? .+$", RegexOptions.Compiled);

    // Recorder placeholders ("2026-12-07 06-15 - Recording", "... Aufnahme 3"): these still need a real title.
    static readonly Regex Placeholder = new(@"^(neue )?(recording|aufnahme|voice|sprachaufnahme)( \d+)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // Untitled recordings from the Android app ("2026-12-11 1930", "2026-12-11 1930 (2)", formerly with "h"): no title yet.
    static readonly Regex Untitled = new(@"^\d{4}-\d{2}-\d{2} \d{4}h?( \(\d+\))?$", RegexOptions.Compiled);

    public static bool IsAlreadyNamed(string fileNameWithoutExtension)
    {
        if (Untitled.IsMatch(fileNameWithoutExtension)) return false;
        if (Done.IsMatch(fileNameWithoutExtension)) return true;
        return Legacy.IsMatch(fileNameWithoutExtension) && !Placeholder.IsMatch(TitleOf(fileNameWithoutExtension).Trim());
    }

    static readonly Regex Recorded = new(@"(\d{4})-(\d{2})-(\d{2})[ _T](\d{2})[-.:](\d{2})", RegexOptions.Compiled);

    /// <summary>
    /// Recording time from names like "Recording 2026-12-05 15-52", or from a name in the app format ("2026-12-11 1930", the
    /// untitled recordings of the phone and the watch); null when the name has none.
    /// </summary>
    public static DateTime? TimeFromFileName(string fileNameWithoutExtension)
    {
        var m = Recorded.Match(fileNameWithoutExtension);
        if (!m.Success) return CurrentTime(fileNameWithoutExtension);
        try { return new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), 0); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    static DateTime? CurrentTime(string name)
    {
        var m = Current.Match(name);
        if (!m.Success) return null;
        try { return new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), 0); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>
    /// When a note was recorded, by its name: the time an app-format name begins with, else a time anywhere in it (see
    /// <see cref="TimeFromFileName"/>). The beginning counts first: a title may hold a date of its own ("… - Trip 2019-05-01 10-30").
    /// android/core NoteNaming.recordedAt does the same.
    /// </summary>
    public static DateTime? RecordedAt(string fileNameWithoutExtension) => CurrentTime(fileNameWithoutExtension) ?? TimeFromFileName(fileNameWithoutExtension);

    public static string Prefix(DateTime t) => t.ToString("yyyy-MM-dd HHmm");

    public static string Build(DateTime t, int counter, string title)
    {
        var c = counter <= 1 ? "" : $" ({counter})";
        return $"{Prefix(t)}{c} - {SanitizeTitle(title)}";
    }

    /// <summary>Counters already used in this minute (1 = the name without a counter).</summary>
    static HashSet<int> UsedCounters(DateTime t, IEnumerable<string> existingNamesWithoutExtension)
    {
        var p = Prefix(t);
        var used = new HashSet<int>();
        foreach (var n in existingNamesWithoutExtension)
        {
            if (!n.StartsWith(p, StringComparison.Ordinal)) continue;
            var rest = n[p.Length..];
            if (rest.StartsWith('h')) rest = rest[1..];   // a name in the former format takes its counter just the same
            // An untitled recording ("2026-12-11 1930", "2026-12-11 1930 (2)") holds its counter as well.
            var m = CounterPart.Match(rest);
            if (m.Success) used.Add(int.Parse(m.Groups[1].Value));
            else if (rest.Length == 0 || rest.StartsWith(' ')) used.Add(1);
        }
        return used;
    }

    /// <summary>Next free counter for this minute (1 = no counter shown).</summary>
    public static int NextCounter(DateTime t, IEnumerable<string> existingNamesWithoutExtension)
    {
        var used = UsedCounters(t, existingNamesWithoutExtension);
        var i = 1;
        while (used.Contains(i)) i++;
        return i;
    }

    static readonly Regex CounterPart = new(@"^ \((\d+)\)(?: .*)?$", RegexOptions.Compiled);

    // Also untitled names without anything after the time or counter.
    static readonly Regex Current = new(@"^(\d{4})-(\d{2})-(\d{2}) (\d{2})(\d{2})h?(?: \((\d+)\))?(?:(?: - | ).*)?$", RegexOptions.Compiled);

    /// <summary>
    /// The new name of an existing note whose title changed: keeps the time (and the counter, when the name is already in the
    /// current format), otherwise takes the time from the name or the file times and the next free counter.
    /// </summary>
    public static string RenamedFor(string oldName, string title, IEnumerable<string> otherNames, DateTime created, DateTime written)
    {
        var m = Current.Match(oldName);
        if (m.Success)
        {
            try
            {
                var t = new DateTime(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), 0);
                var counter = m.Groups[6].Success ? int.Parse(m.Groups[6].Value) : 1;
                if (!UsedCounters(t, otherNames).Contains(counter)) return Build(t, counter, title);
                return Build(t, NextCounter(t, otherNames), title);
            }
            catch (ArgumentOutOfRangeException) { /* not a real date: fall through */ }
        }
        var when = TimeFromFileName(oldName) ?? (created < written ? created : written);
        return Build(when, NextCounter(when, otherNames), title);
    }

    static readonly Regex Minute = new(@"^(\d{4}-\d{2}-\d{2}) (\d{4})h?(?: \((\d+)\))?(?: .*)?$", RegexOptions.Compiled);

    /// <summary>
    /// What stays the same when a recording gets its title ("2026-12-21 0503" and "2026-12-21 0503 - Title" both give "2026-12-21 0503"):
    /// date, time and counter. Null for names that do not start with a recording time.
    /// </summary>
    public static string? RecordingKey(string nameWithoutExtension)
    {
        var m = Minute.Match(nameWithoutExtension);
        return m.Success ? $"{m.Groups[1].Value} {m.Groups[2].Value} {(m.Groups[3].Success ? m.Groups[3].Value : "1")}" : null;
    }

    /// <summary>
    /// The name a note has now when something else renamed it between two looks at the folder (a run gave it its title, a sync
    /// brought the name from another device): its old name is gone, and exactly one note has its date, time and counter, one that
    /// was not there before. Null in every other case: still there, deleted, a name without a time, or more than one that fits.
    /// </summary>
    public static string? RenamedTo(string name, IReadOnlyCollection<string> before, IReadOnlyCollection<string> now)
    {
        if (RecordingKey(name) is not { } key || now.Contains(name) || !before.Contains(name)) return null;
        var same = now.Where(n => RecordingKey(n) == key).Take(2).ToList();
        return same.Count == 1 && !before.Contains(same[0]) ? same[0] : null;
    }

    static readonly Regex TitlePart = new(@"^\d{4}-\d{2}-\d{2} (?:\d{4}h?|\d{2}-\d{2})(?: \(\d+\))?(?: - | )(.+)$", RegexOptions.Compiled);

    /// <summary>The title of a named note ("2026-12-03 0505 (2) - Title" gives "Title"); the whole name if it has no date part.</summary>
    public static string TitleOf(string nameWithoutExtension)
    {
        var m = TitlePart.Match(nameWithoutExtension);
        return m.Success ? m.Groups[1].Value : nameWithoutExtension;
    }

    static readonly Regex Dated = new(@"^(\d{4}-\d{2}-\d{2}) (\d{2})(\d{2})h?(?: \(\d+\))?( - | )(.+)$", RegexOptions.Compiled);

    /// <summary>
    /// Title, date and time of a named note: the current format, or an older one without " - " ("2026-12-02 0321h Title");
    /// null for any other name, including untitled recordings and recorder placeholders.
    /// </summary>
    public static (string Title, string Date, string Time)? Parts(string nameWithoutExtension)
    {
        var m = Dated.Match(nameWithoutExtension);
        if (!m.Success || (m.Groups[4].Value == " " && !IsAlreadyNamed(nameWithoutExtension))) return null;
        return (m.Groups[5].Value, m.Groups[1].Value, m.Groups[2].Value + m.Groups[3].Value);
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
