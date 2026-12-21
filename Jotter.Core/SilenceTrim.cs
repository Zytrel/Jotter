namespace Jotter.Core;

/// <summary>Where a recording's speech starts and ends, so silence at the start and end can be cut off.</summary>
public static class SilenceTrim
{
    /// <summary>Length of one loudness window in seconds.</summary>
    public const double Window = 0.02;

    const int BlockWindows = 5;      // 100 ms blocks
    const int Span = 10;             // speech needs at least MinActive loud blocks within one second ...
    const int MinActive = 4;         // ... so a click or two does not count as speech
    const int WordSpan = 5;          // a short word on its own ("Yes.") counts as well: within half a second ...
    const int WordWindows = 12;      // ... 240 ms of sound: the press of the record button rings for up to about 0.2 s
    const float LoudFloor = 0.03f;   // quieter than this share of the loud blocks is never speech
    const int ShortKeepWindows = 50;  // keeping less than a third of a recording takes 1 s of sound in that part

    /// <summary>
    /// The part to keep, in seconds, from the loudness (RMS) of consecutive <see cref="Window"/>-long windows; null when there
    /// is nothing worth cutting (less than <paramref name="minRemoved"/> seconds in total), the recording is silent, or the result
    /// would look wrong (less than a third of the recording would stay and there is less than a second of sound in it).
    /// The level of speech is taken from the loud-but-not-loudest windows (80th percentile), not from the single loudest one, so
    /// short clicks and bangs neither raise the bar nor count as speech themselves.
    /// Every level is relative to the recording itself, so the result does not depend on how loud the recording is:
    /// trimming before or after normalizing keeps the same part. (A fixed floor used to cut quiet endings of quiet recordings.)
    /// When in doubt the sound stays: a single short word before or after a pause is kept, only what is as short as a click is not.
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
        // A block counts as loud from a quarter of the speech level. In a recording that is mostly silence the 80th percentile
        // is silence too: there, a block must also reach 3 % (about -30 dB) of the loud parts (95th percentile).
        var threshold = Math.Max(sorted[(int)(blocks * 0.95)] * LoudFloor, speech * 0.25f);

        // Loud windows before each window, to count the sound in a stretch of blocks.
        var loud = new int[blocks * BlockWindows + 1];
        for (int i = 0; i < loud.Length - 1; i++) loud[i + 1] = loud[i] + (windowRms[i] >= threshold ? 1 : 0);
        int Sound(int from, int to) => loud[Math.Clamp(to, 0, blocks) * BlockWindows] - loud[Math.Clamp(from, 0, blocks) * BlockWindows];

        bool Active(int b) => b >= 0 && b < blocks && level[b] >= threshold;
        bool SpeechAt(int b)
        {
            int c = 0;
            for (int k = 0; k < Span; k++) if (Active(b + k)) c++;
            return c >= MinActive || Sound(b, b + WordSpan) >= WordWindows;
        }
        bool SpeechBefore(int b)
        {
            int c = 0;
            for (int k = 0; k < Span; k++) if (Active(b - k)) c++;
            return c >= MinActive || Sound(b - WordSpan + 1, b + 1) >= WordWindows;
        }

        int first = 0;
        while (first < blocks && !SpeechAt(first)) first++;
        if (first >= blocks) return null;
        int last = blocks - 1;
        while (last > first && !SpeechBefore(last)) last--;
        // the first block of the run that counts as speech, and the last one
        while (first < last && !Active(first)) first++;
        while (last > first && !Active(last)) last--;

        double block = BlockWindows * Window, length = n * Window;
        double start = Math.Max(0, first * block - margin), end = Math.Min(length, (last + 1) * block + margin);
        // Keeping only a small part is right when somebody forgot to stop the recording, and wrong when all that stood out
        // was a bump: it needs a sentence worth of sound.
        if (end - start < length / 3 && Sound(first, last + 1) < ShortKeepWindows) return null;
        return start + (length - end) < minRemoved ? null : (start, end);
    }
}
