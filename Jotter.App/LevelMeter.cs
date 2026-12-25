using System.Windows;
using System.Windows.Media;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The microphone level of the last seconds as bars like the player's: tinted by loudness, newest at the right, sliding left
/// smoothly between the samples that come ten times a second. A flat line while nothing is recorded.
/// </summary>
public sealed class LevelMeter : FrameworkElement
{
    public static readonly DependencyProperty QuietBrushProperty = DependencyProperty.Register(nameof(QuietBrush), typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LoudBrushProperty = DependencyProperty.Register(nameof(LoudBrush), typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(Brushes.Gold, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(LevelMeter), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly DependencyProperty ShiftProperty = DependencyProperty.Register("Shift", typeof(double), typeof(LevelMeter), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush QuietBrush { get => (Brush)GetValue(QuietBrushProperty); set => SetValue(QuietBrushProperty, value); }
    public Brush LoudBrush { get => (Brush)GetValue(LoudBrushProperty); set => SetValue(LoudBrushProperty, value); }
    public Brush LineBrush { get => (Brush)GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    const double Step = 4, Gap = 1.5;
    const int Shades = 16;

    float[] levels = [];

    /// <summary>Shows these levels (0 to 1, newest last); the bars slide one place to the left when <paramref name="animate"/> is set.</summary>
    public void Show(float[] newLevels, bool animate)
    {
        if (newLevels.Length == levels.Length && newLevels.AsSpan().SequenceEqual(levels)) return;   // paused: the bars stand still
        levels = newLevels;
        BeginAnimation(ShiftProperty, animate ? new System.Windows.Media.Animation.DoubleAnimation(Step, 0, TimeSpan.FromMilliseconds(RecordingSession.LevelMs)) : null);
        InvalidateVisual();
    }

    Brush[]? shades;
    (Brush, Brush, double) shadesOf;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, middle = h / 2;
        if (w < Step || h < 4) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.DrawRectangle(LineBrush, null, new Rect(0, middle - 1, w, 2));
        if (shades == null || shadesOf != (QuietBrush, LoudBrush, h))
        {
            shadesOf = (QuietBrush, LoudBrush, h);
            shades = WaveformView.Ramp(QuietBrush, LoudBrush, h);
        }
        var shift = (double)GetValue(ShiftProperty);
        for (var i = levels.Length - 1; i >= 0; i--)
        {
            var right = w - (levels.Length - 1 - i) * Step + shift;
            if (right < 0) break;
            var loud = Math.Sqrt(Math.Clamp(levels[i], 0, 1));   // a microphone level is small next to full scale: the root lifts quiet speech
            var bar = Math.Max(3, loud * h * 0.85);
            dc.DrawRoundedRectangle(shades[(int)Math.Round(loud * (Shades - 1))], null, new Rect(right - (Step - Gap), middle - bar / 2, Step - Gap, bar), 1.25, 1.25);
        }
        dc.Pop();
    }
}
