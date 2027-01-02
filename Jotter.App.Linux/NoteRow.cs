using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// What one entry of the notes list shows. The list holds plain note names; these converters turn a name into its title,
/// its second line (time and length) and the gold "new" dot (see <see cref="NoteRows"/> for what they show).
/// </summary>
public sealed class NoteRow : IValueConverter
{
    public static readonly NoteRow Title = new(n => NoteRows.Title(n));
    public static readonly NoteRow Sub = new(n => NoteRows.SubLine(n));
    public static readonly NoteRow HasSub = new(n => NoteRows.SubLine(n).Length > 0);
    public static readonly NoteRow Weight = new(n => Unread(n) ? FontWeight.SemiBold : FontWeight.Normal);
    public static readonly NoteRow NewDot = new(n => Unread(n));
    /// <summary>The dot of the look "Classic" keeps its room.</summary>
    public static readonly NoteRow NoDot = new(n => !Unread(n));
    public static readonly NoteRow Tip = new(n => Unread(n) ? Strings.Get("NewNote") : null);
    public static readonly NoteRow Starred = new(n => n.Length > 0 && NoteRows.IsStarred(n));
    public static readonly NoteRow StarTip = new(n => Strings.Get(NoteRows.IsStarred(n) ? "StarRemove" : "StarAdd"));
    public static readonly NoteRow DeleteTip = new(_ => Strings.Get("Delete"));
    public static readonly NoteRow Waiting = new(n => NoteRows.Is(n, NoteStatus.Waiting));
    public static readonly NoteRow Working = new(n => NoteRows.Is(n, NoteStatus.Working));
    public static readonly NoteRow Failed = new(n => NoteRows.Is(n, NoteStatus.Failed));
    public static readonly NoteRow HasStatus = new(n => NoteRows.Statuses.ContainsKey(n));
    public static readonly NoteRow StatusTip = new(n => NoteRows.StatusTip(n));
    // For the cards of the look "Modern"
    public static readonly NoteRow CardWeight = new(_ => FontWeight.SemiBold);
    public static readonly NoteRow Opening = new(n => NoteRows.Opening(n));
    public static readonly NoteRow HasOpening = new(n => NoteRows.Opening(n).Length > 0);

    readonly Func<string, object?> ask;
    NoteRow(Func<string, object?> ask) => this.ask = ask;

    static bool Unread(string name) => name.Length > 0 && NoteRows.IsUnread(name);

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => ask(value as string ?? "");
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
