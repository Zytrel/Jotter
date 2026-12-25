namespace Jotter.Core;

/// <summary>
/// The soft shading of the waveform: its bars are fully visible in the middle and fade towards transparent above and below
/// (the Android app uses the same numbers). The fade is measured over the height of the whole waveform, not over each bar,
/// so short bars of quiet parts sit in the middle and keep their full color.
/// </summary>
public static class WaveFade
{
    /// <summary>What is left of a bar at the very top and bottom.</summary>
    public const double Edge = 0.12;
    /// <summary>The part around the middle (of half the height) that stays fully visible.</summary>
    public const double Hold = 0.15;
    /// <summary>Points of a gradient that follows the curve closely enough for the eye.</summary>
    public const int StopCount = 17;

    /// <summary>How visible (0 … 1) a bar is at <paramref name="position"/>, 0 at the top of the waveform and 1 at its bottom.</summary>
    public static double Opacity(double position)
    {
        double distance = Math.Min(1, Math.Abs(position - 0.5) * 2);
        if (distance <= Hold) return 1;
        double t = (distance - Hold) / (1 - Hold);
        return 1 - (1 - Edge) * t * t * (3 - 2 * t);
    }

    /// <summary>The curve as gradient stops from top to bottom, built once and shared.</summary>
    public static IReadOnlyList<(double Position, double Opacity)> Stops { get; } =
        Enumerable.Range(0, StopCount).Select(i => (i / (double)(StopCount - 1), Opacity(i / (double)(StopCount - 1)))).ToArray();
}
