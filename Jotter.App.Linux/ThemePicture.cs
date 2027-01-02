using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The app in small in the colors of one theme: a title, a new note with its waveform, a switch and the record button. The same
/// drawing as in the Android app (ThemeChoice.kt). "System" is both: light at the top left, dark at the bottom right.
/// </summary>
public sealed class ThemePicture : Control
{
    const double Corner = 12;
    static readonly double[] Levels = [0.35, 0.7, 1, 0.55, 0.85, 0.4, 0.65, 0.95, 0.5];

    sealed record Sample(IBrush Page, IBrush Card, IBrush Ink, IBrush Muted, IBrush Primary, IBrush Fill, IBrush OnFill, IBrush Secondary);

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
        var all = Look.Dictionaries(theme, own).Reverse().ToList();   // the later ones win
        IBrush Get(string key) => (IBrush)all.First(d => d.ContainsKey(key))[key]!;
        return new(Get("Bg"), Get("Hover"), Get("Text"), Get("Muted"), Get("Primary"), Get("PrimaryFill"), Get("OnPrimaryFill"), Get("Secondary"));
    }

    public override void Render(DrawingContext dc)
    {
        var area = new Rect(Bounds.Size);
        using var round = dc.PushClip(new RoundedRect(area, Corner));
        Draw(dc, first);
        if (theme != AppTheme.System) return;
        using var half = dc.PushGeometryClip(new PolylineGeometry([area.TopRight, area.BottomRight, area.BottomLeft], isFilled: true));
        Draw(dc, second);
    }

    void Draw(DrawingContext dc, Sample s)
    {
        const double left = 9;
        var width = Bounds.Width - 2 * left;
        void Bar(IBrush brush, double x, double y, double w, double h, double opacity = 1)
        {
            using (dc.PushOpacity(opacity)) dc.DrawRectangle(brush, null, new RoundedRect(new Rect(x, y, w, h), Math.Min(w, h) / 2));
        }

        dc.FillRectangle(s.Page, new Rect(Bounds.Size));
        Bar(s.Ink, left, 9, width * 0.42, 4);
        dc.DrawRectangle(s.Card, null, new RoundedRect(new Rect(left - 2, 18, width + 4, 22), 6));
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
        var (x, y) = (Bounds.Width - left - 8, 54.0);
        const double r = 8.5;
        if (Look.IsModern) dc.DrawRectangle(s.Fill, null, new RoundedRect(new Rect(x - r, y - r, 2 * r, 2 * r), r * 0.58));
        else dc.DrawEllipse(s.Fill, null, new Point(x, y), r, r);
        Bar(s.OnFill, x - 1.5, y - 4, 3, 6);
        Bar(s.OnFill, x - 3, y + 3, 6, 1.2);
    }
}
