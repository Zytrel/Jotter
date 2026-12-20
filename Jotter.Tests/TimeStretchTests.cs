using Jotter.Core;
using Xunit;

public class TimeStretchTests
{
    const int Rate = 16000;

    static float[] Sine(double hz, double seconds, int channels = 1)
    {
        var a = new float[(int)(Rate * seconds) * channels];
        for (int i = 0; i < a.Length / channels; i++)
            for (int c = 0; c < channels; c++) a[i * channels + c] = (float)Math.Sin(2 * Math.PI * hz * i / Rate) * 0.5f;
        return a;
    }

    static float[] Stretch(float[] input, double speed, int channels = 1, int chunk = 1000)
    {
        int pos = 0;
        var s = new TimeStretcher(Rate, channels, (buf, off, count) =>
        {
            int n = Math.Min(Math.Min(count, chunk * channels), input.Length - pos);
            Array.Copy(input, pos, buf, off, n); pos += n;
            return n;
        }) { Speed = speed };
        var result = new List<float>();
        var block = new float[777 * channels];
        for (int n; (n = s.Read(block, 0, block.Length)) > 0;) result.AddRange(block.AsSpan(0, n).ToArray());
        return result.ToArray();
    }

    /// <summary>Zero crossings per second: stays the same when only the speed changes, doubles when the pitch doubles.</summary>
    static double Crossings(float[] a)
    {
        int n = 0;
        for (int i = 1; i < a.Length; i++) if (a[i - 1] < 0 && a[i] >= 0) n++;
        return n / ((double)a.Length / Rate);
    }

    [Fact] public void Normal_speed_returns_the_input_unchanged()
    {
        var input = Sine(220, 1.0);
        var output = Stretch(input, 1);
        Assert.InRange(output.Length, input.Length, input.Length + Rate / 10);
        for (int i = 0; i < input.Length; i++) Assert.Equal((double)input[i], output[i], 4);
    }

    [Theory]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    [InlineData(0.75)]
    public void Faster_is_shorter_with_the_same_pitch(double speed)
    {
        var input = Sine(220, 3.0);
        var output = Stretch(input, speed);
        Assert.InRange(output.Length / (double)Rate, 3.0 / speed - 0.08, 3.0 / speed + 0.08);
        Assert.InRange(Crossings(output), 214, 226);
        // No clicks or dropouts: the level stays that of the input all the way through.
        for (int start = Rate / 10; start + 400 < output.Length - Rate / 10; start += 400)
        {
            float peak = 0;
            for (int i = start; i < start + 400; i++) peak = Math.Max(peak, Math.Abs(output[i]));
            Assert.InRange(peak, 0.4f, 0.6f);
        }
    }

    [Fact] public void Stereo_stays_interleaved()
    {
        var input = Sine(330, 2.0, channels: 2);
        var output = Stretch(input, 1.5, channels: 2);
        Assert.Equal(0, output.Length % 2);
        for (int i = 0; i < output.Length; i += 2) Assert.Equal((double)output[i], output[i + 1], 5);
    }

    [Fact] public void Reset_starts_over_after_a_jump()
    {
        var input = Sine(220, 2.0);
        int pos = 0;
        var s = new TimeStretcher(Rate, 1, (buf, off, count) => { int n = Math.Min(count, input.Length - pos); Array.Copy(input, pos, buf, off, n); pos += n; return n; }) { Speed = 2 };
        var block = new float[4000];
        Assert.Equal(4000, s.Read(block, 0, 4000));
        pos = 0; s.Reset();
        int total = 0;
        for (int n; (n = s.Read(block, 0, block.Length)) > 0;) total += n;
        Assert.InRange(total / (double)Rate, 0.92, 1.08);
    }
}
