using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Jotter.App;

/// <summary>Converters for the green "new" dot in the notes list.</summary>
public sealed class UnreadDot : IValueConverter
{
    /// <summary>Set by the main window: is this note still unread?</summary>
    public static Func<string, bool> IsUnread { get; set; } = _ => false;

    public static readonly UnreadDot Visibility = new(false);
    public static readonly UnreadDot Tip = new(true);

    readonly bool tip;
    UnreadDot(bool tip) => this.tip = tip;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var unread = value is string name && IsUnread(name);
        if (tip) return unread ? Strings.Get("NewNote") : null;
        return unread ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
