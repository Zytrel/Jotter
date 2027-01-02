using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Jotter.App;

/// <summary>
/// The frame of a dropdown list: it unfolds from the field when its popup opens. Only the drawing moves; the list has its full size
/// from the start, so its popup never resizes.
/// </summary>
public sealed class DropDownFrame : Decorator
{
    const double Radius = 8;

    /// <summary>0 = folded away, 1 = open.</summary>
    static readonly StyledProperty<double> UnfoldedProperty = AvaloniaProperty.Register<DropDownFrame, double>("Unfolded");
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<DropDownFrame, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<DropDownFrame, IBrush?>(nameof(Stroke));

    static DropDownFrame()
    {
        AffectsRender<DropDownFrame>(UnfoldedProperty, FillProperty, StrokeProperty);
        UnfoldedProperty.Changed.AddClassHandler<DropDownFrame>((f, _) => f.UpdateClip());
        BoundsProperty.Changed.AddClassHandler<DropDownFrame>((f, _) => f.UpdateClip());
    }

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        SetValue(UnfoldedProperty, 0.0);
        // Unfold once the popup's window is up: creating the first one can take longer than the whole move.
        Dispatcher.UIThread.Post(() => Motion.To(this, UnfoldedProperty, 1, Motion.Short, animate: this.IsAttachedToVisualTree()), DispatcherPriority.Loaded);
    }

    /// <summary>The part that shows now: from the edge at the field, which is the lower one when the list opens upward.</summary>
    Rect Shown()
    {
        var height = Bounds.Height * GetValue(UnfoldedProperty);
        var upward = TemplatedParent is Visual field && field.IsAttachedToVisualTree() && this.IsAttachedToVisualTree() && this.PointToScreen(default).Y < field.PointToScreen(default).Y;
        return new Rect(0, upward ? Bounds.Height - height : 0, Bounds.Width, height);
    }

    void UpdateClip() => Clip = GetValue(UnfoldedProperty) >= 1 ? null : new RectangleGeometry(Shown(), Radius, Radius);

    public override void Render(DrawingContext dc)
    {
        var frame = Shown();
        if (frame.Width <= 1 || frame.Height <= 1) return;
        dc.DrawRectangle(Fill, new Pen(Stroke), new RoundedRect(frame.Deflate(0.5), Radius - 0.5));
    }
}

/// <summary>The arrow of a dropdown field; it turns over while the list is open.</summary>
public sealed class DropDownArrow : Control
{
    static readonly Geometry Shape = Geometry.Parse("M 0,0 L 4,4 L 8,0");

    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<DropDownArrow, bool>(nameof(IsOpen));
    static readonly StyledProperty<double> AngleProperty = AvaloniaProperty.Register<DropDownArrow, double>("Angle");
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<DropDownArrow, IBrush?>(nameof(Stroke));

    static DropDownArrow()
    {
        AffectsRender<DropDownArrow>(AngleProperty, StrokeProperty);
        IsOpenProperty.Changed.AddClassHandler<DropDownArrow>((a, _) => Motion.To(a, AngleProperty, a.IsOpen ? 180 : 0, Motion.Short));
    }

    public bool IsOpen { get => GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public override void Render(DrawingContext dc)
    {
        using var turned = dc.PushTransform(Matrix.CreateTranslation(-4, -2) * Matrix.CreateRotation(GetValue(AngleProperty) * Math.PI / 180) * Matrix.CreateTranslation(4, 2));
        dc.DrawGeometry(null, new Pen(Stroke, 1.5), Shape);
    }
}
