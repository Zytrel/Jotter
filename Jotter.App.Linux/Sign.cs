using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Jotter.App;

/// <summary>
/// A sign drawn with lines or filled. Takes its room as the Path of WPF does: the thickness of the line counts, and a stretched
/// sign keeps its line inside. Avalonia's own Path leaves it out, which moved every sign by half a line.
/// </summary>
public sealed class Sign : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Sign, Geometry?>(nameof(Data));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Sign, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<Sign, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<double> StrokeThicknessProperty = AvaloniaProperty.Register<Sign, double>(nameof(StrokeThickness), 1);
    public static readonly StyledProperty<PenLineCap> CapProperty = AvaloniaProperty.Register<Sign, PenLineCap>(nameof(Cap));
    public static readonly StyledProperty<PenLineJoin> JoinProperty = AvaloniaProperty.Register<Sign, PenLineJoin>(nameof(Join), PenLineJoin.Miter);
    public static readonly StyledProperty<Stretch> StretchProperty = AvaloniaProperty.Register<Sign, Stretch>(nameof(Stretch));
    /// <summary>Drawn larger or smaller, with its lines; takes that room.</summary>
    public static readonly StyledProperty<double> ScaleProperty = AvaloniaProperty.Register<Sign, double>(nameof(Scale), 1);

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public PenLineCap Cap { get => GetValue(CapProperty); set => SetValue(CapProperty, value); }
    public PenLineJoin Join { get => GetValue(JoinProperty); set => SetValue(JoinProperty, value); }
    public Stretch Stretch { get => GetValue(StretchProperty); set => SetValue(StretchProperty, value); }
    public double Scale { get => GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }

    static Sign()
    {
        AffectsRender<Sign>(FillProperty, StrokeProperty, CapProperty, JoinProperty);
        AffectsMeasure<Sign>(DataProperty, StrokeThicknessProperty, StretchProperty, ScaleProperty);
        AffectsRender<Sign>(DataProperty, StrokeThicknessProperty, StretchProperty, ScaleProperty);
    }

    Pen? Line => Stroke == null ? null : new Pen(Stroke, StrokeThickness, null, Cap, Join);

    protected override Size MeasureOverride(Size available)
    {
        if (Data is not { } data) return default;
        if (Stretch == Stretch.None)
        {
            var all = Line is { } pen ? data.GetRenderBounds(pen) : data.Bounds;
            return new Size(Math.Max(0, all.Right), Math.Max(0, all.Bottom)) * Scale;
        }
        var (scale, line) = (ScaleTo(available), Stroke == null ? 0 : StrokeThickness);
        return new Size(data.Bounds.Width * scale + line, data.Bounds.Height * scale + line);
    }

    /// <summary>How much the shape grows so that it fits with its line.</summary>
    double ScaleTo(Size room)
    {
        var (bounds, line) = (Data!.Bounds, Stroke == null ? 0 : StrokeThickness);
        double x = bounds.Width > 0 ? Math.Max(0, room.Width - line) / bounds.Width : double.PositiveInfinity, y = bounds.Height > 0 ? Math.Max(0, room.Height - line) / bounds.Height : double.PositiveInfinity;
        var scale = Math.Min(x, y);
        return double.IsInfinity(scale) ? 1 : scale;
    }

    public override void Render(DrawingContext dc)
    {
        if (Data is not { } data) return;
        if (Stretch == Stretch.None)
        {
            using (dc.PushTransform(Matrix.CreateScale(Scale, Scale))) dc.DrawGeometry(Fill, Line, data);
            return;
        }
        var (scale, line) = (ScaleTo(Bounds.Size), Stroke == null ? 0 : StrokeThickness);
        if (scale <= 0) return;
        // The line keeps its thickness, whatever the shape grows by.
        var at = Matrix.CreateTranslation(-data.Bounds.X, -data.Bounds.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(line / 2, line / 2);
        var pen = Stroke == null ? null : new Pen(Stroke, StrokeThickness / scale, null, Cap, Join);
        using (dc.PushTransform(at)) dc.DrawGeometry(Fill, pen, data);
    }
}
