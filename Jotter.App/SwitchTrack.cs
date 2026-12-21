using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Jotter.App;

/// <summary>
/// The track and knob of an on/off switch: the knob slides and both colours blend when <see cref="IsOn"/> changes.
/// A switch that is not on screen yet (a window or page just opening) stands in its position at once,
/// as do all switches when Windows' animation effects are off.
/// </summary>
public sealed class SwitchTrack : FrameworkElement
{
    const double KnobSize = 14;
    static readonly Duration Time = TimeSpan.FromMilliseconds(180);

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool?), typeof(SwitchTrack), new PropertyMetadata(false, (d, _) => ((SwitchTrack)d).Move()));

    /// <summary>0 = off, 1 = on, in between while moving.</summary>
    static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        "Position", typeof(double), typeof(SwitchTrack), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackOffProperty = Paint(nameof(TrackOff));
    public static readonly DependencyProperty TrackOnProperty = Paint(nameof(TrackOn));
    public static readonly DependencyProperty KnobOffProperty = Paint(nameof(KnobOff));
    public static readonly DependencyProperty KnobOnProperty = Paint(nameof(KnobOn));
    public static readonly DependencyProperty OutlineProperty = Paint(nameof(Outline));

    /// <summary>Width of the ring around the track that <see cref="Outline"/> draws into (kept free without one).</summary>
    public static readonly DependencyProperty EdgeProperty = DependencyProperty.Register(
        nameof(Edge), typeof(double), typeof(SwitchTrack), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    static DependencyProperty Paint(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(SwitchTrack), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool? IsOn { get => (bool?)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    public Brush? TrackOff { get => (Brush?)GetValue(TrackOffProperty); set => SetValue(TrackOffProperty, value); }
    public Brush? TrackOn { get => (Brush?)GetValue(TrackOnProperty); set => SetValue(TrackOnProperty, value); }
    public Brush? KnobOff { get => (Brush?)GetValue(KnobOffProperty); set => SetValue(KnobOffProperty, value); }
    public Brush? KnobOn { get => (Brush?)GetValue(KnobOnProperty); set => SetValue(KnobOnProperty, value); }
    public Brush? Outline { get => (Brush?)GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    public double Edge { get => (double)GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }

    void Move()
    {
        var from = (double)GetValue(PositionProperty);   // where the knob is now, also in the middle of a move
        var to = IsOn == true ? 1.0 : 0.0;
        BeginAnimation(PositionProperty, null);
        SetValue(PositionProperty, to);
        if (from == to || !IsLoaded || !IsVisible || !SystemParameters.ClientAreaAnimation) return;
        BeginAnimation(PositionProperty, new DoubleAnimation(from, to, Time)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        });
    }

    protected override void OnRender(DrawingContext dc)
    {
        var position = (double)GetValue(PositionProperty);
        var track = new Rect(RenderSize);
        track.Inflate(-Edge, -Edge);
        var radius = track.Height / 2;
        var inset = (RenderSize.Height - KnobSize) / 2;
        var knob = new Point(inset + KnobSize / 2 + position * (RenderSize.Width - 2 * inset - KnobSize), RenderSize.Height / 2);

        dc.DrawRoundedRectangle(TrackOff, null, track, radius, radius);
        dc.PushOpacity(position);
        dc.DrawRoundedRectangle(TrackOn, null, track, radius, radius);
        dc.Pop();
        if (Outline != null)
        {
            var ring = new Rect(RenderSize);
            ring.Inflate(-Edge / 2, -Edge / 2);
            dc.DrawRoundedRectangle(null, new Pen(Outline, Edge), ring, ring.Height / 2, ring.Height / 2);
        }
        dc.DrawEllipse(KnobOff, null, knob, KnobSize / 2, KnobSize / 2);
        dc.PushOpacity(position);
        dc.DrawEllipse(KnobOn, null, knob, KnobSize / 2, KnobSize / 2);
        dc.Pop();
    }
}
