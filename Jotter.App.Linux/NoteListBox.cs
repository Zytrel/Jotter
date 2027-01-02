using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Jotter.App;

/// <summary>
/// The list of notes, by day. Avalonia has no groups in a list: the heading of a day is drawn by the entry that is the first of
/// it. Which entry that is, which corners are round (look "Modern": the entries of a day are one card) and the room below the last
/// entry are settled here for the entries on screen, after every change of the list.
/// </summary>
public sealed class NoteListBox : ListBox
{
    /// <summary>The record button with its ring (60 and 18 below it) and a little air: the last entry can be scrolled past it.</summary>
    public const double RecordRoom = 92;
    public const double CardRadius = 18;

    public static readonly AttachedProperty<string?> HeadingProperty = AvaloniaProperty.RegisterAttached<NoteListBox, ListBoxItem, string?>("Heading");
    public static string? GetHeading(ListBoxItem row) => row.GetValue(HeadingProperty);
    public static void SetHeading(ListBoxItem row, string? value) => row.SetValue(HeadingProperty, value);
    public static readonly AttachedProperty<CornerRadius> CornersProperty = AvaloniaProperty.RegisterAttached<NoteListBox, ListBoxItem, CornerRadius>("Corners");
    public static CornerRadius GetCorners(ListBoxItem row) => row.GetValue(CornersProperty);
    public static void SetCorners(ListBoxItem row, CornerRadius value) => row.SetValue(CornersProperty, value);

    bool recordButton = true;
    /// <summary>The record button floats over the end of the list (a microphone is there).</summary>
    public bool HasRecordButton { get => recordButton; set { if (recordButton != value) { recordButton = value; Place(); } } }

    protected override Type StyleKeyOverride => typeof(ListBox);

    public NoteListBox()
    {
        ContainerPrepared += (_, e) => { if (e.Container is ListBoxItem row) Place(row, e.Index); };
        ContainerIndexChanged += (_, e) => { if (e.Container is ListBoxItem row) Place(row, e.NewIndex); };
    }

    public IEnumerable<ListBoxItem> Rows => GetRealizedContainers().OfType<ListBoxItem>();

    /// <summary>Settles heading, corners and room again for all entries on screen.</summary>
    public void Place()
    {
        foreach (var row in Rows.ToList()) Place(row, IndexFromContainer(row));
    }

    void Place(ListBoxItem row, int at)
    {
        if (at < 0 || at >= ItemCount) return;
        var day = Day(at);
        bool first = at == 0 || Day(at - 1) != day, last = at == ItemCount - 1 || Day(at + 1) != day;
        SetHeading(row, first ? Strings.Get(day) : null);
        SetCorners(row, Corners(first, last));
        row.Margin = new Thickness(0, 0, 0, at == ItemCount - 1 && recordButton ? RecordRoom : 0);
    }

    public static CornerRadius Corners(bool first, bool last) => new(first ? CardRadius : 0, first ? CardRadius : 0, last ? CardRadius : 0, last ? CardRadius : 0);

    string Day(int at) => NoteRows.DayKey(Items[at] as string ?? "", DateTime.Today);
}

/// <summary>The corner of a ring 4 px around a button with round corners.</summary>
public sealed class RingCorner : IValueConverter
{
    public static readonly RingCorner Of = new();
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is CornerRadius c ? new CornerRadius(c.TopLeft + 4) : new CornerRadius(0);
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
