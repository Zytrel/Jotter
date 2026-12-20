namespace Jotter.Core;

/// <summary>Where a recording's speech starts and ends, so silence at the start and end can be cut off.</summary>
public static class SilenceTrim
{
    /// <summary>Length of one loudness window in seconds.</summary>
    public const double Window = 0.02;

    /// <summary>
    /// The part to keep, in seconds, from the loudness (RMS) of consecutive <see cref="Window"/>-long windows; null when there
    /// is nothing worth cutting (less than <paramref name="minRemoved"/> seconds in total) or the recording is silent.
    /// A window counts as sound from 8 % of the loudest window on; <paramref name="margin"/> seconds stay around the sound.
    /// </summary>
    public static (double Start, double End)? Range(IReadOnlyList<float> windowRms, double margin = 0.25, double minRemoved = 0.6)
    {
        int n = windowRms.Count;
        if (n == 0) return null;
        float max = 0;
        for (int i = 0; i < n; i++) max = Math.Max(max, windowRms[i]);
        var threshold = Math.Max(0.002f, max * 0.08f);
        if (max < threshold) return null;   // nothing louder than silence
        int first = 0, last = n - 1;
        while (first < n && windowRms[first] < threshold) first++;
        while (last > first && windowRms[last] < threshold) last--;
        double length = n * Window;
        double start = Math.Max(0, first * Window - margin), end = Math.Min(length, (last + 1) * Window + margin);
        return start + (length - end) < minRemoved ? null : (start, end);
    }
}
