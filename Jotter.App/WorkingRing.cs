using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Jotter.App;

/// <summary>
/// The small gold ring of a note that is being worked on: a quarter of it turns over a faint full circle. It turns only
/// while it is on screen, and stands still when Windows' animation effects are off.
/// </summary>
public sealed class WorkingRing : FrameworkElement
{
    const double Line = 2;
    static readonly TimeSpan Turn = TimeSpan.FromSeconds(1.2);

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(nameof(Brush), typeof(Brush), typeof(WorkingRing),
        new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Brush { get => (Brush)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    readonly RotateTransform rotation = new();

    public WorkingRing()
    {
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = rotation;
        IsVisibleChanged += (_, _) => Move();
    }

    /// <summary>Is the ring turning, and how far has it come (for the tests)?</summary>
    internal bool Turns => rotation.HasAnimatedProperties;
    internal double Angle => rotation.Angle;
    /// <summary>The tests turn it on: Windows' animation effects are off on a build server.</summary>
    internal static bool AlwaysTurns;

    void Move()
    {
        if (!IsVisible || !(AlwaysTurns || SystemParameters.ClientAreaAnimation)) { rotation.BeginAnimation(RotateTransform.AngleProperty, null); return; }
        // Every redraw of the list hides and shows the ring again. The angle comes from the clock, so it goes on where it was.
        var from = Environment.TickCount64 % (long)Turn.TotalMilliseconds / Turn.TotalMilliseconds * 360;
        var turning = new DoubleAnimation(from, from + 360, Turn) { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(turning, 30);   // enough for 16 pixels, and it leaves the graphics card to the model
        rotation.BeginAnimation(RotateTransform.AngleProperty, turning);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var center = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        var radius = (Math.Min(RenderSize.Width, RenderSize.Height) - Line) / 2;
        if (radius <= 0) return;
        dc.PushOpacity(0.22);
        dc.DrawEllipse(null, new Pen(Brush, Line), center, radius, radius);
        dc.Pop();
        var quarter = new StreamGeometry();
        using (var g = quarter.Open())
        {
            g.BeginFigure(new Point(center.X, center.Y - radius), isFilled: false, isClosed: false);
            g.ArcTo(new Point(center.X + radius, center.Y), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
        }
        dc.DrawGeometry(null, new Pen(Brush, Line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, quarter);
    }
}
