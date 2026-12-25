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
    string text = "";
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
        box.TextChanged += (_, _) => { text = box.Text; passages = UnclearPassages.Find(text); hover = pressed = -1; if (passages.Count == 0) Place(); };
        // After every layout (typing, scrolling, a new width) the text is where it will be drawn: the lines follow in the same frame.
        // Long texts are laid out bit by bit, so nothing short of asking again tells whether a passage has moved.
        box.LayoutUpdated += (_, _) => { if (passages.Count > 0) Place(); };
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

    /// <summary>Where a passage begins and ends in the text box.</summary>
    readonly record struct Ends(Rect First, Rect Last)
    {
        /// <summary>Not laid out yet, or scrolled away above.</summary>
        public bool Hidden => First.IsEmpty || Last.IsEmpty || Last.Bottom < 0;
    }

    /// <summary>What decides where the letters stand in the box.</summary>
    readonly record struct Scene(List<UnclearPassage> Passages, double Width, double Height, double FontSize, FontFamily Font,
        double Across, double Down, double ExtentWidth, double ExtentHeight, double ViewWidth, double ViewHeight);

    Scene? placedIn;
    List<Ends> placedEnds = [];
    long askedAt;

    /// <summary>With nothing changed that is known to move text, the box is still asked this often (milliseconds) whether the passages are where they were.</summary>
    const int AskAgainAfter = 250;

    internal static bool AlwaysWalk;   // TEMPORARY, for one measurement on the CI

    /// <summary>How often the passages were placed anew (for the tests).</summary>
    internal int Walks { get; private set; }

    /// <summary>The lines under the passages, as they are drawn (for the tests).</summary>
    internal IEnumerable<(int Passage, Rect Area)> Lines => pieces.Select(p => (p.Passage, p.Area));

    /// <summary>
    /// Asks the text box where the passages are now. The line functions of the WPF text box (GetCharacterIndexFromLineIndex)
    /// give wrong starts from the third line on, so the box is asked for the places of single letters, and every such answer
    /// costs a good part of a millisecond. This runs after every layout pass of the window, and a recording that plays or
    /// runs causes one with each frame. So nothing is asked while text, size and scroll position are the same (only a few
    /// times a second, in case something else moved the text), and the passages are only placed anew when one of them
    /// begins or ends somewhere else.
    /// </summary>
    void Place()
    {
        if (box == null || passages.Count > 0 && !box.IsVisible) return;
        var scene = new Scene(passages, box.ActualWidth, box.ActualHeight, box.FontSize, box.FontFamily,
            box.HorizontalOffset, box.VerticalOffset, box.ExtentWidth, box.ExtentHeight, box.ViewportWidth, box.ViewportHeight);
        var now = Environment.TickCount64;
        if (!AlwaysWalk && scene == placedIn && now - askedAt < AskAgainAfter) return;
        askedAt = now;
        var ends = new List<Ends>(passages.Count);
        foreach (var p in passages)
        {
            var e = new Ends(box.GetRectFromCharacterIndex(p.Start), box.GetRectFromCharacterIndex(p.End - 1, true));
            ends.Add(e);
            if (!e.Hidden && e.First.Top > box.ActualHeight) break;   // this one and all after it are below
        }
        if (!AlwaysWalk && scene == placedIn && ends.SequenceEqual(placedEnds)) return;
        (placedIn, placedEnds) = (scene, ends);
        Walks++;

        var placed = new List<Piece>();
        for (var i = 0; i < ends.Count; i++)
        {
            if (ends[i].Hidden) continue;
            if (ends[i].First.Top > box.ActualHeight) break;
            var at = placed.Count;
            if (LineByLine(i, ends[i])) continue;
            placed.RemoveRange(at, placed.Count - at);
            LetterByLetter(i, ends[i].First);
        }
        if (placed.SequenceEqual(pieces)) return;
        pieces = placed;
        Draw();

        void Add(int passage, Rect from, Rect to)
        {
            if (!to.IsEmpty && to.X > from.X) placed.Add(new(passage, new Rect(from.X, from.Y, to.X - from.X, from.Height)));
        }

        bool SameLine(Rect a, Rect b) => Math.Abs(a.Top - b.Top) <= 1;

        // One piece per line the passage stands on, from its first to its last letter there (the space a line wraps at stays
        // without a line). Most passages stand on one line: begin and end say it all. In one that wraps, the first letter of
        // the next line is found by halving, because a letter further on never stands higher. False when a letter in between
        // has no place yet.
        bool LineByLine(int passage, Ends e)
        {
            var p = passages[passage];
            var (c, from) = (p.Start, e.First);
            while (true)
            {
                var (on, next, onNext) = (c, p.End, Rect.Empty);   // the last letter known on this line, the first known on another one
                if (!SameLine(e.Last, from))
                {
                    next = p.End - 1;
                    while (next - on > 1)
                    {
                        var middle = (on + next) / 2;
                        var there = box.GetRectFromCharacterIndex(middle);
                        if (there.IsEmpty) return false;
                        if (SameLine(there, from)) on = middle; else (next, onNext) = (middle, there);
                    }
                }
                var end = next - 1;
                while (end >= c && char.IsWhiteSpace(text[end])) end--;
                if (end >= c)
                {
                    var to = end == p.End - 1 ? e.Last : box.GetRectFromCharacterIndex(end, true);
                    if (to.IsEmpty) return false;
                    Add(passage, from, to);
                }
                var begin = next;
                while (begin < p.End && char.IsWhiteSpace(text[begin])) begin++;
                if (begin >= p.End) return true;
                if (begin <= c) return false;   // the box gave places that fit no order of lines
                from = begin == next && !onNext.IsEmpty ? onNext : box.GetRectFromCharacterIndex(begin);
                if (from.IsEmpty) return false;
                c = begin;
            }
        }

        // The same, asking every letter: also right where some letters have no place yet.
        void LetterByLetter(int passage, Rect first)
        {
            var p = passages[passage];
            var (from, to) = (first, first);
            for (var c = p.Start; c < p.End; c++)
            {
                if (char.IsWhiteSpace(text[c])) continue;
                var left = box.GetRectFromCharacterIndex(c);
                if (left.IsEmpty) continue;
                if (!SameLine(left, from)) { Add(passage, from, to); from = left; }
                to = box.GetRectFromCharacterIndex(c, true);
            }
            Add(passage, from, to);
        }
    }

    void Draw()
    {
        using var dc = drawing.RenderOpen();
        var pen = new Pen(LineBrush, 2) { DashStyle = new DashStyle([0, 2], 0), DashCap = PenLineCap.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        // Below the letters: a fixed step under the line they stand on.
        var baseline = box == null ? 0 : box.FontFamily.Baseline * box.FontSize;
        foreach (var p in pieces)
        {
            var y = p.Area.Top + baseline + 5;
            if (p.Passage == hover)
            {
                dc.PushOpacity(HoverOpacity);
                dc.DrawRoundedRectangle(LineBrush, null, new Rect(p.Area.Left - 3, p.Area.Top - 1, p.Area.Width + 6, y + 4 - p.Area.Top), 4, 4);
                dc.Pop();
            }
            dc.DrawLine(pen, new Point(p.Area.Left + 1, y), new Point(p.Area.Right - 1, y));
        }
    }
}
