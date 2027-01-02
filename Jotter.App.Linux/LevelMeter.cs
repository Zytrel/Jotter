using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The waveform of a running recording: bars like the player's, newest at the right, running to the left evenly
/// (<see cref="LiveWave"/>). Where nothing was recorded yet, the bars are low and grey.
/// It draws only while it moves and can be seen, with brushes that are built once, and at most about 60 times a second.
/// </summary>
public sealed class LevelMeter : Control
{
    public static readonly StyledProperty<IBrush?> QuietBrushProperty = AvaloniaProperty.Register<LevelMeter, IBrush?>(nameof(QuietBrush), Brushes.Goldenrod);
    public static readonly StyledProperty<IBrush?> LoudBrushProperty = AvaloniaProperty.Register<LevelMeter, IBrush?>(nameof(LoudBrush), Brushes.Gold);
    public static readonly StyledProperty<IBrush?> EmptyBrushProperty = AvaloniaProperty.Register<LevelMeter, IBrush?>(nameof(EmptyBrush), Brushes.Gray);

    static LevelMeter() => AffectsRender<LevelMeter>(QuietBrushProperty, LoudBrushProperty, EmptyBrushProperty);

    public IBrush? QuietBrush { get => GetValue(QuietBrushProperty); set => SetValue(QuietBrushProperty, value); }
    public IBrush? LoudBrush { get => GetValue(LoudBrushProperty); set => SetValue(LoudBrushProperty, value); }
    /// <summary>The bars where nothing was recorded yet.</summary>
    public IBrush? EmptyBrush { get => GetValue(EmptyBrushProperty); set => SetValue(EmptyBrushProperty, value); }

    const double Step = WaveformView.Step, Gap = WaveformView.Gap;

    readonly LiveWave wave = new();
    float[] levels = [];
    int count;
    /// <summary>It draws frames at the moment.</summary>
    internal bool Moving { get; private set; }
    TimeSpan last;

    int Bars => (int)Math.Ceiling(Bounds.Width / Step);

    /// <summary>
    /// Shows these levels (0 to 1, newest last), the last ones of <paramref name="newCount"/> since the start. Without
    /// <paramref name="animate"/> the bars go to their new places at once.
    /// </summary>
    public void Show(float[] newLevels, int newCount, bool animate)
    {
        if (newCount == count) return;   // paused: the bars run out and stand still
        (levels, count) = (newLevels, newCount);
        if (!animate || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top)
        {
            Moving = false;
            wave.Jump(count, levels, Bars);
            InvalidateVisual();
        }
        else if (!Moving)
        {
            Moving = true;
            last = TimeSpan.Zero;
            top.RequestAnimationFrame(Frame);
        }
    }

    void Frame(TimeSpan now)
    {
        if (!Moving) return;
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is not { } top) { Moving = false; return; }
        if (last == TimeSpan.Zero) last = now;
        var passed = (now - last).TotalSeconds;
        if (passed >= 0.012)   // else a screen faster than this movement needs
        {
            last = now;
            Moving = wave.Advance(count, levels, Bars, passed);
            InvalidateVisual();
        }
        if (Moving) top.RequestAnimationFrame(Frame);
    }

    IBrush[]? shades;
    IBrush? empty;
    (IBrush?, IBrush?, IBrush?, double) shadesOf;

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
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
            WaveformView.Bar(dc, known ? shades[(int)Math.Round(height * (shades.Length - 1))] : empty!, new Rect(x, (h - bar) / 2, Step - Gap, bar));
        }
    }
}
