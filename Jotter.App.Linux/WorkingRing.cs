using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Jotter.App;

/// <summary>
/// The small gold ring of a note that is being worked on: a quarter of it turns over a faint full circle. It turns only
/// while it is on screen, and stands still when the animation effects of the desktop are off.
/// </summary>
public sealed class WorkingRing : Control
{
    const double Line = 2;
    static readonly TimeSpan Turn = TimeSpan.FromSeconds(1.2);

    public static readonly StyledProperty<IBrush?> BrushProperty = AvaloniaProperty.Register<WorkingRing, IBrush?>(nameof(Brush), Brushes.Goldenrod);
    public IBrush? Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    static WorkingRing() => AffectsRender<WorkingRing>(BrushProperty);

    // 30 pictures a second are enough for 16 pixels, and leave the graphics card to the model.
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(33) };

    public WorkingRing() => timer.Tick += (_, _) => { if (IsEffectivelyVisible) InvalidateVisual(); };

    /// <summary>Is the ring turning (for the tests)?</summary>
    internal bool Turns => timer.IsEnabled;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Move(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); timer.Stop(); }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) { base.OnPropertyChanged(change); if (change.Property == IsVisibleProperty) Move(); }

    void Move() { if (IsVisible && Motion.Enabled && TopLevel.GetTopLevel(this) != null) timer.Start(); else timer.Stop(); }

    public override void Render(DrawingContext dc)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var radius = (Math.Min(Bounds.Width, Bounds.Height) - Line) / 2;
        if (radius <= 0) return;
        using (dc.PushOpacity(0.22)) dc.DrawEllipse(null, new Pen(Brush, Line), center, radius, radius);
        // The angle comes from the clock: a ring that was hidden and shown again goes on where it was.
        var angle = timer.IsEnabled ? Environment.TickCount64 % (long)Turn.TotalMilliseconds / Turn.TotalMilliseconds * 2 * Math.PI : 0;
        Point At(double a) => new(center.X + radius * Math.Sin(a), center.Y - radius * Math.Cos(a));
        var quarter = new StreamGeometry();
        using (var g = quarter.Open())
        {
            g.BeginFigure(At(angle), isFilled: false);
            g.ArcTo(At(angle + Math.PI / 2), new Size(radius, radius), 0, false, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        dc.DrawGeometry(null, new Pen(Brush, Line, lineCap: PenLineCap.Round), quarter);
    }
}
