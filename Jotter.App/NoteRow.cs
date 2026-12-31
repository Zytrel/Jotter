using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// What one entry of the notes list shows. The list holds plain note names; these converters turn a name into its title,
/// its second line (time and length), its day group and the gold "new" dot (see <see cref="NoteRows"/> for what they show).
/// </summary>
public sealed class NoteRow : IValueConverter
{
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
    public static readonly NoteRow Working = new(Mode.Working);
    public static readonly NoteRow Failed = new(Mode.Failed);
    public static readonly NoteRow StatusVisibility = new(Mode.StatusVisibility);
    public static readonly NoteRow StatusTip = new(Mode.StatusTip);
    // For the cards of the look "Modern"
    public static readonly NoteRow DotOnly = new(Mode.DotOnly);
    public static readonly NoteRow CardWeight = new(Mode.CardWeight);
    public static readonly NoteRow Opening = new(Mode.Opening);
    public static readonly NoteRow OpeningVisibility = new(Mode.OpeningVisibility);

    enum Mode { Title, Sub, SubVisibility, Weight, Dot, Tip, Group, Starred, StarTip, DeleteTip, Waiting, Working, Failed, StatusVisibility, StatusTip, DotOnly, CardWeight, Opening, OpeningVisibility }
    readonly Mode mode;
    NoteRow(Mode mode) => this.mode = mode;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var name = value as string ?? "";
        var unread = name.Length > 0 && NoteRows.IsUnread(name);
        switch (mode)
        {
            case Mode.Title: return NoteRows.Title(name);
            case Mode.Sub: return NoteRows.SubLine(name);
            case Mode.SubVisibility: return NoteRows.SubLine(name).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            case Mode.Weight: return unread ? FontWeights.SemiBold : FontWeights.Normal;
            case Mode.Dot: return unread ? Visibility.Visible : Visibility.Hidden;
            case Mode.Starred: return NoteRows.IsStarred(name);
            case Mode.StarTip: return Strings.Get(NoteRows.IsStarred(name) ? "StarRemove" : "StarAdd");
            case Mode.DeleteTip: return Strings.Get("Delete");
            case Mode.Waiting: return NoteRows.Is(name, NoteStatus.Waiting) ? Visibility.Visible : Visibility.Collapsed;
            case Mode.Working: return NoteRows.Is(name, NoteStatus.Working) ? Visibility.Visible : Visibility.Collapsed;
            case Mode.Failed: return NoteRows.Is(name, NoteStatus.Failed) ? Visibility.Visible : Visibility.Collapsed;
            case Mode.StatusVisibility: return NoteRows.Statuses.ContainsKey(name) ? Visibility.Visible : Visibility.Collapsed;
            case Mode.StatusTip: return NoteRows.StatusTip(name);
            case Mode.DotOnly: return unread ? Visibility.Visible : Visibility.Collapsed;
            case Mode.CardWeight: return unread ? FontWeights.SemiBold : FontWeights.Medium;
            case Mode.Opening: return NoteRows.Opening(name);
            case Mode.OpeningVisibility: return NoteRows.Opening(name).Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            case Mode.Tip: return unread ? Strings.Get("NewNote") : null;
            default: return Strings.Get(NoteRows.DayKey(name, DateTime.Today));
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
