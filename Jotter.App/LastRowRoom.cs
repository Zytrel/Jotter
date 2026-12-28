using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Jotter.App;

/// <summary>
/// The list of notes runs on below the record button; room under its last entry lets that one scroll past the button.
/// The room belongs to the entry because the list scrolls through its panel: a padding or margin around that would cut the
/// visible part short instead of moving with the entries.
/// Without the button (no microphone) there is no room either; the list's Tag holds the button's Visibility.
/// Values: the entry, its list, that Tag, and the list's Items.Count, which only makes this ask again when the list changes.
/// </summary>
public sealed class LastRowRoom : IMultiValueConverter
{
    /// <summary>The button with its ring (60 and 18 below it) and a little air.</summary>
    public const double Height = 92;
    public static readonly LastRowRoom Margin = new();

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [string name, ListBox { Items: { Count: > 0 } items }, Visibility.Visible, ..] && name.Equals(items[^1]) ? new Thickness(0, 0, 0, Height) : new Thickness(0);

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
