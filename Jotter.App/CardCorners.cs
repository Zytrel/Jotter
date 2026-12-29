using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Jotter.App;

/// <summary>
/// Look "Modern": the entries of a day stand together as one card, so only its first entry is round at the top and only its last
/// one at the bottom. Values: the entry, its list, and the list's Items.Count, which only makes this ask again when the list changes.
/// </summary>
public sealed class CardCorners : IMultiValueConverter
{
    public const double Radius = 18;
    public static readonly CardCorners OfEntry = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [string name, ListBox list, ..]) return new CornerRadius(0);
        var (items, at) = (list.Items, list.Items.IndexOf(name));
        if (at < 0) return new CornerRadius(0);
        var day = Day(name);
        return Of(first: at == 0 || Day(items[at - 1]) != day, last: at == items.Count - 1 || Day(items[at + 1]) != day);
    }

    public static CornerRadius Of(bool first, bool last) => new(first ? Radius : 0, first ? Radius : 0, last ? Radius : 0, last ? Radius : 0);

    static string Day(object? entry) => NoteRows.DayKey(entry as string ?? "", DateTime.Today);

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
