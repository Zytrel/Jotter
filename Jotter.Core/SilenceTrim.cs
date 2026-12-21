namespace Jotter.Core;

/// <summary>Where a recording's speech starts and ends, so silence at the start and end can be cut off.</summary>
public static class SilenceTrim
{
    /// <summary>Length of one loudness window in seconds.</summary>
    public const double Window = 0.02;

    const int BlockWindows = 5;      // 100 ms blocks
    const int Span = 10;             // speech needs at least MinActive loud blocks within one second ...
    const int MinActive = 4;         // ... so a click or two does not count as speech

    /// <summary>
    /// The part to keep, in seconds, from the loudness (RMS) of consecutive <see cref="Window"/>-long windows; null when there
    /// is nothing worth cutting (less than <paramref name="minRemoved"/> seconds in total), the recording is silent, or the result
    /// would look wrong (less than a third of the recording would stay).
    /// The level of speech is taken from the loud-but-not-loudest windows (80th percentile), not from the single loudest one, so
    /// short clicks and bangs neither raise the bar nor count as speech themselves.
    /// </summary>
    public static (double Start, double End)? Range(IReadOnlyList<float> windowRms, double margin = 0.35, double minRemoved = 0.6)
    {
        int n = windowRms.Count;
        int blocks = n / BlockWindows;
        if (blocks < Span) return null;

        var level = new float[blocks];
        for (int b = 0; b < blocks; b++)
        {
            double sum = 0;
            for (int i = 0; i < BlockWindows; i++) sum += windowRms[b * BlockWindows + i];
            level[b] = (float)(sum / BlockWindows);
        }
        var sorted = (float[])level.Clone();
        Array.Sort(sorted);
        float speech = sorted[(int)(blocks * 0.8)];
        if (speech < 1e-4f) return null;
        var threshold = Math.Max(0.002f, speech * 0.25f);

        bool Active(int b) => b >= 0 && b < blocks && level[b] >= threshold;
        bool SpeechAt(int b) { int c = 0; for (int k = 0; k < Span; k++) if (Active(b + k)) c++; return c >= MinActive; }

        int first = 0;
        while (first < blocks && !SpeechAt(first)) first++;
        if (first >= blocks) return null;
        int last = blocks - 1;
        bool SpeechBefore(int b) { int c = 0; for (int k = 0; k < Span; k++) if (Active(b - k)) c++; return c >= MinActive; }
        while (last > first && !SpeechBefore(last)) last--;
        // the first block of the run that counts as speech, and the last one
        while (first < last && !Active(first)) first++;
        while (last > first && !Active(last)) last--;

        double block = BlockWindows * Window, length = n * Window;
        double start = Math.Max(0, first * block - margin), end = Math.Min(length, (last + 1) * block + margin);
        if (end - start < length / 3) return null;
        return start + (length - end) < minRemoved ? null : (start, end);
    }
}
