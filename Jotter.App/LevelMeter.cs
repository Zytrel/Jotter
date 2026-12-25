using System.Windows;
using System.Windows.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The waveform of a running recording: bars like the player's, newest at the right, running to the left evenly
/// (<see cref="LiveWave"/>). Where nothing was recorded yet, the bars are low and grey.
/// It draws only while it moves and can be seen, with brushes that are built once, and at most about 60 times a second.
/// </summary>
public sealed class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty QuietBrushProperty = DependencyProperty.Register(nameof(QuietBrush), typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LoudBrushProperty = DependencyProperty.Register(nameof(LoudBrush), typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(Brushes.Gold, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty EmptyBrushProperty = DependencyProperty.Register(nameof(EmptyBrush), typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush QuietBrush { get => (Brush)GetValue(QuietBrushProperty); set => SetValue(QuietBrushProperty, value); }
    public Brush LoudBrush { get => (Brush)GetValue(LoudBrushProperty); set => SetValue(LoudBrushProperty, value); }
    /// <summary>The bars where nothing was recorded yet.</summary>
    public Brush EmptyBrush { get => (Brush)GetValue(EmptyBrushProperty); set => SetValue(EmptyBrushProperty, value); }

    const double Step = WaveformView.Step, Gap = WaveformView.Gap;

    readonly LiveWave wave = new();
    float[] levels = [];
    int count;
    bool moving; public static double MinFrame = 0.012; public static int Drawn;
    /// <summary>It draws frames at the moment.</summary>
    internal bool Moving => moving;
    TimeSpan last;

    public LevelMeter() => IsVisibleChanged += (_, _) => { if (!IsVisible) Rest(); };

    int Bars => (int)Math.Ceiling(ActualWidth / Step);

    /// <summary>
    /// Shows these levels (0 to 1, newest last), the last ones of <paramref name="newCount"/> since the start. Without
    /// <paramref name="animate"/> the bars go to their new places at once.
    /// </summary>
    public void Show(float[] newLevels, int newCount, bool animate)
    {
        if (newCount == count) return;   // paused: the bars run out and stand still
        (levels, count) = (newLevels, newCount);
        if (!animate || !IsVisible)
        {
            Rest();
            wave.Jump(count, levels, Bars);
            InvalidateVisual();
        }
        else if (!moving)
        {
            moving = true;
            last = TimeSpan.Zero;
            CompositionTarget.Rendering += Frame;
        }
    }

    void Rest()
    {
        if (moving) CompositionTarget.Rendering -= Frame;
        moving = false;
    }

    void Frame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (last == TimeSpan.Zero) { last = now; return; }
        var passed = (now - last).TotalSeconds;
        if (passed < MinFrame) return;   // the same frame again, or a screen faster than this movement needs
        last = now;
        if (!wave.Advance(count, levels, Bars, passed)) Rest();
        InvalidateVisual(); Drawn++;
    }

    Brush[]? shades;
    Brush? empty;
    (Brush, Brush, Brush, double) shadesOf;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < Step || h < 4) return;
        if (shades == null || shadesOf != (QuietBrush, LoudBrush, EmptyBrush, h))
        {
            shadesOf = (QuietBrush, LoudBrush, EmptyBrush, h);
            shades = WaveformView.Ramp(QuietBrush, LoudBrush, h);
            empty = WaveformView.Ramp(EmptyBrush, EmptyBrush, h)[0];
        }
        var first = count - levels.Length;   // the number of the oldest level that is known
        for (var n = (int)Math.Ceiling(wave.Position) - 1; ; n--)
        {
            // Bar n has fully run in once the position is n + 1.
            var x = w - (wave.Position - n) * Step + Gap / 2;
            var middle = x + (Step - Gap) / 2;
            if (middle <= 0) break;
            var size = LiveWave.AtEnd(Math.Min(middle, w - middle) / Step);
            if (size <= 0) continue;
            var known = n >= first && n < count;
            var height = known ? wave.Height(levels[n - first]) : LiveWave.Lowest;
            var bar = Math.Max(3, height * h) * size;
            dc.DrawRoundedRectangle(known ? shades[(int)Math.Round(height * (shades.Length - 1))] : empty, null, new Rect(x, (h - bar) / 2, Step - Gap, bar), 1.5, 1.5);
        }
    }
}
