using System.Windows;
using System.Windows.Media;

namespace Jotter.App;

/// <summary>The recording as a row of bars; the part that was already played is drawn in the accent color.</summary>
public sealed class WaveformView : FrameworkElement
{
    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(nameof(Peaks), typeof(float[]), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double), typeof(WaveformView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PlayedBrushProperty = DependencyProperty.Register(nameof(PlayedBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Loudness per slice of the recording, 0 … 1; null while it is not known (flat bars).</summary>
    public float[]? Peaks { get => (float[]?)GetValue(PeaksProperty); set => SetValue(PeaksProperty, value); }
    /// <summary>Played part, 0 … 1.</summary>
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public Brush BarBrush { get => (Brush)GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
    public Brush PlayedBrush { get => (Brush)GetValue(PlayedBrushProperty); set => SetValue(PlayedBrushProperty, value); }

    const double Step = 5, Gap = 2;   // one bar every 5 px, 2 px apart

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < Step || h < 4) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // the whole area takes clicks, not only the bars
        int bars = (int)(w / Step);
        var peaks = Peaks;
        double barWidth = w / bars - Gap;
        for (int i = 0; i < bars; i++)
        {
            double level = 0.12;
            if (peaks is { Length: > 0 })
            {
                // Loudest slice that falls into this bar.
                int from = (int)((long)i * peaks.Length / bars), to = Math.Max(from + 1, (int)((long)(i + 1) * peaks.Length / bars));
                float max = 0;
                for (int k = from; k < to && k < peaks.Length; k++) max = Math.Max(max, peaks[k]);
                level = Math.Max(0.06, max);
            }
            double barHeight = Math.Max(3, level * h);
            double x = i * (barWidth + Gap);
            var brush = (i + 0.5) / bars <= Progress ? PlayedBrush : BarBrush;
            dc.DrawRoundedRectangle(brush, null, new Rect(x, (h - barHeight) / 2, barWidth, barHeight), 1.5, 1.5);
        }
    }
}
