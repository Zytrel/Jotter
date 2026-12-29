using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// A soft tone behind the passage of the transcript that is being played. Lies behind the text box, like
/// <see cref="TranscriptMarks"/>, and takes nothing from it: selecting, typing and the dotted lines work as before.
/// </summary>
public sealed class HeardMark : FrameworkElement
{
    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(HeardMark),
        new FrameworkPropertyMetadata(Brushes.Goldenrod, (d, _) => ((HeardMark)d).Draw()));
    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    const double Tone = 0.24;

    readonly DrawingVisual drawing = new();
    TextBox? box;
    TextPassage? passage;
    List<Rect> lines = [];

    public HeardMark()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        AddVisualChild(drawing);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => drawing;

    /// <summary>The areas that carry the tone (for the tests).</summary>
    internal IReadOnlyList<Rect> Lines => lines;

    public void Attach(TextBox textBox)
    {
        box = textBox;
        box.LayoutUpdated += (_, _) => { if (passage != null) Place(); };
    }

    /// <summary>
    /// Marks this passage; null marks nothing. The text scrolls along as long as the passage before was in view: someone who
    /// scrolled away to read elsewhere is left alone until the recording jumps.
    /// </summary>
    public void Show(TextPassage? next)
    {
        if (next == passage || box == null) return;
        var before = passage;
        passage = next;
        if (next is not { } p) { Take([]); return; }
        var goesOn = before is { } b && p.Start >= b.End && p.Start - b.End <= 10;
        if (!goesOn || lines.Any(InView)) Reveal(p);
        placedIn = null;
        Place();
    }

    bool InView(Rect line) => line.Bottom > 0 && line.Top < box!.ViewportHeight;

    void Reveal(TextPassage p)
    {
        if (p.End > box!.Text.Length) return;
        var (first, last) = (box.GetRectFromCharacterIndex(p.Start), box.GetRectFromCharacterIndex(p.End - 1, true));
        if (first.IsEmpty || last.IsEmpty || first.Top >= 0 && last.Bottom <= box.ViewportHeight) return;
        box.ScrollToVerticalOffset(Math.Max(0, box.VerticalOffset + first.Top - box.ViewportHeight / 4));
    }

    readonly record struct Scene(TextPassage Passage, double Width, double Height, double FontSize, double Down, double ExtentHeight, double ViewWidth);
    Scene? placedIn;
    long askedAt;

    // As for the dotted lines: this runs with every layout pass of the window, and asking the box for letters is not free.
    void Place()
    {
        if (box == null || passage is not { } p || !box.IsVisible) return;
        var scene = new Scene(p, box.ActualWidth, box.ActualHeight, box.FontSize, box.VerticalOffset, box.ExtentHeight, box.ViewportWidth);
        var now = Environment.TickCount64;
        if (scene == placedIn && now - askedAt < 250) return;
        (placedIn, askedAt) = (scene, now);
        var text = box.Text;
        if (p.End > text.Length) { Take([]); return; }   // the text is being replaced: the next passage fits it
        var (first, last) = (box.GetRectFromCharacterIndex(p.Start), box.GetRectFromCharacterIndex(p.End - 1, true));
        Take(first.IsEmpty || last.IsEmpty || last.Bottom < 0 || first.Top > box.ActualHeight ? [] : TextLines.Of(box, text, p.Start, p.End, first, last));
    }

    void Take(List<Rect> next)
    {
        if (next.SequenceEqual(lines)) return;
        lines = next;
        Draw();
    }

    void Draw()
    {
        using var dc = drawing.RenderOpen();
        dc.PushOpacity(Tone);
        foreach (var line in lines) dc.DrawRoundedRectangle(Brush, null, new Rect(line.Left - 4, line.Top, line.Width + 8, line.Height), 4, 4);
        dc.Pop();
    }
}
