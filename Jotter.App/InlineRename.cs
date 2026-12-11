using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Jotter.Core;

namespace Jotter.App;

/// <summary>State and converters for renaming a note's title directly in the notes list.</summary>
public sealed class InlineRename : IValueConverter
{
    /// <summary>The note whose title is being edited, or null.</summary>
    public static string? Current { get; set; }

    public static readonly InlineRename Editing = new(Mode.Editing);
    public static readonly InlineRename NotEditing = new(Mode.NotEditing);
    public static readonly InlineRename Prefix = new(Mode.Prefix);

    enum Mode { Editing, NotEditing, Prefix }
    readonly Mode mode;
    InlineRename(Mode mode) => this.mode = mode;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var name = value as string;
        var editing = name != null && name == Current;
        switch (mode)
        {
            case Mode.Editing: return editing ? Visibility.Visible : Visibility.Collapsed;
            case Mode.NotEditing: return editing ? Visibility.Collapsed : Visibility.Visible;
            default:
                // The fixed part in front of the title ("2026-12-03 0505h (2) - "); empty for notes without a date part.
                if (name == null || !editing || !NoteNaming.IsAlreadyNamed(name)) return "";
                var title = NoteNaming.TitleOf(name);
                return name.EndsWith(title, StringComparison.Ordinal) ? name[..^title.Length] : "";
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
