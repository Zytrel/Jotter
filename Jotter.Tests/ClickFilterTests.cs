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

    [Fact]
    public void The_gain_fades_between_window_centres()
    {
        var gains = new[] { 1f, 0f, 1f };
        Assert.Equal(1f, ClickFilter.GainAt(gains, 0, 10));
        Assert.InRange(ClickFilter.GainAt(gains, 14, 10), 0f, 0.1f);
        Assert.InRange(ClickFilter.GainAt(gains, 9, 10), 0.4f, 0.6f);
        Assert.Equal(1f, ClickFilter.GainAt(gains, 29, 10));
    }
}
