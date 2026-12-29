using System.Windows;
using System.Windows.Controls;

namespace Jotter.App;

/// <summary>
/// Where a part of the text of a text box stands on screen: one area per line, from its first to its last letter there (the
/// space a line wraps at stays outside).
/// </summary>
static class TextLines
{
    /// <param name="first">The place of the first letter.</param>
    /// <param name="last">The place of the last letter (its end).</param>
    public static List<Rect> Of(TextBox box, string text, int start, int end, Rect first, Rect last)
    {
        var lines = new List<Rect>();
        if (LineByLine(box, text, start, end, first, last, lines)) return lines;
        lines.Clear();
        LetterByLetter(box, text, start, end, first, lines);
        return lines;
    }

    static void Add(List<Rect> lines, Rect from, Rect to)
    {
        if (!to.IsEmpty && to.X > from.X) lines.Add(new Rect(from.X, from.Y, to.X - from.X, from.Height));
    }

    static bool SameLine(Rect a, Rect b) => Math.Abs(a.Top - b.Top) <= 1;

    // Most passages stand on one line: begin and end say it all. In one that wraps, the first letter of the next line is found
    // by halving, because a letter further on never stands higher. False when a letter in between has no place yet.
    static bool LineByLine(TextBox box, string text, int start, int stop, Rect from, Rect last, List<Rect> lines)
    {
        var c = start;
        while (true)
        {
            var (on, next, onNext) = (c, stop, Rect.Empty);   // the last letter known on this line, the first known on another one
            if (!SameLine(last, from))
            {
                next = stop - 1;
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
                var to = end == stop - 1 ? last : box.GetRectFromCharacterIndex(end, true);
                if (to.IsEmpty) return false;
                Add(lines, from, to);
            }
            var begin = next;
            while (begin < stop && char.IsWhiteSpace(text[begin])) begin++;
            if (begin >= stop) return true;
            if (begin <= c) return false;   // the box gave places that fit no order of lines
            from = begin == next && !onNext.IsEmpty ? onNext : box.GetRectFromCharacterIndex(begin);
            if (from.IsEmpty) return false;
            c = begin;
        }
    }

    // The same, asking every letter: also right where some letters have no place yet.
    static void LetterByLetter(TextBox box, string text, int start, int end, Rect first, List<Rect> lines)
    {
        var (from, to) = (first, first);
        for (var c = start; c < end; c++)
        {
            if (char.IsWhiteSpace(text[c])) continue;
            var left = box.GetRectFromCharacterIndex(c);
            if (left.IsEmpty) continue;
            if (!SameLine(left, from)) { Add(lines, from, to); from = left; }
            to = box.GetRectFromCharacterIndex(c, true);
        }
        Add(lines, from, to);
    }
}
