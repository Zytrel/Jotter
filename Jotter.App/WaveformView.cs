using System.Windows;
using Jotter.Core;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Jotter.App;

/// <summary>
/// The recording as a row of bars. Each bar is tinted by its loudness: quiet bars stay graphite and loud ones turn warm;
/// the part that was already played runs from a dim to the full gold instead, so it always stands out.
/// All bars are shaded softly: full in the middle of the waveform, fading towards transparent above and below (<see cref="WaveFade"/>).
/// </summary>
public sealed class WaveformView : FrameworkElement
{
    public static readonly DependencyProperty PeaksProperty = DependencyProperty.Register(nameof(Peaks), typeof(float[]), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((WaveformView)d).StartGrow()));
    static readonly DependencyProperty GrowProperty = DependencyProperty.Register("Grow", typeof(double), typeof(WaveformView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Bars grow from the flat placeholder to their height once the outline is known, instead of jumping.</summary>
    void StartGrow()
    {
        BeginAnimation(GrowProperty, null);
        SetValue(GrowProperty, 0.0);
        if (Peaks is { Length: > 0 })
            BeginAnimation(GrowProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
    public static readonly DependencyProperty WorkingProperty = DependencyProperty.Register(nameof(Working), typeof(bool), typeof(WaveformView), new FrameworkPropertyMetadata(false, (d, e) => ((WaveformView)d).Ripple((bool)e.NewValue)));
    static readonly DependencyProperty RippleProperty = DependencyProperty.Register("Ripple", typeof(double), typeof(WaveformView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly DependencyProperty PhaseProperty = DependencyProperty.Register("Phase", typeof(double), typeof(WaveformView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>While the recording is being edited, a wave runs through the bars; it fades in and out instead of jumping.</summary>
    void Ripple(bool on)
    {
        if (on)
        {
            BeginAnimation(PhaseProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(WaveMotion.PeriodMs)) { RepeatBehavior = RepeatBehavior.Forever });
            BeginAnimation(RippleProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(WaveMotion.FadeMs)));
            return;
        }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(WaveMotion.FadeMs));
        fade.Completed += (_, _) => { if (!Working) BeginAnimation(PhaseProperty, null); };
        BeginAnimation(RippleProperty, fade);
    }

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(double), typeof(WaveformView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(nameof(BarBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PlayedBrushProperty = DependencyProperty.Register(nameof(PlayedBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LoudBrushProperty = DependencyProperty.Register(nameof(LoudBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PlayedQuietBrushProperty = DependencyProperty.Register(nameof(PlayedQuietBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PausesProperty = DependencyProperty.Register(nameof(Pauses), typeof(IReadOnlyList<(double Start, double End)>), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PauseBrushProperty = DependencyProperty.Register(nameof(PauseBrush), typeof(Brush), typeof(WaveformView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Where nobody speaks for a while, as parts of the length: a band behind the bars there.</summary>
    public IReadOnlyList<(double Start, double End)>? Pauses { get => (IReadOnlyList<(double Start, double End)>?)GetValue(PausesProperty); set => SetValue(PausesProperty, value); }
    public Brush? PauseBrush { get => (Brush?)GetValue(PauseBrushProperty); set => SetValue(PauseBrushProperty, value); }

    /// <summary>The first bar of a pause and the one after its last: those whose middle lies in it. Empty for a pause that is shorter than a bar.</summary>
    internal static (int From, int To) BarsOf((double Start, double End) pause, int bars) =>
        (Math.Clamp((int)Math.Ceiling(pause.Start * bars - 0.5), 0, bars), Math.Clamp((int)Math.Ceiling(pause.End * bars - 0.5), 0, bars));

    /// <summary>Loudness per slice of the recording, 0 … 1; null while it is not known (flat bars).</summary>
    public float[]? Peaks { get => (float[]?)GetValue(PeaksProperty); set => SetValue(PeaksProperty, value); }
    /// <summary>The recording is being edited: the bars move like a wave until this is switched off.</summary>
    public bool Working { get => (bool)GetValue(WorkingProperty); set => SetValue(WorkingProperty, value); }
    /// <summary>Played part, 0 … 1.</summary>
    public double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public Brush BarBrush { get => (Brush)GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
    /// <summary>The loudest played bars; quieter ones fade towards <see cref="PlayedQuietBrush"/>.</summary>
    public Brush PlayedBrush { get => (Brush)GetValue(PlayedBrushProperty); set => SetValue(PlayedBrushProperty, value); }
    /// <summary>The loudest bars that were not played yet; null leaves all of them in <see cref="BarBrush"/>.</summary>
    public Brush? LoudBrush { get => (Brush?)GetValue(LoudBrushProperty); set => SetValue(LoudBrushProperty, value); }
    /// <summary>The quietest played bars; null leaves all of them in <see cref="PlayedBrush"/>.</summary>
    public Brush? PlayedQuietBrush { get => (Brush?)GetValue(PlayedQuietBrushProperty); set => SetValue(PlayedQuietBrushProperty, value); }

    internal const double Step = 5, Gap = 2;   // one bar every 5 px, 2 px apart

    const int Shades = 16;            // steps between the quiet and the loud color
    Brush[]? barShades, playedShades;
    (Brush, Brush?, Brush, Brush?, double) shadesOf;

    /// <summary>
    /// The brushes from quiet to loud, rebuilt only when a color changed (the theme was switched) or the height did. They carry
    /// the soft shading over the whole <paramref name="height"/>, so drawing a frame of an animation builds nothing.
    /// </summary>
    void EnsureShades(double height)
    {
        var key = (BarBrush, LoudBrush, PlayedBrush, PlayedQuietBrush, height);
        if (barShades != null && key.Equals(shadesOf)) return;
        shadesOf = key;
        barShades = Ramp(BarBrush, LoudBrush ?? BarBrush, height);
        playedShades = Ramp(PlayedQuietBrush ?? PlayedBrush, PlayedBrush, height);
    }

    /// <summary>One color, full in the middle of the waveform and fading towards transparent at its top and bottom.</summary>
    static Brush Shaded(Color color, double height)
    {
        var stops = new GradientStopCollection(WaveFade.StopCount);
        foreach (var (position, opacity) in WaveFade.Stops)
            stops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(color.A * opacity), color.R, color.G, color.B), position));
        // Measured in the pixels of the whole waveform, not of the bar that is filled: short bars lie in the full middle.
        var brush = new LinearGradientBrush(stops, new Point(0, 0), new Point(0, height)) { MappingMode = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    /// <summary>The steps from a quiet to a loud color, each shaded over <paramref name="height"/>; also for the level of a running recording.</summary>
    internal static Brush[] Ramp(Brush quiet, Brush loud, double height)
    {
        var ramp = new Brush[Shades];
        for (int i = 0; i < Shades; i++)
        {
            double t = i / (double)(Shades - 1);
            if (quiet is SolidColorBrush a && loud is SolidColorBrush b)
            {
                ramp[i] = Shaded(Color.FromArgb(Mix(a.Color.A, b.Color.A, t), Mix(a.Color.R, b.Color.R, t), Mix(a.Color.G, b.Color.G, t), Mix(a.Color.B, b.Color.B, t)), height);
            }
            else ramp[i] = t < 0.5 ? quiet : loud;   // other brushes cannot be mixed
        }
        return ramp;
    }

    static byte Mix(byte from, byte to, double t) => (byte)Math.Round(from + (to - from) * t);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < Step || h < 4) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // the whole area takes clicks, not only the bars
        int bars = (int)(w / Step);
        var peaks = Peaks;
        double barWidth = w / bars - Gap;
        EnsureShades(h);
        double grow = (double)GetValue(GrowProperty);
        double ripple = (double)GetValue(RippleProperty), phase = (double)GetValue(PhaseProperty);
        if (Pauses is { Count: > 0 } pauses && PauseBrush != null)
        {
            dc.PushOpacity(grow);
            foreach (var pause in pauses)
            {
                var (from, to) = BarsOf(pause, bars);
                if (to > from) dc.DrawRoundedRectangle(PauseBrush, null, new Rect(from * (barWidth + Gap), h * 0.2, (to - from) * (barWidth + Gap) - Gap, h * 0.6), 4, 4);
            }
            dc.Pop();
        }
        for (int i = 0; i < bars; i++)
        {
            double level = 0.12, loudness = 0;
            if (peaks is { Length: > 0 })
            {
                // Loudest slice that falls into this bar.
                int from = (int)((long)i * peaks.Length / bars), to = Math.Max(from + 1, (int)((long)(i + 1) * peaks.Length / bars));
                float max = 0;
                for (int k = from; k < to && k < peaks.Length; k++) max = Math.Max(max, peaks[k]);
                level = 0.12 + (Math.Max(0.06, max) - 0.12) * grow;
                loudness = Math.Clamp(max, 0, 1) * grow;
            }
            if (ripple > 0) level = WaveMotion.Level(level, i, phase, ripple);
            double barHeight = Math.Max(3, level * h);
            double x = i * (barWidth + Gap);
            int shade = (int)Math.Round(loudness * (Shades - 1));
            var brush = ((i + 0.5) / bars <= Progress ? playedShades : barShades)![shade];
            dc.DrawRoundedRectangle(brush, null, new Rect(x, (h - barHeight) / 2, barWidth, barHeight), 1.5, 1.5);
        }
    }
}
