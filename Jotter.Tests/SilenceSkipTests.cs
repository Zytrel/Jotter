using Jotter.Core;

namespace Jotter.Tests;

/// <summary>The sound of the player without its silences; what counts as silence is in testdata/shared/listening.json.</summary>
public class SilenceSkipTests
{
    const int Rate = 1000;   // one frame is one millisecond

    sealed class ManyPauses : IReadOnlyList<Pause>
    {
        public int Reads;
        public int Count => 100_000;
        public Pause this[int i] { get { Reads++; return new(i * 2000, i * 2000 + 1000); } }
        public IEnumerator<Pause> GetEnumerator() => Enumerable.Range(0, Count).Select(i => this[i]).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact] public void The_decoder_and_seek_find_a_late_pause_without_revisiting_all_earlier_ones()
    {
        var skips = new ManyPauses();
        const int start = 99_998 * 2000;
        var recording = new Recording(start + 4000) { At = start };
        var player = recording.Player();
        player.Skips = skips;
        player.Reset(start);
        Assert.Equal(10, player.Read(new float[10], 0, 10));
        Assert.Equal(start + 1010, recording.At);
        Assert.Equal(start + 1000, SilenceSkip.From(start + 999, skips));
        Assert.Equal(start + 1000, SilenceSkip.From(start + 1000, skips));
        Assert.Equal(start - 1, SilenceSkip.Move(start + 1000, -1, skips));
        Assert.Equal(start + 1001, SilenceSkip.Move(start + 500, 1, skips));
        Assert.InRange(skips.Reads, 1, 150);
    }

    /// <summary>A recording whose samples are their own place, so that every test sees what is heard.</summary>
    sealed class Recording(int length, int channels = 1, int seekError = 0)
    {
        public int At;
        public readonly List<double> Seeks = new();
        public int Read(float[] buffer, int offset, int count)
        {
            var frames = Math.Min(Math.Min(count / channels, 70), length - At);   // the decoder gives less than it is asked for
            for (var i = 0; i < frames * channels; i++) buffer[offset + i] = At + i / channels;
            At += frames;
            return frames * channels;
        }
        public SkippingSource Player(params Pause[] skips) => new(Rate, channels, Read, ms => { Seeks.Add(ms); At = (int)ms - seekError; }) { Skips = skips };
    }

    static float[] All(SkippingSource s, int chunk = 128)
    {
        var heard = new List<float>();
        var buffer = new float[chunk];
        for (int n; (n = s.Read(buffer, 0, chunk)) > 0;) heard.AddRange(buffer[..n]);
        return heard.ToArray();
    }

    [Fact] public void Nothing_but_the_silence_is_left_out()
    {
        var r = new Recording(3000);
        var heard = All(r.Player(new(0, 100), new(500, 1500), new(2000, 2500)));
        Assert.Equal(3000 - 100 - 1000 - 500, heard.Length);
        // Away from the cuts, where the sound fades for 5 ms, every sample is there once.
        var expected = Enumerable.Range(100, 400).Concat(Enumerable.Range(1500, 500)).Concat(Enumerable.Range(2500, 500)).Select(i => (float)i).ToArray();
        for (var i = 0; i < heard.Length; i++)
            if (i is >= 5 and < 395 or >= 405 and < 895 or >= 905) Assert.Equal(expected[i], heard[i]);
            else Assert.InRange(heard[i], 0, expected[i]);
        Assert.Equal([100, 1500, 2500], r.Seeks);
    }

    [Fact] public void Without_silence_the_sound_is_untouched()
    {
        var r = new Recording(1000, channels: 2);
        Assert.Equal(Enumerable.Range(0, 2000).Select(i => (float)(i / 2)), All(r.Player()));
        Assert.Empty(r.Seeks);
    }

    [Fact] public void Both_channels_fade_together()
    {
        var heard = All(new Recording(1000, channels: 2).Player(new Pause(400, 600)));
        Assert.Equal(1600, heard.Length);
        for (var i = 0; i < heard.Length; i += 2) Assert.Equal(heard[i], heard[i + 1]);
    }

