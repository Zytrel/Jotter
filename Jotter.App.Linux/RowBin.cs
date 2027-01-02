using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Jotter.App;

/// <summary>
/// The room of the bin in a list entry. A note without a star keeps it (the bin shows while the mouse is over the entry); a
/// starred note never shows a bin, so its room closes and the star sits at the right edge.
/// The room only opens or closes while the mouse is away from the entry: a star set or removed with a click stays under the
/// mouse, and a second click at the same place can never hit a bin that just appeared there.
/// </summary>
public static class RowBin
{
    const double Room = 24;

    /// <summary>Set on the bin of a list entry: its room and visibility follow the star and the mouse.</summary>
    public static readonly AttachedProperty<bool> FollowsRowProperty = AvaloniaProperty.RegisterAttached<Control, bool>("FollowsRow", typeof(RowBin));
    public static bool GetFollowsRow(Control c) => c.GetValue(FollowsRowProperty);
    public static void SetFollowsRow(Control c, bool value) => c.SetValue(FollowsRowProperty, value);

    /// <summary>Whether the bin has its room right now.</summary>
    public static readonly AttachedProperty<bool> RoomOpenProperty = AvaloniaProperty.RegisterAttached<Control, bool>("RoomOpen", typeof(RowBin), true);
    public static bool GetRoomOpen(Control c) => c.GetValue(RoomOpenProperty);

    static readonly AttachedProperty<ListBoxItem?> RowProperty = AvaloniaProperty.RegisterAttached<Control, ListBoxItem?>("Row", typeof(RowBin));

    static RowBin() => FollowsRowProperty.Changed.AddClassHandler<Control>((bin, e) =>
    {
        if (e.NewValue is not true) return;
        bin.AttachedToVisualTree += (_, _) =>
        {
            if (bin.GetValue(RowProperty) is not { } row)
            {
                if (bin.FindAncestorOfType<ListBoxItem>() is not { } found) return;
                row = found;
                bin.SetValue(RowProperty, row);
                row.PropertyChanged += (_, p) => { if (p.Property == InputElement.IsPointerOverProperty && bin.GetValue(RowProperty) == row) Update(bin, row); };
            }
            Update(bin, row, first: true);
        };
        // A redraw of the entry hands its name over again: the star may have changed. Another name: the entry is used for another note.
        string? shown = null;
        bin.DataContextChanged += (_, _) =>
        {
            if (bin.DataContext is not string name || bin.GetValue(RowProperty) is not { } row) return;
            var other = name != shown;
            shown = name;
            Update(bin, row, first: other);
        };
    });

    static void Update(Control bin, ListBoxItem row, bool first = false)
    {
        if (bin.DataContext is not string name) return;   // between two names during a redraw
        var starred = NoteRows.IsStarred(name);
        var over = row.IsPointerOver;
        var open = GetRoomOpen(bin);
        if (!over || first) open = !starred;   // with the mouse over the entry, the room stays as it is
        bin.SetValue(RoomOpenProperty, open);
        DotLine.SetUnseen(bin, !(open && over && !starred));
        Motion.To(bin, Layoutable.WidthProperty, open ? Room : 0, Motion.Short, animate: !first);
    }
}
