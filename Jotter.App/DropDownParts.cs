using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jotter.App;

/// <summary>
/// The frame of a dropdown list: it unfolds from the field when <see cref="IsOpen"/> is set and folds back when it is cleared.
/// Only the drawing moves; the list has its full size from the start, so its popup never resizes.
/// While folding back the popup is already closed: its fade (PopupAnimation="Fade") keeps the picture up for 150 ms
/// and lets clicks through.
/// </summary>
public sealed class DropDownFrame : Decorator
{
    const double Radius = 8;
    static readonly TimeSpan CloseTime = TimeSpan.FromMilliseconds(140);   // done before the popup's fade takes the window away

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(DropDownFrame), new PropertyMetadata(false, (d, _) => ((DropDownFrame)d).Move()));

    /// <summary>0 = folded away, 1 = open.</summary>
    static readonly DependencyProperty UnfoldedProperty = DependencyProperty.Register(
        "Unfolded", typeof(double), typeof(DropDownFrame),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((DropDownFrame)d).UpdateClip()));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(DropDownFrame), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(DropDownFrame), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool IsOpen { get => (bool)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    void Move()
    {
        if (!IsOpen) SoftMove.To(this, UnfoldedProperty, 0, CloseTime);
        // Unfold once the popup's window is up: creating the first one can take longer than the whole move.
        else Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (IsOpen) SoftMove.To(this, UnfoldedProperty, 1, SoftMove.Time); });
    }

    /// <summary>The part that shows now: from the edge at the field, which is the lower one when the list opens upward.</summary>
    Rect Shown()
    {
        var height = RenderSize.Height * (double)GetValue(UnfoldedProperty);
        var upward = TemplatedParent is Visual field && PresentationSource.FromVisual(field) != null && PresentationSource.FromVisual(this) != null
            && PointToScreen(default).Y < field.PointToScreen(default).Y;
        return new Rect(0, upward ? RenderSize.Height - height : 0, RenderSize.Width, height);
    }

    void UpdateClip() => Clip = (double)GetValue(UnfoldedProperty) >= 1 ? null : new RectangleGeometry(Shown(), Radius, Radius);

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        UpdateClip();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var frame = Shown();
        if (frame.Width <= 1 || frame.Height <= 1) return;
        frame.Inflate(-0.5, -0.5);
        dc.DrawRoundedRectangle(Fill, new Pen(Stroke, 1), frame, Radius - 0.5, Radius - 0.5);
    }
}

/// <summary>The arrow of a dropdown field; it turns over while the list is open.</summary>
public sealed class DropDownArrow : FrameworkElement
{
    static readonly Geometry Shape = Geometry.Parse("M 0,0 L 4,4 L 8,0");

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool?), typeof(DropDownArrow), new PropertyMetadata(false, (d, e) =>
            SoftMove.To((DropDownArrow)d, AngleProperty!, (bool?)e.NewValue == true ? 180 : 0, SoftMove.Time)));

    static readonly DependencyProperty AngleProperty = DependencyProperty.Register(
        "Angle", typeof(double), typeof(DropDownArrow), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(DropDownArrow), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool? IsOpen { get => (bool?)GetValue(IsOpenProperty); set => SetValue(IsOpenProperty, value); }
    public Brush? Stroke { get => (Brush?)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new RotateTransform((double)GetValue(AngleProperty), 4, 2));
        dc.DrawGeometry(null, new Pen(Stroke, 1.5), Shape);
        dc.Pop();
    }
}
