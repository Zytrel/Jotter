using System.Collections.Concurrent;
using System.Globalization;
using Jotter.Core;

namespace Jotter.Desktop;

/// <summary>
/// What one entry of the notes list shows. The list holds plain note names; a window turns a name into its title, its second
/// line (time and length), its day group and its marks with these.
/// </summary>
public static class NoteRows
{
    /// <summary>Set by the presenter: is this note still unread?</summary>
    public static Func<string, bool> IsUnread { get; set; } = _ => false;

    /// <summary>Set by the presenter: is this note starred?</summary>
    public static Func<string, bool> IsStarred { get; set; } = _ => false;

    /// <summary>Set by the presenter: the notes that wait to be processed or failed (name without extension).</summary>
    public static IReadOnlyDictionary<string, NoteStatus> Statuses { get; set; } = new Dictionary<string, NoteStatus>();

    /// <summary>Lengths of the recordings, filled in the background by the presenter (name without extension).</summary>
    public static ConcurrentDictionary<string, TimeSpan> Durations { get; } = new();

    public static string Title(string name) => NoteNaming.Parts(name)?.Title ?? name;

    public static bool Is(string name, NoteStatus status) => Statuses.TryGetValue(name, out var s) && s == status;

    /// <summary>The tooltip of the status mark; null for a note without one.</summary>
    public static string? StatusTip(string name) =>
        Statuses.TryGetValue(name, out var status) ? Strings.Get(status == NoteStatus.Failed ? "StatusFailed" : "StatusWaiting") : null;

    /// <summary>"19:12 · 0:24"; notes from before yesterday start with their date. Empty for names without a date part.</summary>
    public static string SubLine(string name)
    {
        if (NoteNaming.Parts(name) is not { } p) return "";
        var parts = new List<string>();
        if (DayKey(name, DateTime.Today) is not ("GroupToday" or "GroupYesterday")) parts.Add(p.Date);   // under "Today" and "Yesterday" the heading already names the day
        parts.Add(p.Time.Length == 4 ? p.Time[..2] + ":" + p.Time[2..] : p.Time);
        if (Durations.TryGetValue(name, out var d) && d > TimeSpan.Zero) parts.Add(AudioTime.Format(d));
        return string.Join("  ·  ", parts);
    }

    /// <summary>The heading a note goes under (see <see cref="NoteGroups"/>), or "not processed yet" for names without a date.</summary>
    public static string DayKey(string name, DateTime today)
    {
        if (NoteNaming.Parts(name) is not { } p) return "GroupUnprocessed";
        if (!DateTime.TryParseExact(p.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return "GroupOlder";
        return NoteGroups.Of(day, today, CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek) switch
        {
            NoteGroup.Today => "GroupToday",
            NoteGroup.Yesterday => "GroupYesterday",
            NoteGroup.ThisWeek => "GroupWeek",
            NoteGroup.ThisMonth => "GroupMonth",
            NoteGroup.ThisYear => "GroupYear",
            _ => "GroupOlder",
        };
    }
}
