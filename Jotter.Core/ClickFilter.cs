namespace Jotter.Core;

/// <summary>
/// Finds short, low thumps such as the press of the record button or a knock against the phone, so they can be
/// turned down before normalizing and trimming. Such a thump can be many times louder than the speech: it limits
/// the normalizing gain (peaks stay below -1 dBFS) and fools the silence trim into keeping only the thump.
/// Speech is left alone: a thump must be short, far louder than its surroundings and low in pitch,
/// while consonants are high and syllables last longer.
/// The pop of a microphone that is switched on is turned down as well (<see cref="MicrophoneStart"/>).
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
    /// <summary>Below this RMS (-80 dBFS) the microphone is not on yet.</summary>
    public const float Silent = 1e-4f;
    /// <summary>This long after it was switched on a microphone has settled.</summary>
    public const double StartLength = 0.5;

    /// <summary>
    /// Gain per window (1 = untouched, null = no thump found). <paramref name="rms"/> is the RMS of each
    /// <see cref="Window"/> of all channels mixed, <paramref name="meanStep"/> the mean absolute difference between
    /// neighbouring samples in the same window, which rises with the pitch of the sound.
    /// </summary>
    public static float[]? Gains(IReadOnlyList<float> rms, IReadOnlyList<float> meanStep, int sampleRate)
    {
        int n = rms.Count;
        if (n == 0 || meanStep.Count != n) return null;
        int context = (int)Math.Round(Context / Window), maxWindows = (int)Math.Round(MaxLength / Window);
        var gains = MicrophoneStart(rms, meanStep, sampleRate);
        bool any = false;
        for (int i = 0; i < n && !any; i++) any = rms[i] > MinLevel;
        if (!any) return gains;   // nothing loud enough to be a thump
        var median = Medians(rms, context);
        float Median(int i) => median[i];
        bool Loud(int i) => rms[i] > MinLevel && rms[i] > EventRatio * Median(i);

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
    /// The pop of a microphone that is switched on, turned down to what is heard after it; null when the recording has none.
    /// A watch delivers nothing at all for the first moment of a recording, then a low bump that swings out for up to half a
    /// second. It is too quiet to be a thump by the rules above, but in a quiet recording it sounded as long as a short word, and
    /// the silence before the first word was not trimmed. It counts when the recording starts with silence, the sound after it
    /// has faded within <see cref="StartLength"/>, stands out by <see cref="EventRatio"/> and is low in pitch. A word spoken at
    /// once is higher, and speech that goes on is the level it would be measured against: both stay as they are.
    /// </summary>
    static float[]? MicrophoneStart(IReadOnlyList<float> rms, IReadOnlyList<float> meanStep, int sampleRate)
    {
        int n = rms.Count, span = (int)Math.Round(StartLength / Window), context = (int)Math.Round(Context / Window);
        int on = 0;
        while (on < n && rms[on] < Silent) on++;
        if (on == 0 || on + span + context > n) return null;
        // What is heard once it has settled: the median of the quarter second after it.
        var after = new float[context];
        for (int i = 0; i < context; i++) after[i] = rms[on + span + i];
        Array.Sort(after);
        var background = Math.Max(1e-5f, after[context / 2]);
        int end = on + span;
        while (end > on && rms[end - 1] <= 2 * background) end--;
        double sumRms = 0, sumStep = 0; float max = 0;
        for (int i = on; i < end; i++)
        {
            if (rms[i] <= 2 * background) continue;   // the pitch of what stands out, not of the noise in between
            sumRms += rms[i]; sumStep += meanStep[i]; max = Math.Max(max, rms[i]);
        }
        if (max < EventRatio * background || sumStep / sumRms * sampleRate / 5.66 >= MaxFrequency) return null;
        var gains = Enumerable.Repeat(1f, n).ToArray();
        for (int i = on; i < end; i++) gains[i] = Math.Min(1f, background / Math.Max(rms[i], 1e-9f));
        return gains;
    }

    /// <summary>
    /// The median of the windows around each window (<paramref name="context"/> each way, fewer at the edges), at least 1e-5.
    /// The surroundings are kept sorted while they slide along: each step takes one value out and puts one in, instead of
    /// sorting all of them again for every window (that took over a second for a 30-minute recording, and longer on a phone).
    /// </summary>
    static float[] Medians(IReadOnlyList<float> rms, int context)
    {
        int n = rms.Count;
        var result = new float[n];
        var sorted = new float[Math.Min(n, 2 * context + 1)];
        int count = 0;
        void Insert(float v)
        {
            int at = Array.BinarySearch(sorted, 0, count, v);
            if (at < 0) at = ~at;
            Array.Copy(sorted, at, sorted, at + 1, count - at);
            sorted[at] = v; count++;
        }
        void Remove(float v)
        {
            int at = Array.BinarySearch(sorted, 0, count, v);   // equal values are the same value: any of them will do
            Array.Copy(sorted, at + 1, sorted, at, count - at - 1);
            count--;
        }
        for (int j = 0; j <= Math.Min(n - 1, context); j++) Insert(rms[j]);
        for (int i = 0; i < n; i++)
        {
            if (i > 0)
            {
                if (i - context - 1 >= 0) Remove(rms[i - context - 1]);   // out first: the buffer holds one full window
                if (i + context <= n - 1) Insert(rms[i + context]);
            }
            result[i] = Math.Max(1e-5f, sorted[count / 2]);
        }
        return result;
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
