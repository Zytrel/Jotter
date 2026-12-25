using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jotter.Desktop;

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
    public static readonly DependencyProperty FollowsRowProperty =
        DependencyProperty.RegisterAttached("FollowsRow", typeof(bool), typeof(RowBin), new PropertyMetadata(false, FollowsRowChanged));
    public static bool GetFollowsRow(DependencyObject d) => (bool)d.GetValue(FollowsRowProperty);
    public static void SetFollowsRow(DependencyObject d, bool value) => d.SetValue(FollowsRowProperty, value);

    /// <summary>Whether the bin has its room right now.</summary>
    public static readonly DependencyProperty RoomOpenProperty =
        DependencyProperty.RegisterAttached("RoomOpen", typeof(bool), typeof(RowBin), new PropertyMetadata(true));
    public static bool GetRoomOpen(DependencyObject d) => (bool)d.GetValue(RoomOpenProperty);

    static readonly DependencyProperty RowProperty =
        DependencyProperty.RegisterAttached("Row", typeof(ListBoxItem), typeof(RowBin));

    static void FollowsRowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement bin || e.NewValue is not true) return;
        bin.Loaded += (_, _) =>
        {
            if (bin.GetValue(RowProperty) is not ListBoxItem row)
            {
                if (RowOf(bin) is not { } found) return;
                row = found;
                bin.SetValue(RowProperty, row);
                row.MouseEnter += (_, _) => Update(bin, row);
                row.MouseLeave += (_, _) => Update(bin, row);
            }
            Update(bin, row, first: true);
        };
        // A redraw of the entry hands its name over again: the star may have changed.
        bin.DataContextChanged += (_, _) => { if (bin.GetValue(RowProperty) is ListBoxItem row) Update(bin, row); };
    }

    static void Update(FrameworkElement bin, ListBoxItem row, bool first = false)
    {
        if (bin.DataContext is not string name) return;   // between two names during a redraw
        var starred = NoteRows.IsStarred(name);
        var over = row.IsMouseOver;
        var open = GetRoomOpen(bin);
        if (!over || first) open = !starred;   // with the mouse over the entry, the room stays as it is
        bin.SetValue(RoomOpenProperty, open);
        bin.Visibility = open && over && !starred ? Visibility.Visible : Visibility.Hidden;
        SoftMove.To(bin, FrameworkElement.WidthProperty, open ? Room : 0, SoftMove.Time, animate: !first);
    }

    static ListBoxItem? RowOf(DependencyObject d)
    {
        for (var p = VisualTreeHelper.GetParent(d); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is ListBoxItem row) return row;
        return null;
    }
}
