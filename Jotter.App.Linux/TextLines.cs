using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;

namespace Jotter.App;

/// <summary>
/// Where a part of the text of a text box stands on screen: one area per line, from its first to its last letter there (the
/// space a line wraps at stays outside) and as high as the letters, in the coordinates of the box.
/// </summary>
static class TextLines
{
    public static TextPresenter? PresenterOf(TextBox box) => box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();

    /// <summary>How far the letters reach up from the line they stand on, and the height of their area without the room between the lines.</summary>
    public static (double Baseline, double Height) Letters(TextBox box)
    {
        var metrics = new Avalonia.Media.Typeface(box.FontFamily, box.FontStyle, box.FontWeight).GlyphTypeface.Metrics;
        var size = box.FontSize / metrics.DesignEmHeight;
        return (-metrics.Ascent * size, (metrics.Descent - metrics.Ascent) * size);
    }

    /// <summary>Empty while the box is not drawn yet or the part does not lie within its text.</summary>
    public static List<Rect> Of(TextBox box, int start, int end)
    {
        var text = box.Text ?? "";
        if (start < 0 || end > text.Length || end <= start || PresenterOf(box) is not { } presenter || presenter.TranslatePoint(default, box) is not { } at) return [];
        var lines = new List<Rect>();
        var (ascent, height) = Letters(box);
        double top = 0;
        foreach (var line in presenter.TextLayout.TextLines)
        {
            if (line.FirstTextSourceIndex >= end) break;
            var above = top;
            top += line.Height;
            var (from, to) = (Math.Max(start, line.FirstTextSourceIndex), Math.Min(end, line.FirstTextSourceIndex + line.Length));
            while (from < to && char.IsWhiteSpace(text[from])) from++;
            while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
            if (from >= to) continue;
            var parts = presenter.TextLayout.HitTestTextRange(from, to - from).ToList();
            if (parts.Count == 0) continue;
            var all = parts.Aggregate((a, b) => a.Union(b));
            if (all.Width > 0) lines.Add(new Rect(all.X, above + line.Baseline - ascent, all.Width, height).Translate(at));
        }
        return lines;
    }
}
