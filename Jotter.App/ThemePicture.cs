using System.Windows;
using System.Windows.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The app in small in the colors of one theme: a title, a new note with its waveform, a switch and the record button. The same
/// drawing as in the Android app (ThemeChoice.kt). "System" is both: light at the top left, dark at the bottom right.
/// </summary>
public sealed class ThemePicture : FrameworkElement
{
    const double Corner = 12;
    static readonly double[] Levels = [0.35, 0.7, 1, 0.55, 0.85, 0.4, 0.65, 0.95, 0.5];

    sealed record Sample(Brush Page, Brush Card, Brush Ink, Brush Muted, Brush Primary, Brush Fill, Brush OnFill, Brush Secondary);

    readonly string theme;
    Sample first, second;

    public ThemePicture(string theme, AppColors own)
    {
        this.theme = theme;
        Height = 68;
        (first, second) = Samples(own);
    }

    /// <summary>Other colors of the theme "Custom".</summary>
    public void Show(AppColors own)
    {
        (first, second) = Samples(own);
        InvalidateVisual();
    }

    (Sample, Sample) Samples(AppColors own) => theme == AppTheme.System ? (Of(AppTheme.Light, own), Of(AppTheme.Dark, own)) : (Of(theme, own), Of(theme, own));

    static Sample Of(string theme, AppColors own)
    {
        var brushes = new ResourceDictionary();
        foreach (var dict in Theme.Dictionaries(theme, own)) brushes.MergedDictionaries.Add(dict);
        Brush Get(string key) => (Brush)brushes[key];
        return new(Get("Bg"), Get("Hover"), Get("Text"), Get("Muted"), Get("Primary"), Get("PrimaryFill"), Get("OnPrimaryFill"), Get("Secondary"));
    }

    protected override void OnRender(DrawingContext dc)
    {
        var area = new Rect(RenderSize);
        dc.PushClip(new RectangleGeometry(area, Corner, Corner));
        Draw(dc, first);
        if (theme == AppTheme.System)
        {
            var half = new StreamGeometry();
            using (var g = half.Open())
            {
                g.BeginFigure(area.TopRight, isFilled: true, isClosed: true);
                g.PolyLineTo([area.BottomRight, area.BottomLeft], isStroked: false, isSmoothJoin: false);
            }
            dc.PushClip(half);
            Draw(dc, second);
            dc.Pop();
        }
        dc.Pop();
    }

    void Draw(DrawingContext dc, Sample s)
    {
        const double left = 9;
        var width = ActualWidth - 2 * left;
        void Bar(Brush brush, double x, double y, double w, double h, double opacity = 1)
        {
            dc.PushOpacity(opacity);
            dc.DrawRoundedRectangle(brush, null, new Rect(x, y, w, h), Math.Min(w, h) / 2, Math.Min(w, h) / 2);
            dc.Pop();
        }

        dc.DrawRectangle(s.Page, null, new Rect(RenderSize));
        Bar(s.Ink, left, 9, width * 0.42, 4);
        dc.DrawRoundedRectangle(s.Card, null, new Rect(left - 2, 18, width + 4, 22), 6, 6);
        dc.DrawEllipse(s.Secondary, null, new Point(left + 4, 24.5), 2, 2);
        Bar(s.Ink, left + 9, 23, width * 0.5, 3, 0.85);
        // The waveform: the first part is played.
        const int bars = 14;
        var step = (width - 6) / bars;
        for (var i = 0; i < bars; i++)
        {
            var h = Levels[i % Levels.Length] * 7;
            var played = i < bars * 0.55;
            Bar(played ? s.Secondary : s.Muted, left + 3 + i * step, 33.5 - h / 2, 2, h, played ? 1 : 0.55);
        }
        // The switch, turned on.
        Bar(s.Primary, left, 49, 18, 10, 0.35);
        dc.DrawEllipse(s.Primary, null, new Point(left + 13, 54), 3.6, 3.6);
        var (x, y) = (ActualWidth - left - 8, 54.0);
        const double r = 8.5;
        if (Theme.IsModern) dc.DrawRoundedRectangle(s.Fill, null, new Rect(x - r, y - r, 2 * r, 2 * r), r * 0.58, r * 0.58);
        else dc.DrawEllipse(s.Fill, null, new Point(x, y), r, r);
        Bar(s.OnFill, x - 1.5, y - 4, 3, 6);
        Bar(s.OnFill, x - 3, y + 3, 6, 1.2);
    }
}
