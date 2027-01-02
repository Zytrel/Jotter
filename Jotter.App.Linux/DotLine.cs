using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Jotter.App;

/// <summary>
/// Lines up its children with a dot between them and wraps where the room ends. A dot is only drawn between two children on the
/// same row, so no row begins or ends with one. Which dots are needed is settled in the same layout pass as the rows: nothing
/// flickers while the window is being resized.
/// </summary>
public sealed class DotLine : Panel
{
    const string Dot = "  ·  ";

    public static readonly StyledProperty<IBrush?> DotBrushProperty = AvaloniaProperty.Register<DotLine, IBrush?>(nameof(DotBrush), Brushes.Gray);
    public IBrush? DotBrush { get => GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }

    /// <summary>A child that belongs to the one before it: no dot between them, and it never starts a row.</summary>
    public static readonly AttachedProperty<bool> JoinedProperty = AvaloniaProperty.RegisterAttached<DotLine, Control, bool>("Joined");
    public static bool GetJoined(Control child) => child.GetValue(JoinedProperty);
    public static void SetJoined(Control child, bool value) => child.SetValue(JoinedProperty, value);

    /// <summary>A child that only keeps its room: it is not seen and gets no dot.</summary>
    public static readonly AttachedProperty<bool> UnseenProperty = AvaloniaProperty.RegisterAttached<DotLine, Control, bool>("Unseen");
    public static bool GetUnseen(Control child) => child.GetValue(UnseenProperty);
    public static void SetUnseen(Control child, bool value) => child.SetValue(UnseenProperty, value);

    static DotLine()
    {
        DotBrushProperty.Changed.AddClassHandler<DotLine>((l, _) => l.layer.InvalidateVisual());
        AffectsParentMeasure<DotLine>(JoinedProperty);
        UnseenProperty.Changed.AddClassHandler<Control>((c, e) => { (c.Opacity, c.IsHitTestVisible) = (bool)e.NewValue! ? (0, false) : (1, true); (c.Parent as Control)?.InvalidateArrange(); });
    }

    sealed class Row
    {
        /// <summary>The children, each with those joined to it.</summary>
        public readonly List<List<Control>> Items = [];
        public double Width, Height;
    }

    List<Row> rows = [];
    List<Point> dots = [];

    /// <summary>The number of rows, and where the dots stand (for the tests).</summary>
    internal int RowCount => rows.Count;
    internal IReadOnlyList<Point> Dots => dots;

    FormattedText DotText() => new(Dot, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), TextElement.GetFontStyle(this), TextElement.GetFontWeight(this)), TextElement.GetFontSize(this), DotBrush);

    protected override Size MeasureOverride(Size available)
    {
        var gap = DotText().WidthIncludingTrailingWhitespace;
        var items = new List<List<Control>>();
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            if (GetJoined(child) && items.Count > 0) items[^1].Add(child); else items.Add([child]);
        }
        rows = [];
        foreach (var item in items)
        {
            double joined = 0;
            foreach (var child in item.Skip(1)) { child.Measure(Size.Infinity); joined += child.DesiredSize.Width; }
            item[0].Measure(new Size(Math.Max(0, available.Width - joined), double.PositiveInfinity));
            var (width, height) = (item[0].DesiredSize.Width + joined, item.Max(c => c.DesiredSize.Height));
            // A line inside this one that needs more than one row starts on a row of its own, not beside what stands before it.
            var beside = rows.Count > 0 && rows[^1].Width + gap + width <= available.Width && !Wrapped(item[0]);
            if (!beside) rows.Add(new Row());
            var row = rows[^1];
            row.Items.Add(item);
            row.Width += width + (beside ? gap : 0);
            row.Height = Math.Max(row.Height, height);
        }
        return rows.Count == 0 ? default : new Size(Math.Min(rows.Max(r => r.Width), available.Width), rows.Sum(r => r.Height));
    }

    static bool Wrapped(Control item) => item is DotLine { RowCount: > 1 } || item is Grid grid && grid.Children.OfType<DotLine>().Any(Wrapped);

    protected override Size ArrangeOverride(Size final)
    {
        var text = DotText();
        var next = new List<Point>();
        double y = 0;
        foreach (var row in rows)
        {
            double x = 0;
            foreach (var item in row.Items)
            {
                if (x > 0)
                {
                    if (!GetUnseen(item[0])) next.Add(new Point(x, y + (row.Height - text.Height) / 2));
                    x += text.WidthIncludingTrailingWhitespace;
                }
                foreach (var child in item)
                {
                    var size = child.DesiredSize;
                    child.Arrange(new Rect(x, y + (row.Height - size.Height) / 2, size.Width, size.Height));
                    x += size.Width;
                }
            }
            y += row.Height;
        }
        if (!next.SequenceEqual(dots))
        {
            dots = next;
            layer.InvalidateVisual();   // drawn at the end of this same pass
        }
        layer.Measure(final);
        layer.Arrange(new Rect(final));
        return final;
    }

    /// <summary>A panel cannot draw by itself: the dots are drawn by a layer behind its children.</summary>
    sealed class DotLayer : Control
    {
        public override void Render(DrawingContext dc)
        {
            if (Parent is not DotLine line || line.dots.Count == 0) return;
            var text = line.DotText();
            foreach (var dot in line.dots) dc.DrawText(text, dot);
        }
    }

    readonly DotLayer layer = new() { IsHitTestVisible = false };

    public DotLine()
    {
        ((ISetLogicalParent)layer).SetParent(this);
        VisualChildren.Insert(0, layer);
    }
}
