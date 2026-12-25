using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// Makes the corrections in the transcript clickable: a dotted gold line under each marked passage, a soft gold tone behind
/// the one under the mouse, and a click that keeps the correction and removes the mark. Lies behind the text box, which stays
/// a normal text box: dragging, selecting and typing work as before, and an accepted passage is an edit like any other
/// (undo, "Save changes").
/// </summary>
public sealed class TranscriptMarks : FrameworkElement
{
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(TranscriptMarks),
        new FrameworkPropertyMetadata(Brushes.Goldenrod, (d, _) => ((TranscriptMarks)d).Draw()));
    public Brush LineBrush { get => (Brush)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    const double HoverOpacity = 0.18;

    /// <summary>One line of a passage on screen; a passage that wraps has several.</summary>
    readonly record struct Piece(int Passage, Rect Area);

    readonly DrawingVisual drawing = new();
    TextBox? box;
    List<UnclearPassage> passages = [];
    List<Piece> pieces = [];
    (double Scroll, double Width, double Height) laidOut = (-1, 0, 0);
    int hover = -1, pressed = -1;
    Point pressedAt;

    public TranscriptMarks()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        AddVisualChild(drawing);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => drawing;

    internal IReadOnlyList<UnclearPassage> Passages => passages;
    internal int Hovered => hover;

    /// <summary>The middle of the first line of a passage, in the text box.</summary>
    internal Point? PointOf(int passage)
    {
        foreach (var p in pieces)
            if (p.Passage == passage) return new Point(p.Area.Left + p.Area.Width / 2, p.Area.Top + p.Area.Height / 2);
        return null;
    }

    public void Attach(TextBox textBox)
    {
        box = textBox;
        box.TextChanged += (_, _) => { passages = UnclearPassages.Find(box.Text); laidOut.Scroll = -1; hover = pressed = -1; if (passages.Count == 0) Place(); };
        // After every layout (typing, scrolling, a new width) the text is where it will be drawn: the lines follow in the same frame.
        box.LayoutUpdated += (_, _) => { if (passages.Count > 0) Place(); };
        box.IsVisibleChanged += (_, _) => laidOut.Scroll = -1;
        box.PreviewMouseMove += (_, e) => Hover(e.GetPosition(box));
        box.MouseLeave += (_, _) => SetHover(-1);
        // The text box sets its own cursor and marks these events as handled: these handlers run after it all the same.
        box.AddHandler(Mouse.QueryCursorEvent, new QueryCursorEventHandler((_, e) => { if (hover >= 0) { e.Cursor = Cursors.Hand; e.Handled = true; } }), true);
        box.PreviewMouseLeftButtonDown += (_, e) => Press(e.GetPosition(box), e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None);
        box.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) => Release(e.GetPosition(box))), true);
    }

    internal void Hover(Point at) => SetHover(Mouse.LeftButton == MouseButtonState.Pressed && pressed < 0 ? -1 : At(at));

    internal void Press(Point at, bool plain)
    {
        pressed = plain ? At(at) : -1;
        pressedAt = at;
    }

    /// <summary>A click accepts the passage; a drag that began on it selects text as always.</summary>
    internal void Release(Point at)
    {
        var passage = pressed;
        pressed = -1;
        if (passage < 0 || box == null || box.SelectionLength > 0 || At(at) != passage) return;
        if (Math.Abs(at.X - pressedAt.X) > SystemParameters.MinimumHorizontalDragDistance
            || Math.Abs(at.Y - pressedAt.Y) > SystemParameters.MinimumVerticalDragDistance) return;
        var p = passages[passage];
        box.BeginChange();
        try
        {
            box.Select(p.Start, p.Length);
            box.SelectedText = p.Keep;
            box.Select(p.Start + p.Keep.Length, 0);
        }
        finally { box.EndChange(); }
    }

    int At(Point at)
    {
        if (box == null || box.IsReadOnly) return -1;
        foreach (var p in pieces) if (p.Area.Contains(at)) return p.Passage;
        return -1;
    }

    void SetHover(int passage)
    {
        if (passage == hover) return;
        hover = passage;
        Draw();
    }

    /// <summary>Asks the text box where the passages are now; only the lines on screen are looked at.</summary>
    void Place()
    {
        if (box == null || passages.Count > 0 && !box.IsVisible) return;
        var now = (box.VerticalOffset, box.ActualWidth, box.ActualHeight);
        if (passages.Count > 0 && now == laidOut) return;
        laidOut = now;
        pieces = [];
        if (passages.Count > 0)
        {
            var (first, last) = (box.GetFirstVisibleLineIndex(), box.GetLastVisibleLineIndex());
            if (first < 0 || last < 0) { laidOut.Scroll = -1; return; }   // no layout yet: asked again after the next one
            var from = box.GetCharacterIndexFromLineIndex(first);
            var to = box.GetCharacterIndexFromLineIndex(last) + box.GetLineLength(last);
            var text = box.Text;
            for (var i = 0; i < passages.Count; i++)
            {
                var p = passages[i];
                if (p.End <= from) continue;
                if (p.Start >= to) break;
                var (top, bottom) = (box.GetLineIndexFromCharacterIndex(Math.Max(p.Start, from)), box.GetLineIndexFromCharacterIndex(Math.Min(p.End, to) - 1));
                for (var line = top; line <= bottom; line++)
                {
                    var lineStart = box.GetCharacterIndexFromLineIndex(line);
                    var start = Math.Max(p.Start, lineStart);
                    var end = Math.Min(p.End, lineStart + box.GetLineLength(line));
                    while (end > start && char.IsWhiteSpace(text[end - 1])) end--;   // the space a line wraps at
                    if (end <= start) continue;
                    var left = box.GetRectFromCharacterIndex(start);
                    var right = box.GetRectFromCharacterIndex(end - 1, true);
                    if (left.IsEmpty || right.IsEmpty || right.X <= left.X) continue;
                    pieces.Add(new(i, new Rect(left.X, left.Y, right.X - left.X, left.Height)));
                }
            }
        }
        Draw();
    }

    void Draw()
    {
        using var dc = drawing.RenderOpen();
        var pen = new Pen(LineBrush, 2) { DashStyle = new DashStyle([0, 2], 0), DashCap = PenLineCap.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        foreach (var p in pieces)
        {
            if (p.Passage == hover)
            {
                dc.PushOpacity(HoverOpacity);
                dc.DrawRoundedRectangle(LineBrush, null, new Rect(p.Area.Left - 3, p.Area.Top + 1, p.Area.Width + 6, Math.Max(0, p.Area.Height - 2)), 4, 4);
                dc.Pop();
            }
            var y = p.Area.Bottom - 4;
            dc.DrawLine(pen, new Point(p.Area.Left + 1, y), new Point(p.Area.Right - 1, y));
        }
    }
}
