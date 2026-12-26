using Jotter.Core;

namespace Jotter.Tests;

public class ClickFilterTests
{
    const int Rate = 48000;
    static readonly int WindowFrames = (int)(Rate * ClickFilter.Window);

    /// <summary>Window RMS and mean step of a mono signal, as the desktop measures them.</summary>
    static (List<float> Rms, List<float> Steps) Measure(float[] samples)
    {
        List<float> rms = new(), steps = new();
        float previous = 0;
        for (int w = 0; w + WindowFrames <= samples.Length; w += WindowFrames)
        {
            double sum = 0, step = 0;
            for (int i = w; i < w + WindowFrames; i++) { sum += samples[i] * samples[i]; step += Math.Abs(samples[i] - previous); previous = samples[i]; }
            rms.Add((float)Math.Sqrt(sum / WindowFrames));
            steps.Add((float)(step / WindowFrames));
        }
        return (rms, steps);
    }

    static void Add(float[] s, double from, double seconds, double frequency, double amplitude)
    {
        int start = (int)(from * Rate), count = (int)(seconds * Rate);
        for (int i = 0; i < count && start + i < s.Length; i++)
            s[start + i] += (float)(amplitude * Math.Sin(2 * Math.PI * frequency * i / Rate));
    }

    static float[] Noise(double seconds, double level, int seed = 1)
    {
        var random = new Random(seed);
        var s = new float[(int)(seconds * Rate)];
        for (int i = 0; i < s.Length; i++) s[i] = (float)((random.NextDouble() * 2 - 1) * level);
        return s;
    }

    static float[]? Gains(float[] s) { var (rms, steps) = Measure(s); return ClickFilter.Gains(rms, steps, Rate); }

    [Fact]
    public void A_loud_low_thump_in_quiet_surroundings_is_turned_down()
    {
        var s = Noise(3, 0.002);
        Add(s, 0.06, 0.04, 120, 0.6);          // record button
        Add(s, 1.5, 0.8, 1800, 0.05);           // speech-like sound later on
        var gains = Gains(s)!;
        Assert.NotNull(gains);
        int thump = (int)(0.08 / ClickFilter.Window);
        Assert.True(gains[thump] < 0.05f);
        Assert.All(gains.Skip((int)(1.4 / ClickFilter.Window)), g => Assert.Equal(1f, g));
    }

    [Fact]
    public void Consonants_and_syllables_are_left_alone()
    {
        var s = Noise(3, 0.002);
        Add(s, 0.5, 0.015, 4000, 0.3);          // short, high burst ("t")
        Add(s, 1.0, 0.25, 180, 0.3);            // low, but a whole syllable long
        Add(s, 2.0, 0.03, 200, 0.03);           // low and short, but not far above the surroundings
        Assert.Null(Gains(s));
    }

    [Fact]
    public void A_thump_during_speech_is_measured_against_the_speech()
    {
        var s = Noise(3, 0.002);
        Add(s, 0.5, 2, 1500, 0.03);             // speech
        Add(s, 1.5, 0.03, 100, 0.2);            // a soft knock: under 20 times the speech level
        Assert.Null(Gains(s));
        Add(s, 1.5, 0.03, 100, 0.9);            // a hard knock: far above it
        Assert.NotNull(Gains(s));
    }

    /// <summary>A watch: nothing at all at first, then the low bump of its microphone, swinging out for a good third of a second.</summary>
    static float[] WatchStart()
    {
        var s = Noise(3, 0.00003);
        Array.Clear(s, 0, (int)(0.145 * Rate));
        int from = (int)(0.145 * Rate);
        for (int i = 0; i < (int)(0.4 * Rate); i++)
            s[from + i] += (float)(0.012 * Math.Exp(-i / (0.08 * Rate)) * Math.Sin(2 * Math.PI * 40 * i / Rate));
        return s;
    }

    [Fact]
    public void The_pop_of_a_microphone_that_is_switched_on_is_turned_down()
    {
        var s = WatchStart();
        Add(s, 2.0, 0.8, 1800, 0.004);          // quiet speech, far below the level of a thump
        var gains = Gains(s)!;
        Assert.NotNull(gains);
        Assert.True(gains[(int)(0.16 / ClickFilter.Window)] < 0.1f);
        Assert.All(gains.Take((int)(0.14 / ClickFilter.Window)), g => Assert.Equal(1f, g));
        Assert.All(gains.Skip((int)(0.65 / ClickFilter.Window)), g => Assert.Equal(1f, g));
        // What is left of it is as loud as the noise after it: nothing a silence trim would take for a word.
        var (rms, _) = Measure(s);
        for (int i = 0; i < (int)(0.65 / ClickFilter.Window); i++) Assert.True(rms[i] * gains[i] < 0.00005f, $"window {i}");
    }

