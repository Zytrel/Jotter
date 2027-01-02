using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Jotter.App;

/// <summary>A flat progress bar. Without a known end a part of it runs through, again and again.</summary>
public sealed class ProgressLine : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ProgressLine, double>(nameof(Value));
    public static readonly StyledProperty<bool> IsIndeterminateProperty = AvaloniaProperty.Register<ProgressLine, bool>(nameof(IsIndeterminate));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<ProgressLine, IBrush?>(nameof(Foreground));
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<ProgressLine, IBrush?>(nameof(Background));
    static readonly StyledProperty<double> RunningProperty = AvaloniaProperty.Register<ProgressLine, double>("Running", 0.5);

    /// <summary>0 to 100.</summary>
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public bool IsIndeterminate { get => GetValue(IsIndeterminateProperty); set => SetValue(IsIndeterminateProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }

    static ProgressLine()
    {
        AffectsRender<ProgressLine>(ValueProperty, IsIndeterminateProperty, ForegroundProperty, BackgroundProperty, RunningProperty);
        IsIndeterminateProperty.Changed.AddClassHandler<ProgressLine>((l, _) => l.Run());
        IsVisibleProperty.Changed.AddClassHandler<ProgressLine>((l, _) => l.Run());
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); Run(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); Motion.Stop(this, RunningProperty); }

    void Run()
    {
        if (!IsIndeterminate || !IsVisible || !Motion.Enabled || TopLevel.GetTopLevel(this) == null) { Motion.Stop(this, RunningProperty); SetValue(RunningProperty, 0.5); return; }
        if (!Motion.IsRunning(this, RunningProperty)) Motion.Run(this, RunningProperty, TimeSpan.FromSeconds(2), t => SetValue(RunningProperty, t), forever: true);
    }

    public override void Render(DrawingContext dc)
    {
        var all = new Rect(Bounds.Size);
        dc.FillRectangle(Background ?? Brushes.Transparent, all);
        if (Foreground == null) return;
        const double part = 0.25;
        using var inside = dc.PushClip(all);
        var (from, width) = IsIndeterminate ? ((GetValue(RunningProperty) * (1 + part) - part) * all.Width, part * all.Width) : (0, Math.Clamp(Value, 0, 100) / 100 * all.Width);
        dc.FillRectangle(Foreground, new Rect(from, 0, width, all.Height));
    }
}
