using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Jotter.App;

/// <summary>
/// The track and knob of an on/off switch: the knob slides and both colours blend when <see cref="IsOn"/> changes.
/// A switch that is not on screen yet (a window or page just opening) stands in its position at once,
/// as do all switches when the animation effects of the desktop are off.
/// </summary>
public sealed class SwitchTrack : Control
{
    const double KnobSize = 14;

    public static readonly StyledProperty<bool?> IsOnProperty = AvaloniaProperty.Register<SwitchTrack, bool?>(nameof(IsOn), false);
    /// <summary>0 = off, 1 = on, in between while moving.</summary>
    static readonly StyledProperty<double> PositionProperty = AvaloniaProperty.Register<SwitchTrack, double>("Position");
    public static readonly StyledProperty<IBrush?> TrackOffProperty = AvaloniaProperty.Register<SwitchTrack, IBrush?>(nameof(TrackOff));
    public static readonly StyledProperty<IBrush?> TrackOnProperty = AvaloniaProperty.Register<SwitchTrack, IBrush?>(nameof(TrackOn));
    public static readonly StyledProperty<IBrush?> KnobOffProperty = AvaloniaProperty.Register<SwitchTrack, IBrush?>(nameof(KnobOff));
    public static readonly StyledProperty<IBrush?> KnobOnProperty = AvaloniaProperty.Register<SwitchTrack, IBrush?>(nameof(KnobOn));
    public static readonly StyledProperty<IBrush?> OutlineProperty = AvaloniaProperty.Register<SwitchTrack, IBrush?>(nameof(Outline));
    /// <summary>Width of the ring around the track that <see cref="Outline"/> draws into (kept free without one).</summary>
    public static readonly StyledProperty<double> EdgeProperty = AvaloniaProperty.Register<SwitchTrack, double>(nameof(Edge));

    static SwitchTrack()
    {
        AffectsRender<SwitchTrack>(PositionProperty, TrackOffProperty, TrackOnProperty, KnobOffProperty, KnobOnProperty, OutlineProperty, EdgeProperty);
        IsOnProperty.Changed.AddClassHandler<SwitchTrack>((s, _) => Motion.To(s, PositionProperty, s.IsOn == true ? 1 : 0, Motion.Short, animate: s.IsLoaded && s.IsEffectivelyVisible));
    }

    public bool? IsOn { get => GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    public IBrush? TrackOff { get => GetValue(TrackOffProperty); set => SetValue(TrackOffProperty, value); }
    public IBrush? TrackOn { get => GetValue(TrackOnProperty); set => SetValue(TrackOnProperty, value); }
    public IBrush? KnobOff { get => GetValue(KnobOffProperty); set => SetValue(KnobOffProperty, value); }
    public IBrush? KnobOn { get => GetValue(KnobOnProperty); set => SetValue(KnobOnProperty, value); }
    public IBrush? Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    public double Edge { get => GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }

    public override void Render(DrawingContext dc)
    {
        var position = GetValue(PositionProperty);
        var all = new Rect(Bounds.Size);
        var track = all.Deflate(Edge);
        var inset = (all.Height - KnobSize) / 2;
        var knob = new Point(inset + KnobSize / 2 + position * (all.Width - 2 * inset - KnobSize), all.Height / 2);

        dc.DrawRectangle(TrackOff, null, new RoundedRect(track, track.Height / 2));
        using (dc.PushOpacity(position)) dc.DrawRectangle(TrackOn, null, new RoundedRect(track, track.Height / 2));
        if (Outline != null)
        {
            var ring = all.Deflate(Edge / 2);
            dc.DrawRectangle(null, new Pen(Outline, Edge), new RoundedRect(ring, ring.Height / 2));
        }
        dc.DrawEllipse(KnobOff, null, knob, KnobSize / 2, KnobSize / 2);
        using (dc.PushOpacity(position)) dc.DrawEllipse(KnobOn, null, knob, KnobSize / 2, KnobSize / 2);
    }
}
