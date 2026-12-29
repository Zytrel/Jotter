using Jotter.Core;

namespace Jotter.Tests;

/// <summary>The same checks as in the Android app (NoiseReducerTest.kt).</summary>
public class NoiseReducerTests
{
    static SampleReader Reading(float[] sound)
    {
        var at = 0;
        return (buffer, offset, count) =>
        {
            var n = Math.Min(count, sound.Length - at);
            Array.Copy(sound, at, buffer, offset, n);
            at += n;
            return n;
        };
    }

    static float[] Clean(float[] sound, int rate, int channels, int chunk = 1000)
    {
        var reducer = new NoiseReducer(Reading(sound), channels, NoiseProfile.Measure(Reading(sound), rate, channels)!);
        var result = new List<float>();
        var buffer = new float[chunk + 3];
        for (int n; (n = reducer.Read(buffer, 3, chunk)) > 0;) result.AddRange(buffer.AsSpan(3, n));
        return result.ToArray();
    }

    static double Rms(float[] sound, double from, double to) => Math.Sqrt(sound[(int)from..(int)to].Average(v => (double)v * v));
    static double Db(double ratio) => 20 * Math.Log10(ratio);

    /// <summary>Four seconds of hiss with a tone from 1.5 s to 2.5 s.</summary>
    static float[] HissAndTone(int rate, int channels)
    {
        var random = new Random(1);
        return Enumerable.Range(0, 4 * rate * channels).Select(i =>
        {
            var t = (double)(i / channels) / rate;
            return (float)((t is >= 1.5 and < 2.5 ? 0.2 * Math.Sin(2 * Math.PI * 440 * t) : 0) + (random.NextDouble() - 0.5) * 0.02);
        }).ToArray();
    }

    [Theory, InlineData(16_000), InlineData(44_100), InlineData(48_000)]
    public void The_hiss_is_turned_down_and_the_tone_stays(int rate)
    {
        var dirty = HissAndTone(rate, 1);
        var clean = Clean(dirty, rate, 1);
        Assert.Equal(dirty.Length, clean.Length);
        Assert.True(Db(Rms(clean, 0, rate) / Rms(dirty, 0, rate)) < -14, "hiss before the tone");
        Assert.True(Db(Rms(clean, 3 * rate, 4 * rate) / Rms(dirty, 3 * rate, 4 * rate)) < -14, "hiss after the tone");
        Assert.True(Db(Rms(clean, 1.7 * rate, 2.3 * rate) / Rms(dirty, 1.7 * rate, 2.3 * rate)) > -1, "tone");
        // Not shifted in time: what is left differs from the dirty sound by little more than the hiss.
        Assert.True(Rms(dirty.Zip(clean, (a, b) => a - b).ToArray(), 1.7 * rate, 2.3 * rate) < 0.02, "alignment");
    }

    [Fact] public void Channels_and_length_stay_with_small_reads()
    {
        var dirty = HissAndTone(16_000, 2)[..(2 * 12_345)];
        Assert.Equal(dirty.Length, Clean(dirty, 16_000, 2, chunk: 6).Length);
        Assert.Throws<ArgumentException>(() => new NoiseReducer(Reading(dirty), 1, NoiseProfile.Measure(Reading(dirty), 16_000, 2)!));
    }

    [Fact] public void Silence_stays_silent_and_a_very_short_sound_is_kept()
    {
        Assert.Equal(new float[8000], Clean(new float[8000], 16_000, 1));
        Assert.Equal(100, Clean(HissAndTone(16_000, 1)[..100], 16_000, 1).Length);
        Assert.Empty(Clean([], 16_000, 1));
    }

    [Fact] public void Measuring_stops_when_it_is_cancelled() =>
        Assert.Null(NoiseProfile.Measure(Reading(HissAndTone(16_000, 1)), 16_000, 1, () => true));

    [Fact] public void A_recording_without_its_noise_may_be_turned_up_further()
    {
        Assert.Equal(10, Loudness.ComputeGain(1e-6 * 1000, 0.002f, 1000));
        Assert.Equal(31.6, Loudness.ComputeGain(1e-6 * 1000, 0.002f, 1000, Loudness.MaxGainDenoised));
    }
}
