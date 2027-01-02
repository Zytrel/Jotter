using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// A soft tone behind the passage of the transcript that is being played. Lies behind the text box, like
/// <see cref="TranscriptMarks"/>, and takes nothing from it: selecting, typing and the dotted lines work as before.
/// </summary>
public sealed class HeardMark : Control
{
    public static readonly StyledProperty<IBrush?> BrushProperty = AvaloniaProperty.Register<HeardMark, IBrush?>(nameof(Brush), Brushes.Goldenrod);
    public IBrush? Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    const double Tone = 0.24;

    TextBox? box;
    TextPassage? passage;
    List<Rect> lines = [];

    static HeardMark() => AffectsRender<HeardMark>(BrushProperty);

    public HeardMark()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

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
        Place();
    }

    bool InView(Rect line) => line.Bottom > 0 && line.Top < box!.Bounds.Height;

    void Reveal(TextPassage p)
    {
        var (at, view) = (TextLines.Of(box!, p.Start, p.End), box!.Bounds.Height);
        if (at.Count == 0 || at[0].Top >= 0 && at[^1].Bottom <= view || Scrolling.Of(box) is not { } scroller) return;
        scroller.Offset = scroller.Offset.WithY(Math.Max(0, scroller.Offset.Y + at[0].Top - view / 4));
        box.UpdateLayout();
    }

    void Place()
    {
        if (box == null || passage is not { } p || !box.IsEffectivelyVisible) return;
        Take(TextLines.Of(box, p.Start, p.End).Where(InView).ToList());
    }

    void Take(List<Rect> next)
    {
        if (next.SequenceEqual(lines)) return;
        lines = next;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        if (lines.Count == 0 || box == null) return;
        using var tone = dc.PushOpacity(Tone);
        foreach (var line in lines) dc.DrawRectangle(Brush, null, new RoundedRect(new Rect(line.Left - 4, line.Top, line.Width + 8, line.Height), 4));
    }
}
