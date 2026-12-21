namespace Jotter.Core;

/// <summary>
/// Finds short, low thumps such as the press of the record button or a knock against the phone, so they can be
/// turned down before normalizing and trimming. Such a thump can be many times louder than the speech: it limits
/// the normalizing gain (peaks stay below -1 dBFS) and fools the silence trim into keeping only the thump.
/// Speech is left alone: a thump must be short, far louder than its surroundings and low in pitch,
/// while consonants are high and syllables last longer.
/// </summary>
public static class ClickFilter
{
    /// <summary>Length of one analysis window in seconds.</summary>
    public const double Window = 0.005;
    /// <summary>Longest event that counts as a thump.</summary>
    public const double MaxLength = 0.12;
    /// <summary>How far around an event its surroundings are measured, each way.</summary>
    public const double Context = 0.25;
    /// <summary>A thump is at least this much louder (RMS) than the median of its surroundings (about 26 dB).</summary>
    public const double MinRatio = 20;
    /// <summary>A window this much above its surroundings belongs to the event (about 18 dB).</summary>
    public const double EventRatio = 8;
    /// <summary>Only events above this RMS (about -34 dBFS) are touched.</summary>
    public const float MinLevel = 0.02f;
    /// <summary>The estimated frequency of a thump stays below this; consonant bursts are far higher.</summary>
    public const double MaxFrequency = 350;

    /// <summary>
    /// Gain per window (1 = untouched, null = no thump found). <paramref name="rms"/> is the RMS of each
    /// <see cref="Window"/> of the first channel, <paramref name="meanStep"/> the mean absolute difference between
    /// neighbouring samples in the same window, which rises with the pitch of the sound.
    /// </summary>
    public static float[]? Gains(IReadOnlyList<float> rms, IReadOnlyList<float> meanStep, int sampleRate)
    {
        int n = rms.Count;
        if (n == 0 || meanStep.Count != n) return null;
        int context = (int)Math.Round(Context / Window), maxWindows = (int)Math.Round(MaxLength / Window);
        var median = new float[n];
        var scratch = new List<float>(2 * context + 1);
        float Median(int i)
        {
            if (median[i] > 0) return median[i];
            scratch.Clear();
            for (int j = Math.Max(0, i - context); j <= Math.Min(n - 1, i + context); j++) scratch.Add(rms[j]);
            scratch.Sort();
            return median[i] = Math.Max(1e-5f, scratch[scratch.Count / 2]);
        }
        bool Loud(int i) => rms[i] > MinLevel && rms[i] > EventRatio * Median(i);

        float[]? gains = null;
        for (int i = 0; i < n; i++)
        {
            if (!Loud(i)) continue;
            // The event: loud windows with gaps of at most two quiet windows (a thump can bounce).
            int end = i;
            for (int j = i + 1; j < n && j <= end + 3; j++) if (Loud(j)) end = j;
            int length = end - i + 1;
            if (length <= maxWindows)
            {
                double sumRms = 0, sumStep = 0; float max = 0;
                for (int j = i; j <= end; j++) { sumRms += rms[j]; sumStep += meanStep[j]; max = Math.Max(max, rms[j]); }
                // A sine of frequency f has a mean step of about 5.66 f / sampleRate times its RMS.
                var frequency = sumRms > 0 ? sumStep / sumRms * sampleRate / 5.66 : 0;
                var background = Median(i);
                if (max >= MinRatio * background && frequency < MaxFrequency)
                {
                    // Its fading tail belongs to it as well, up to the length limit.
                    int last = end;
                    while (last + 1 < n && last + 1 - i < maxWindows && rms[last + 1] > 2 * background) last++;
                    gains ??= Enumerable.Repeat(1f, n).ToArray();
                    for (int j = i; j <= last; j++) gains[j] = Math.Min(gains[j], Math.Min(1f, background / Math.Max(rms[j], 1e-9f)));
                }
            }
            i = end;
        }
        return gains;
    }

    /// <summary>
    /// The gain for one sample frame: linear between the centres of the windows, so a turned-down
    /// stretch fades in and out over one window instead of jumping.
    /// </summary>
    public static float GainAt(float[] gains, long frame, int windowFrames)
    {
        double position = (frame + 0.5) / windowFrames - 0.5;
        if (position <= 0) return gains[0];
        int left = (int)Math.Floor(position);
        if (left >= gains.Length - 1) return gains[^1];
        var t = (float)(position - left);
        return gains[left] + (gains[left + 1] - gains[left]) * t;
    }
}
