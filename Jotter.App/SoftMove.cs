using System.Windows;
using System.Windows.Media.Animation;

namespace Jotter.App;

/// <summary>The short, eased move shared by switches and dropdowns.</summary>
static class SoftMove
{
    public static readonly TimeSpan Time = TimeSpan.FromMilliseconds(180);

    /// <summary>
    /// Brings a value to its new state from where it is now, also in the middle of a move.
    /// Jumps when <paramref name="animate"/> is false or Windows' animation effects are off.
    /// </summary>
    public static void To(UIElement element, DependencyProperty property, double to, TimeSpan time, bool animate = true)
    {
        var from = (double)element.GetValue(property);
        element.SetValue(property, to);   // hidden by a running move until that one is replaced below
        var move = from != to && animate && SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(from, to, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop }
            : null;
        element.BeginAnimation(property, move);
    }
}
