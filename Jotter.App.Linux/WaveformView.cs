using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// The recording as a row of bars. Each bar is tinted by its loudness: quiet bars stay graphite and loud ones turn warm;
/// the part that was already played runs from a dim to the full gold instead, so it always stands out.
/// All bars are shaded softly: full in the middle of the waveform, fading towards transparent above and below (<see cref="WaveFade"/>).
/// </summary>
public sealed class WaveformView : Control
{
    public static readonly StyledProperty<float[]?> PeaksProperty = AvaloniaProperty.Register<WaveformView, float[]?>(nameof(Peaks));
    public static readonly StyledProperty<bool> WorkingProperty = AvaloniaProperty.Register<WaveformView, bool>(nameof(Working));
    public static readonly StyledProperty<double> ProgressProperty = AvaloniaProperty.Register<WaveformView, double>(nameof(Progress));
    public static readonly StyledProperty<IBrush?> BarBrushProperty = AvaloniaProperty.Register<WaveformView, IBrush?>(nameof(BarBrush), Brushes.Gray);
    public static readonly StyledProperty<IBrush?> PlayedBrushProperty = AvaloniaProperty.Register<WaveformView, IBrush?>(nameof(PlayedBrush), Brushes.Goldenrod);
    public static readonly StyledProperty<IBrush?> LoudBrushProperty = AvaloniaProperty.Register<WaveformView, IBrush?>(nameof(LoudBrush));
    public static readonly StyledProperty<IBrush?> PlayedQuietBrushProperty = AvaloniaProperty.Register<WaveformView, IBrush?>(nameof(PlayedQuietBrush));
    public static readonly StyledProperty<IReadOnlyList<(double Start, double End)>?> PausesProperty = AvaloniaProperty.Register<WaveformView, IReadOnlyList<(double Start, double End)>?>(nameof(Pauses));
    public static readonly StyledProperty<IBrush?> PauseBrushProperty = AvaloniaProperty.Register<WaveformView, IBrush?>(nameof(PauseBrush));
    static readonly StyledProperty<double> GrowProperty = AvaloniaProperty.Register<WaveformView, double>("Grow");
    static readonly StyledProperty<double> RippleProperty = AvaloniaProperty.Register<WaveformView, double>("Ripple");
    static readonly StyledProperty<double> PhaseProperty = AvaloniaProperty.Register<WaveformView, double>("Phase");

    static WaveformView()
    {
        AffectsRender<WaveformView>(PeaksProperty, ProgressProperty, BarBrushProperty, PlayedBrushProperty, LoudBrushProperty, PlayedQuietBrushProperty,
            PausesProperty, PauseBrushProperty, GrowProperty, RippleProperty, PhaseProperty);
        PeaksProperty.Changed.AddClassHandler<WaveformView>((w, _) => w.StartGrow());
        WorkingProperty.Changed.AddClassHandler<WaveformView>((w, e) => w.MakeRipple((bool)e.NewValue!));
    }

    /// <summary>Bars grow from the flat placeholder to their height once the outline is known, instead of jumping.</summary>
    void StartGrow()
    {
        Motion.Stop(this, GrowProperty);
        SetValue(GrowProperty, 0.0);
        if (Peaks is { Length: > 0 }) Motion.To(this, GrowProperty, 1, TimeSpan.FromMilliseconds(600));
    }