    [Fact]
    public void A_word_spoken_as_the_recording_starts_is_left_alone()
    {
        var word = Noise(3, 0.0003);
        Array.Clear(word, 0, (int)(0.145 * Rate));
        Add(word, 0.16, 0.3, 900, 0.01);        // "Yes." at once, then a pause
        Assert.Null(Gains(word));

        var talk = WatchStart();
        Add(talk, 0.3, 2.5, 1500, 0.01);        // talking from the start: the pop is no louder than the speech
        Assert.Null(Gains(talk));

        var running = Noise(3, 0.0003);         // no silence at the start: the microphone was on already
        Add(running, 0.145, 0.3, 40, 0.012);
        Assert.Null(Gains(running));
    }

    [Fact]
    public void The_gain_fades_between_window_centres()
    {
        var gains = new[] { 1f, 0f, 1f };
        Assert.Equal(1f, ClickFilter.GainAt(gains, 0, 10));
        Assert.InRange(ClickFilter.GainAt(gains, 14, 10), 0f, 0.1f);
        Assert.InRange(ClickFilter.GainAt(gains, 9, 10), 0.4f, 0.6f);
        Assert.Equal(1f, ClickFilter.GainAt(gains, 29, 10));
    }

    /// <summary>The filter as it was before the sliding median: the surroundings sorted again for every window.</summary>
    static float[]? Reference(IReadOnlyList<float> rms, IReadOnlyList<float> meanStep, int sampleRate)
    {
        int n = rms.Count;
        if (n == 0 || meanStep.Count != n) return null;
        int context = (int)Math.Round(ClickFilter.Context / ClickFilter.Window), maxWindows = (int)Math.Round(ClickFilter.MaxLength / ClickFilter.Window);
        var median = new float[n];
        float Median(int i)
        {
            if (median[i] > 0) return median[i];
            var scratch = new List<float>();
            for (int j = Math.Max(0, i - context); j <= Math.Min(n - 1, i + context); j++) scratch.Add(rms[j]);
            scratch.Sort();
            return median[i] = Math.Max(1e-5f, scratch[scratch.Count / 2]);
        }
        bool Loud(int i) => rms[i] > ClickFilter.MinLevel && rms[i] > ClickFilter.EventRatio * Median(i);
        float[]? gains = null;
        for (int i = 0; i < n; i++)
        {
            if (!Loud(i)) continue;
            int end = i;
            for (int j = i + 1; j < n && j <= end + 3; j++) if (Loud(j)) end = j;
            if (end - i + 1 <= maxWindows)
            {
                double sumRms = 0, sumStep = 0; float max = 0;
                for (int j = i; j <= end; j++) { sumRms += rms[j]; sumStep += meanStep[j]; max = Math.Max(max, rms[j]); }
                var frequency = sumRms > 0 ? sumStep / sumRms * sampleRate / 5.66 : 0;
                var background = Median(i);
                if (max >= ClickFilter.MinRatio * background && frequency < ClickFilter.MaxFrequency)
                {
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

    [Theory]
    [InlineData(1, 5)]       // shorter than the surroundings
    [InlineData(2, 60)]
    [InlineData(3, 2000)]
    [InlineData(4, 20000)]
    public void The_sliding_median_gives_exactly_the_former_result(int seed, int windows)
    {
        var random = new Random(seed);
        var rms = new float[windows]; var steps = new float[windows];
        for (int i = 0; i < windows; i++)
        {
            // Quiet stretches, speech, repeated values and loud low thumps, so that every branch is taken.
            var r = random.NextDouble();
            rms[i] = r < 0.3 ? 0.001f : r < 0.4 ? 0.05f : r < 0.97 ? (float)(0.01 + random.NextDouble() * 0.1) : (float)(0.5 + random.NextDouble() * 0.4);
            steps[i] = rms[i] * (float)(random.NextDouble() < 0.5 ? 0.02 : 0.5);
        }
        var expected = Reference(rms, steps, Rate);
        var actual = ClickFilter.Gains(rms, steps, Rate);
        Assert.Equal(expected, actual);
        if (windows >= 2000) Assert.NotNull(actual);   // the thumps were found, so the comparison covers the gains too
    }
}

