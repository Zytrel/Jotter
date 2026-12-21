namespace Jotter.Core;

/// <summary>
/// The wave that runs through the bars of the waveform while a recording is being edited (the Android app uses the same numbers).
/// </summary>
public static class WaveMotion
{
    /// <summary>Time for one wave to pass a bar.</summary>
    public const int PeriodMs = 1400;
    /// <summary>Fading the movement in and out.</summary>
    public const int FadeMs = 300;
    /// <summary>Bars from one crest to the next.</summary>
    public const double Wavelength = 22;

    /// <summary>
    /// The height (0 … 1) of bar <paramref name="index"/> at <paramref name="phase"/> (0 … 1, one period) when its resting height
    /// is <paramref name="level"/>; <paramref name="amount"/> (0 … 1) fades the movement. In a trough a bar loses up to 30 %, on a
    /// crest it gains a tenth of the full height, so the flat placeholder and silent parts move as well and loud bars stay inside.
    /// </summary>
    public static double Level(double level, int index, double phase, double amount)
    {
        double crest = 0.5 + 0.5 * Math.Sin(2 * Math.PI * (index / Wavelength - phase));
        return Math.Min(1, level * (1 - 0.3 * amount * (1 - crest)) + 0.1 * amount * crest);
    }
}
