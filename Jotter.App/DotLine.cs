using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Jotter.App;

/// <summary>
/// Lines up its children with a dot between them and wraps where the room ends. A dot is only drawn between two children on the
/// same row, so no row begins or ends with one. Which dots are needed is settled in the same layout pass as the rows: nothing
/// flickers while the window is being resized.
/// </summary>
public sealed class DotLine : Panel
{
    const string Dot = "  ·  ";

    public static readonly DependencyProperty DotBrushProperty = DependencyProperty.Register(nameof(DotBrush), typeof(Brush), typeof(DotLine),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush DotBrush { get => (Brush)GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }

    /// <summary>A child that belongs to the one before it: no dot between them, and it never starts a row.</summary>
    public static readonly DependencyProperty JoinedProperty = DependencyProperty.RegisterAttached("Joined", typeof(bool), typeof(DotLine),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static bool GetJoined(UIElement child) => (bool)child.GetValue(JoinedProperty);
    public static void SetJoined(UIElement child, bool value) => child.SetValue(JoinedProperty, value);

    sealed class Row
    {
        /// <summary>The children, each with those joined to it.</summary>
        public readonly List<List<UIElement>> Items = [];
        public double Width, Height;
    }

    List<Row> rows = [];
    List<Point> dots = [];

    /// <summary>The number of rows, and where the dots stand (for the tests).</summary>
    internal int RowCount => rows.Count;
    internal IReadOnlyList<Point> Dots => dots;

    FormattedText DotText() => new(Dot, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), TextElement.GetFontStyle(this), TextElement.GetFontWeight(this), TextElement.GetFontStretch(this)),
        TextElement.GetFontSize(this), DotBrush, null, TextOptions.GetTextFormattingMode(this), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override Size MeasureOverride(Size available)
    {
        var gap = DotText().WidthIncludingTrailingWhitespace;
        var items = new List<List<UIElement>>();
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (GetJoined(child) && items.Count > 0) items[^1].Add(child); else items.Add([child]);
        }
        rows = [];
        foreach (var item in items)
        {
            double joined = 0;
            foreach (var child in item.Skip(1)) { child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); joined += child.DesiredSize.Width; }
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
        return rows.Count == 0 ? new Size() : new Size(Math.Min(rows.Max(r => r.Width), available.Width), rows.Sum(r => r.Height));
    }

    static bool Wrapped(UIElement item) => item is DotLine { RowCount: > 1 } || item is Grid grid && grid.Children.OfType<DotLine>().Any(Wrapped);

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
                    if (item[0].Visibility == Visibility.Visible) next.Add(new Point(x, y + (row.Height - text.Height) / 2));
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
            InvalidateVisual();   // drawn at the end of this same pass
        }
        return final;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (dots.Count == 0) return;
        var text = DotText();
        foreach (var dot in dots) dc.DrawText(text, dot);
    }
}
