using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Jotter.Core;

namespace Jotter.App;

/// <summary>
/// Picks a color: a field for saturation and brightness, a bar for the hue, the color's code to type, and a few colors to start
/// from. The same as in the Android app (ColorPicker.kt). Colors are opaque 0xAARRGGBB.
/// </summary>
public sealed class ColorPicker : StackPanel
{
    // Kept beside the color: a gray or a black alone would forget its hue, and the knob would jump while it is dragged through them.
    double hue, saturation, value;
    readonly Surface field, bar;
    readonly Ellipse sample = new() { Width = 26, Height = 26, StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center };
    bool writing;

    public int Color { get; private set; }
    /// <summary>The color was changed here, also step by step while a knob is dragged.</summary>
    public event Action<int>? Picked;
    internal TextBox Code { get; } = new() { Width = 104, MaxLength = 7, FontFamily = new FontFamily("Consolas"), Margin = new Thickness(8, 0, 0, 0), CharacterCasing = CharacterCasing.Upper };

    public ColorPicker(int color, IEnumerable<int> presets)
    {
        Margin = new Thickness(0, 10, 0, 4);
        // Saturation from left to right, brightness from bottom to top.
        field = new Surface(Strings.Get("ColorField"), 120, PaintField, (x, y) => Pick(hue, x, 1 - y), (x, y) => Pick(hue, saturation + x, value + y));
        bar = new Surface(Strings.Get("ColorHue"), 22, PaintBar, (x, _) => Pick(x * 6, saturation, value), (x, y) => Pick(hue + 6 * (x + y), saturation, value)) { Margin = new Thickness(0, 10, 0, 10) };
        sample.SetResourceReference(Shape.StrokeProperty, "Muted");
        AutomationProperties.SetName(Code, Strings.Get("ColorCode"));
        // The code follows the color, except while it is typed: half a code is no color yet.
        Code.TextChanged += (_, _) => { if (!writing && ColorMath.Parse(Code.Text) is { } typed) Take(typed, typing: true); };
        Code.LostKeyboardFocus += (_, _) => ShowCode();

        var starts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var preset in presets)
        {
            var dot = new Button { Uid = ColorMath.Hex(preset), ToolTip = ColorMath.Hex(preset), Background = new SolidColorBrush(Theme.Argb(preset)), Margin = new Thickness(6, 0, 0, 0) };
            dot.SetResourceReference(StyleProperty, "ColorDot");
            AutomationProperties.SetName(dot, ColorMath.Hex(preset));
            dot.Click += (_, _) => Take(preset);
            starts.Children.Add(dot);
        }
        var row = new DockPanel { LastChildFill = true };
        row.Children.Add(sample); row.Children.Add(Code); row.Children.Add(starts);
        Children.Add(field); Children.Add(bar); Children.Add(row);
        Show(color);
    }

    /// <summary>Shows a color that was set elsewhere.</summary>
    public void Show(int color)
    {
        (hue, saturation, value) = ColorMath.Hsv(color);
        Draw(ColorMath.Opaque(color));
        ShowCode();
    }

    void Pick(double h, double s, double v)
    {
        (hue, saturation, value) = (Math.Clamp(h, 0, 5.9999), Math.Clamp(s, 0, 1), Math.Clamp(v, 0, 1));
        Draw(ColorMath.FromHsv(hue, saturation, value));
        ShowCode();
        Picked?.Invoke(Color);
    }

    void Take(int color, bool typing = false)
    {
        (hue, saturation, value) = ColorMath.Hsv(color);
        Draw(ColorMath.Opaque(color));
        if (!typing) ShowCode();
        Picked?.Invoke(Color);
    }

    void Draw(int color)
    {
        Color = color;
        sample.Fill = new SolidColorBrush(Theme.Argb(color));
        field.InvalidateVisual(); bar.InvalidateVisual();
    }

    void ShowCode()
    {
        writing = true;
        Code.Text = ColorMath.Hex(Color);
        writing = false;
    }

    void PaintField(DrawingContext dc, Size size)
    {
        var area = new Rect(size);
        dc.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, Theme.Argb(ColorMath.FromHsv(hue, 1, 1)), 0), null, area, 9, 9);
        dc.DrawRoundedRectangle(new LinearGradientBrush(System.Windows.Media.Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, area, 9, 9);
        Knob(dc, new Point(saturation * size.Width, (1 - value) * size.Height), Color);
    }

    void PaintBar(DrawingContext dc, Size size)
    {
        const double thick = 14;
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(Theme.Argb(ColorMath.FromHsv(i % 6, 1, 1)), i / 6.0));
        dc.DrawRoundedRectangle(rainbow, null, new Rect(0, (size.Height - thick) / 2, size.Width, thick), thick / 2, thick / 2);
        Knob(dc, new Point(hue / 6 * size.Width, size.Height / 2), ColorMath.FromHsv(hue, 1, 1));
    }

    /// <summary>The round handle, filled with the color it stands on.</summary>
    static void Knob(DrawingContext dc, Point center, int fill)
    {
        dc.DrawEllipse(new SolidColorBrush(System.Windows.Media.Color.FromArgb(115, 0, 0, 0)), null, center, 9.5, 9.5);
        dc.DrawEllipse(Brushes.White, null, center, 8.5, 8.5);
        dc.DrawEllipse(new SolidColorBrush(Theme.Argb(fill)), null, center, 6.5, 6.5);
    }

    /// <summary>An area one clicks or drags in, or moves through with the arrow keys; positions are 0 to 1.</summary>
    sealed class Surface : FrameworkElement
    {
        const double Step = 0.02;
        readonly Action<DrawingContext, Size> paint;
        readonly Action<double, double> at, by;

        public Surface(string name, double height, Action<DrawingContext, Size> paint, Action<double, double> at, Action<double, double> by)
        {
            (this.paint, this.at, this.by) = (paint, at, by);
            Height = height;
            Focusable = true;
            FocusVisualStyle = null;
            Cursor = Cursors.Cross;
            AutomationProperties.SetName(this, name);
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
            paint(dc, RenderSize);
            if (!IsKeyboardFocused || !byKeyboard) return;
            var ring = new Rect(RenderSize);
            ring.Inflate(3, 3);
            dc.DrawRoundedRectangle(null, new Pen((Brush)FindResource("PrimaryText"), 1.5), ring, 11, 11);
        }

        bool byKeyboard;
        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { byKeyboard = Keyboard.IsKeyDown(Key.Tab); InvalidateVisual(); }
        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            CaptureMouse();
            Go(e);
            e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Go(e); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();

        void Go(MouseEventArgs e)
        {
            var p = e.GetPosition(this);
            at(Math.Clamp(p.X / ActualWidth, 0, 1), Math.Clamp(p.Y / ActualHeight, 0, 1));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            var (x, y) = e.Key switch { Key.Left => (-Step, 0.0), Key.Right => (Step, 0.0), Key.Up => (0.0, Step), Key.Down => (0.0, -Step), _ => (0.0, 0.0) };
            if ((x, y) == (0.0, 0.0)) return;
            by(x, y);
            e.Handled = true;
        }
    }
}
