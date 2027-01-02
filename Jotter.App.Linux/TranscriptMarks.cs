using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// Makes the corrections in the transcript clickable: a dotted gold line under each marked passage, a soft gold tone behind
/// the one under the mouse, and a click that keeps the correction and removes the mark. Lies behind the text box, which stays
/// a normal text box: dragging, selecting and typing work as before, and an accepted passage is an edit like any other
/// (undo, "Save changes").
/// </summary>
public sealed class TranscriptMarks : Control
{
    public static readonly StyledProperty<IBrush?> LineBrushProperty = AvaloniaProperty.Register<TranscriptMarks, IBrush?>(nameof(LineBrush), Brushes.Goldenrod);
    public IBrush? LineBrush { get => GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    const double HoverOpacity = 0.18, DragDistance = 4;

    /// <summary>One line of a passage on screen; a passage that wraps has several.</summary>
    readonly record struct Piece(int Passage, Rect Area);

    TextBox? box;
    List<UnclearPassage> passages = [];
    List<Piece> pieces = [];
    int hover = -1, pressed = -1;
    Point pressedAt;
    (TextLayout?, Point?, double, List<UnclearPassage>) measured;

    static TranscriptMarks() => AffectsRender<TranscriptMarks>(LineBrushProperty);

    public TranscriptMarks()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    internal IReadOnlyList<UnclearPassage> Passages => passages;
    internal int Hovered => hover;
    /// <summary>The lines under the passages, as they are drawn (for the tests).</summary>
    internal IEnumerable<(int Passage, Rect Area)> Lines => pieces.Select(p => (p.Passage, p.Area));

    /// <summary>How often the text was asked where the passages are (for the tests).</summary>
    internal int Walks { get; private set; }
    /// <summary>The middle of the first line of a passage; null while it is not on screen.</summary>
    internal Point? PointOf(int passage)
    {
        foreach (var p in pieces) if (p.Passage == passage) return p.Area.Center;
        return null;
    }
    internal void Hover(Point at) => SetHover(At(at));

    public void Attach(TextBox textBox)
    {
        box = textBox;
        box.OnText(() => { passages = UnclearPassages.Find(box.Text ?? ""); pressed = -1; SetHover(-1); Place(); });
        // After every layout (typing, scrolling, a new width) the text is where it will be drawn: the lines follow in the same frame.
        box.LayoutUpdated += (_, _) => { if (passages.Count > 0) Place(); };
        box.AddHandler(PointerMovedEvent, (_, e) => SetHover(e.GetCurrentPoint(box).Properties.IsLeftButtonPressed && pressed < 0 ? -1 : At(e.GetPosition(box))), RoutingStrategies.Tunnel);
        box.PointerExited += (_, _) => SetHover(-1);
        box.AddHandler(PointerPressedEvent, (_, e) => { if (e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) Press(e.GetPosition(box), e.ClickCount == 1 && e.KeyModifiers == KeyModifiers.None); }, RoutingStrategies.Tunnel);
        box.AddHandler(PointerReleasedEvent, (_, e) => Release(e.GetPosition(box)), RoutingStrategies.Bubble, handledEventsToo: true);
    }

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
        if (passage < 0 || box == null || box.SelectionStart != box.SelectionEnd || At(at) != passage) return;
        if (Math.Abs(at.X - pressedAt.X) > DragDistance || Math.Abs(at.Y - pressedAt.Y) > DragDistance) return;
        var p = passages[passage];
        (box.SelectionStart, box.SelectionEnd) = (p.Start, p.Start + p.Length);
        box.SelectedText = p.Keep;
        box.CaretIndex = p.Start + p.Keep.Length;
    }

    int At(Point at)
    {
        if (box == null || box.IsReadOnly) return -1;
        foreach (var p in pieces) if (p.Area.Contains(at)) return p.Passage;
        return -1;
    }

    static readonly Cursor Hand = new(StandardCursorType.Hand);

    void SetHover(int passage)
    {
        if (passage == hover) return;
        hover = passage;
        if (hover >= 0) box!.Cursor = Hand; else box!.ClearValue(CursorProperty);
        InvalidateVisual();
    }

    /// <summary>Asks the text box where the passages are now.</summary>
    void Place()
    {
        if (box == null || passages.Count > 0 && !box.IsEffectivelyVisible) return;
        // Nothing moved since the last look: the same text, laid out the same way at the same place.
        var presenter = TextLines.PresenterOf(box);
        var seen = (presenter?.TextLayout, presenter?.TranslatePoint(default, box), box.Bounds.Height, passages);
        if (seen == measured) return;
        measured = seen;
        Walks++;
        var placed = new List<Piece>();
        for (var i = 0; i < passages.Count; i++)
        {
            var lines = TextLines.Of(box, passages[i].Start, passages[i].End);
            if (lines.Count > 0 && lines[0].Top > box.Bounds.Height) break;   // this one and all after it are below
            placed.AddRange(lines.Where(l => l.Bottom > 0).Select(l => new Piece(i, l)));
        }
        if (placed.SequenceEqual(pieces)) return;
        pieces = placed;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (pieces.Count == 0 || box == null) return;
        var pen = new Pen(LineBrush, 2, new DashStyle([0, 2], 0), PenLineCap.Round);
        // Below the letters: a fixed step under the line they stand on.
        var (baseline, height) = TextLines.Letters(box);
        foreach (var p in pieces)
        {
            var y = p.Area.Top + baseline + 5;
            if (p.Passage == hover)
                using (dc.PushOpacity(HoverOpacity)) dc.DrawRectangle(LineBrush, null, new RoundedRect(new Rect(p.Area.Left - 3, p.Area.Top - 1, p.Area.Width + 6, y + 4 - p.Area.Top), 4));
            dc.DrawLine(pen, new Point(p.Area.Left + 1, y), new Point(p.Area.Right - 1, y));
        }
    }
}
