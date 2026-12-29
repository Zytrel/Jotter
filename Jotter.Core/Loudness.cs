namespace Jotter.Core;

/// <summary>Loudness rules shared by every <see cref="IAudioTools"/> implementation, so all platforms normalize the same way.</summary>
public static class Loudness
{
    /// <summary>File types that can be normalized in place without changing their format.</summary>
    public static bool CanNormalize(string path) => Path.GetExtension(path).ToLowerInvariant() is ".m4a" or ".wav";

    public const double MaxGain = 10;
    /// <summary>A recording without its noise can be turned up further (+30 dB): there is no hiss that would come up with it.</summary>
    public const double MaxGainDenoised = 31.6;

    /// <summary>
    /// Gain that brings the RMS to about -20 dBFS while keeping peaks below -1 dBFS (at most <paramref name="maxGain"/>).
    /// Returns 1 (no change) for silence or when the change would be below about 5 %.
    /// </summary>
    public static double ComputeGain(double sumOfSquares, float peak, long sampleCount, double maxGain = MaxGain)
    {
        if (sampleCount == 0) return 1;
        var rms = Math.Sqrt(sumOfSquares / sampleCount);
        if (rms < 1e-6 || peak < 1e-6) return 1;
        var gain = Math.Min(Math.Min(0.1 / rms, 0.89 / peak), maxGain);
        return Math.Abs(gain - 1) < 0.05 ? 1 : gain;
    }

    /// <summary>
    /// The normalizing gain of a recording measured per <see cref="SilenceTrim.Window"/>: the sum of squares, the number of
    /// samples and the peak of each window (all channels). The loudness is that of the spoken part (<paramref name="keep"/>, as
    /// <see cref="SilenceTrim.Range"/> found it; the whole recording when null): silence at the start and end does not count, so
    /// a recording gets the same volume whether it is normalized before or after it is trimmed, and on whichever device.
    /// The peaks of the whole recording limit the gain, unless the silence is cut off in the same edit (<paramref name="trimmed"/>).
    /// </summary>
    public static double SpeechGain(IReadOnlyList<double> squares, IReadOnlyList<int> samples, IReadOnlyList<float> peaks,
        (double Start, double End)? keep, bool trimmed, double maxGain = MaxGain)
    {
        int n = squares.Count, from = 0, to = n;
        if (keep is { } k)
        {
            from = Math.Clamp((int)(k.Start / SilenceTrim.Window), 0, n);
            to = Math.Clamp((int)Math.Ceiling(k.End / SilenceTrim.Window), from, n);
        }
        double sum = 0; long count = 0; float peak = 0;
        for (int i = from; i < to; i++) { sum += squares[i]; count += samples[i]; }
        for (int i = trimmed ? from : 0; i < (trimmed ? to : n); i++) if (peaks[i] > peak) peak = peaks[i];
        return ComputeGain(sum, peak, count, maxGain);
    }
}
