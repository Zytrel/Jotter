using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// What one entry of the notes list shows. The list holds plain note names; these converters turn a name into its title,
/// its second line (time and length), its day group and the gold "new" dot.
/// </summary>
public sealed class NoteRow : IValueConverter
{
    /// <summary>Set by the main window: is this note still unread?</summary>
    public static Func<string, bool> IsUnread { get; set; } = _ => false;

    /// <summary>Set by the main window: is this note starred?</summary>
    public static Func<string, bool> IsStarred { get; set; } = _ => false;

    /// <summary>Set by the main window: the notes that wait to be processed or failed (name without extension).</summary>
    public static IReadOnlyDictionary<string, NoteStatus> Statuses { get; set; } = new Dictionary<string, NoteStatus>();

    /// <summary>Lengths of the recordings, filled in the background by the main window (name without extension).</summary>
    public static ConcurrentDictionary<string, TimeSpan> Durations { get; } = new();

    public static readonly NoteRow Title = new(Mode.Title);
    public static readonly NoteRow Sub = new(Mode.Sub);
    public static readonly NoteRow SubVisibility = new(Mode.SubVisibility);
    public static readonly NoteRow Weight = new(Mode.Weight);
    public static readonly NoteRow Dot = new(Mode.Dot);
    public static readonly NoteRow Tip = new(Mode.Tip);
    public static readonly NoteRow Group = new(Mode.Group);
    public static readonly NoteRow Starred = new(Mode.Starred);
    public static readonly NoteRow StarTip = new(Mode.StarTip);
    public static readonly NoteRow DeleteTip = new(Mode.DeleteTip);
    public static readonly NoteRow Waiting = new(Mode.Waiting);
    public static readonly NoteRow Failed = new(Mode.Failed);
    public static readonly NoteRow StatusVisibility = new(Mode.StatusVisibility);
    public static readonly NoteRow StatusTip = new(Mode.StatusTip);

    enum Mode { Title, Sub, SubVisibility, Weight, Dot, Tip, Group, Starred, StarTip, DeleteTip, Waiting, Failed, StatusVisibility, StatusTip }
    readonly Mode mode;
    NoteRow(Mode mode) => this.mode = mode;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var name = value as string ?? "";
        var unread = name.Length > 0 && IsUnread(name);
        switch (mode)
        {
            case Mode.Title: return NoteNaming.Parts(name)?.Title ?? name;
            case Mode.Sub: return SubLine(name);
            case Mode.SubVisibility: return SubLine(name).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            case Mode.Weight: return unread ? FontWeights.SemiBold : FontWeights.Normal;
            case Mode.Dot: return unread ? Visibility.Visible : Visibility.Hidden;
            case Mode.Starred: return IsStarred(name);
            case Mode.StarTip: return Strings.Get(IsStarred(name) ? "StarRemove" : "StarAdd");
            case Mode.DeleteTip: return Strings.Get("Delete");
            case Mode.Waiting: return Is(name, NoteStatus.Waiting) ? Visibility.Visible : Visibility.Collapsed;
            case Mode.Failed: return Is(name, NoteStatus.Failed) ? Visibility.Visible : Visibility.Collapsed;
            case Mode.StatusVisibility: return Statuses.ContainsKey(name) ? Visibility.Visible : Visibility.Collapsed;
            case Mode.StatusTip: return Statuses.TryGetValue(name, out var status) ? Strings.Get(status == NoteStatus.Failed ? "StatusFailed" : "StatusWaiting") : null;
            case Mode.Tip: return unread ? Strings.Get("NewNote") : null;
            default: return Strings.Get(DayKey(name, DateTime.Today));
        }
    }

    static bool Is(string name, NoteStatus status) => Statuses.TryGetValue(name, out var s) && s == status;

    /// <summary>"19:12 · 0:24"; notes from before yesterday start with their date. Empty for names without a date part.</summary>
    static string SubLine(string name)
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

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