    [Theory, InlineData(0), InlineData(20)]   // a decoder may land a little early: the next place is right again
    public void The_place_that_is_heard_jumps_with_the_sound(int seekError)
    {
        var s = new Recording(5000, seekError: seekError).Player(new(500, 1500), new(2000, 4000));
        All(s);
        Assert.Equal(0, s.PlaceAt(0));
        Assert.Equal(499, s.PlaceAt(499));
        Assert.Equal(1501, s.PlaceAt(501));
        Assert.Equal(1999, s.PlaceAt(999));
        Assert.Equal(4100, s.PlaceAt(1100));
    }

    [Fact] public void Starting_in_a_silence_starts_behind_it()
    {
        var r = new Recording(3000);
        var s = r.Player(new Pause(500, 1500));
        r.At = 700; s.Reset(700);
        Assert.Equal(1500, All(s).Length);
        Assert.Equal(1510, s.PlaceAt(10));
    }

    [Fact] public void It_can_be_switched_while_playing()
    {
        var r = new Recording(3000);
        var s = r.Player();
        var buffer = new float[1000];
        Assert.Equal(1000, s.Read(buffer, 0, 1000));
        s.Skips = [new(500, 1500)];   // in the middle of it
        Assert.Equal(500, s.Read(buffer, 0, 500));
        Assert.Equal(1600, buffer[100]);
        Assert.Equal(1600, s.PlaceAt(1100));
        s.Skips = [];
        Assert.Equal(1000, All(s).Length);
    }

    [Fact] public void Another_speed_plays_the_sound_without_the_silence()
    {
        // A tone with two seconds of silence in it.
        const int rate = 16000;
        var at = 0;
        int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, rate * 6 - at);
            for (var i = 0; i < n; i++, at++) buffer[offset + i] = at is >= rate * 2 and < rate * 4 ? 0 : 0.5f * MathF.Sin(at * 2 * MathF.PI * 200 / rate);
            return n;
        }
        var s = new SkippingSource(rate, 1, Read, ms => at = (int)(ms * rate / 1000)) { Skips = [new(2350, 3750)] };
        var heard = new List<float>();
        var fast = new TimeStretcher(rate, 1, s.Read) { Speed = 2 };
        var buffer = new float[4096];
        for (int n; (n = fast.Read(buffer, 0, buffer.Length)) > 0;) heard.AddRange(buffer[..n]);
        Assert.InRange(heard.Count / (double)rate, 2.25, 2.35);   // 4.6 s at twice the speed
        Assert.Equal(3000 + 1400, s.PlaceAt(3000), 3);
    }

    [Theory]
    [InlineData(0.0002)] [InlineData(0.004)] [InlineData(0.02)]
    public void Uneven_noise_in_a_pause_is_skipped_and_soft_speech_is_not(double noise)
    {
        // Loudness of 20 ms windows as in a real room: the noise goes up and down by a few decibels.
        var random = new Random(7);
        float Noise() => (float)(noise * Math.Exp(0.25 * (random.NextDouble() + random.NextDouble() + random.NextDouble() - 1.5) * 2));
        float Speech(double level) => (float)Math.Max(Noise(), level * (0.3 + 0.7 * random.NextDouble()));
        var levels = new List<float>();
        void Add(int n, Func<float> level) { for (var i = 0; i < n; i++) levels.Add(level()); }
        Add(500, () => Speech(0.2)); Add(500, Noise); Add(500, () => Speech(0.2)); Add(200, Noise); Add(50, () => Speech(noise * 8)); Add(200, Noise); Add(500, () => Speech(0.2));
        var skips = SilenceSkip.Find(levels);
        Assert.True(skips.Where(s => s.Start >= 10_000 && s.End <= 20_000).Sum(s => s.End - s.Start) > 8000, "the long pause is skipped: " + string.Join(" ", skips));
        Assert.DoesNotContain(skips, s => s.Start < 35_000 && s.End > 34_000);   // the soft words
        foreach (var (from, to) in new[] { (0, 10_000), (20_000, 30_000), (39_000, 49_000) }) Assert.DoesNotContain(skips, s => s.Start < to && s.End > from);
    }
}