    /// <summary>A view that gets its peaks before its window is shown (a preview) has them at full height.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Peaks is { Length: > 0 } && !Motion.IsRunning(this, GrowProperty)) SetValue(GrowProperty, 1.0);
        if (Working) MakeRipple(true);
    }

    /// <summary>While the recording is being edited, a wave runs through the bars; it fades in and out instead of jumping.</summary>
    void MakeRipple(bool on)
    {
        var fade = TimeSpan.FromMilliseconds(WaveMotion.FadeMs);
        if (on) Motion.Run(this, PhaseProperty, TimeSpan.FromMilliseconds(WaveMotion.PeriodMs), t => SetValue(PhaseProperty, t), forever: true);
        Motion.To(this, RippleProperty, on ? 1 : 0, fade, ease: Motion.Even, done: () => { if (!Working) Motion.Stop(this, PhaseProperty); });
    }

    /// <summary>Where nobody speaks for a while, as parts of the length: a band behind the bars there.</summary>
    public IReadOnlyList<(double Start, double End)>? Pauses { get => GetValue(PausesProperty); set => SetValue(PausesProperty, value); }
    public IBrush? PauseBrush { get => GetValue(PauseBrushProperty); set => SetValue(PauseBrushProperty, value); }

    /// <summary>The first bar of a pause and the one after its last: those whose middle lies in it. Empty for a pause that is shorter than a bar.</summary>
    internal static (int From, int To) BarsOf((double Start, double End) pause, int bars) =>
        (Math.Clamp((int)Math.Ceiling(pause.Start * bars - 0.5), 0, bars), Math.Clamp((int)Math.Ceiling(pause.End * bars - 0.5), 0, bars));

    /// <summary>Loudness per slice of the recording, 0 … 1; null while it is not known (flat bars).</summary>
    public float[]? Peaks { get => GetValue(PeaksProperty); set => SetValue(PeaksProperty, value); }
    /// <summary>The recording is being edited: the bars move like a wave until this is switched off.</summary>
    public bool Working { get => GetValue(WorkingProperty); set => SetValue(WorkingProperty, value); }
    /// <summary>Played part, 0 … 1.</summary>
    public double Progress { get => GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public IBrush? BarBrush { get => GetValue(BarBrushProperty); set => SetValue(BarBrushProperty, value); }
    /// <summary>The loudest played bars; quieter ones fade towards <see cref="PlayedQuietBrush"/>.</summary>
    public IBrush? PlayedBrush { get => GetValue(PlayedBrushProperty); set => SetValue(PlayedBrushProperty, value); }
    /// <summary>The loudest bars that were not played yet; null leaves all of them in <see cref="BarBrush"/>.</summary>
    public IBrush? LoudBrush { get => GetValue(LoudBrushProperty); set => SetValue(LoudBrushProperty, value); }
    /// <summary>The quietest played bars; null leaves all of them in <see cref="PlayedBrush"/>.</summary>
    public IBrush? PlayedQuietBrush { get => GetValue(PlayedQuietBrushProperty); set => SetValue(PlayedQuietBrushProperty, value); }

    internal const double Step = 5, Gap = 2;   // one bar every 5 px, 2 px apart

    const int Shades = 16;            // steps between the quiet and the loud color
    IBrush[]? barShades, playedShades;
    (IBrush?, IBrush?, IBrush?, IBrush?, double) shadesOf;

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
    static IBrush Shaded(Color color, double height)
    {
        var stops = WaveFade.Stops.Select(s => new ImmutableGradientStop(s.Position, Color.FromArgb((byte)Math.Round(color.A * s.Opacity), color.R, color.G, color.B))).ToArray();
        // Measured in the pixels of the whole waveform, not of the bar that is filled: short bars lie in the full middle.
        return new ImmutableLinearGradientBrush(stops, startPoint: new RelativePoint(0, 0, RelativeUnit.Absolute), endPoint: new RelativePoint(0, height, RelativeUnit.Absolute));
    }

    /// <summary>The steps from a quiet to a loud color, each shaded over <paramref name="height"/>; also for the level of a running recording.</summary>
    internal static IBrush[] Ramp(IBrush? quiet, IBrush? loud, double height)
    {
        var ramp = new IBrush[Shades];
        for (int i = 0; i < Shades; i++)
        {
            double t = i / (double)(Shades - 1);
            if (quiet is ISolidColorBrush a && loud is ISolidColorBrush b)
                ramp[i] = Shaded(Color.FromArgb(Mix(a.Color.A, b.Color.A, t), Mix(a.Color.R, b.Color.R, t), Mix(a.Color.G, b.Color.G, t), Mix(a.Color.B, b.Color.B, t)), height);
            else ramp[i] = (t < 0.5 ? quiet : loud) ?? Brushes.Transparent;   // other brushes cannot be mixed
        }
        return ramp;
    }

    static byte Mix(byte from, byte to, double t) => (byte)Math.Round(from + (to - from) * t);

    /// <summary>Draws a bar.</summary>
    internal static void Bar(DrawingContext dc, IBrush brush, Rect bar) => dc.DrawRectangle(brush, null, new RoundedRect(bar, 1.5));

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < Step || h < 4) return;
        dc.FillRectangle(Brushes.Transparent, new Rect(0, 0, w, h));   // the whole area takes clicks, not only the bars
        int bars = (int)(w / Step);
        var peaks = Peaks;
        double barWidth = w / bars - Gap;
        EnsureShades(h);
        double grow = GetValue(GrowProperty);
        double ripple = GetValue(RippleProperty), phase = GetValue(PhaseProperty);
        if (Pauses is { Count: > 0 } pauses && PauseBrush != null)
            using (dc.PushOpacity(grow))
                foreach (var pause in pauses)
                {
                    var (from, to) = BarsOf(pause, bars);
                    if (to > from) dc.DrawRectangle(PauseBrush, null, new RoundedRect(new Rect(from * (barWidth + Gap), h * 0.2, (to - from) * (barWidth + Gap) - Gap, h * 0.6), 4));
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
            Bar(dc, ((i + 0.5) / bars <= Progress ? playedShades : barShades)![shade], new Rect(x, (h - barHeight) / 2, barWidth, barHeight));
        }
    }
}
