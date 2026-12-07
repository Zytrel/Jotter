namespace Jotter.Core;

/// <summary>Loudness rules shared by every <see cref="IAudioTools"/> implementation, so all platforms normalize the same way.</summary>
public static class Loudness
{
    /// <summary>File types that can be normalized in place without changing their format.</summary>
    public static bool CanNormalize(string path) => Path.GetExtension(path).ToLowerInvariant() is ".m4a" or ".wav";

    /// <summary>
    /// Gain that brings the RMS to about -20 dBFS while keeping peaks below -1 dBFS (max x10).
    /// Returns 1 (no change) for silence or when the change would be below about 5 %.
    /// </summary>
    public static double ComputeGain(double sumOfSquares, float peak, long sampleCount)
    {
        if (sampleCount == 0) return 1;
        var rms = Math.Sqrt(sumOfSquares / sampleCount);
        if (rms < 1e-6 || peak < 1e-6) return 1;
        var gain = Math.Min(Math.Min(0.1 / rms, 0.89 / peak), 10);
        return Math.Abs(gain - 1) < 0.05 ? 1 : gain;
    }
}
