namespace Jotter.Core;

/// <summary>Fills a buffer with the next samples (interleaved, -1 to 1) and returns how many there were; 0 at the end.</summary>
public delegate int SampleReader(float[] buffer, int offset, int count);

/// <summary>
/// The steady background noise of a recording (hiss, hum, fans), learned from the recording itself: per channel and frequency
/// the level that is there even in its quieter moments. <see cref="NoiseReducer"/> turns it down. The same numbers as in the
/// Android app (NoiseReducer.kt), so a recording sounds the same whichever device cleaned it.
/// </summary>
public sealed class NoiseProfile
{
    /// <summary>The share of the quietest moments the noise level is read from.</summary>
    const double Quiet = 0.2;
    const double Lowest = -14;
    const int PerDecade = 20, Buckets = 440;

    internal float[][] Power { get; }
    internal int Size { get; }

    NoiseProfile(float[][] power, int size) { Power = power; Size = size; }

    internal static int SizeFor(int sampleRate)
    {
        // The power of two from about 32 ms on.
        var size = 64;
        while (size < (int)(sampleRate * 0.032)) size *= 2;
        return size;
    }

    internal static float[] Window(int size)
    {
        var window = new float[size];
        for (var i = 0; i < size; i++) window[i] = (float)Math.Sin(Math.PI * i / size);
        return window;
    }

    /// <summary>Reads the whole recording; null when <paramref name="cancelled"/> says so.</summary>
    public static NoiseProfile? Measure(SampleReader read, int sampleRate, int channels, Func<bool>? cancelled = null)
    {
        channels = Math.Max(1, channels);
        int size = SizeFor(sampleRate), bins = size / 2 + 1;
        var window = Window(size);
        var fft = new Fft(size);
        var counts = new int[channels][];
        var frames = new float[channels][];
        for (var c = 0; c < channels; c++) { counts[c] = new int[bins * Buckets]; frames[c] = new float[size]; }
        var re = new float[size];
        var im = new float[size];
        var buffer = new float[4096 * channels];
        var filled = 0;
        for (int n; (n = read(buffer, 0, buffer.Length)) > 0;)
        {
            if (cancelled?.Invoke() == true) return null;
            for (var i = 0; i + channels <= n; i += channels)
            {
                for (var c = 0; c < channels; c++) frames[c][filled] = buffer[i + c];
                if (++filled < size) continue;
                for (var c = 0; c < channels; c++)
                {
                    var frame = frames[c];
                    // Digital silence (a microphone that is not on yet) says nothing about the noise.
                    if (frame.AsSpan().ContainsAnyExcept(0f))
                    {
                        for (var k = 0; k < size; k++) { re[k] = frame[k] * window[k]; im[k] = 0; }
                        fft.Transform(re, im, inverse: false);
                        for (var k = 0; k < bins; k++) counts[c][k * Buckets + Bucket(re[k] * re[k] + im[k] * im[k])]++;
                    }
                    Array.Copy(frame, size / 2, frame, 0, size / 2);
                }
                filled = size / 2;
            }
        }
        var power = new float[channels][];
        for (var c = 0; c < channels; c++)
        {
            power[c] = new float[bins];
            for (var k = 0; k < bins; k++)
            {
                var histogram = counts[c].AsSpan(k * Buckets, Buckets);
                long all = 0;
                foreach (var h in histogram) all += h;
                var wanted = all * Quiet;
                long seen = 0;
                var b = 0;
                while (b < Buckets - 1 && seen + histogram[b] <= wanted) seen += histogram[b++];
                // The power of noise is spread exponentially: this turns the level of the quiet share into its mean.
                power[c][k] = (float)(Math.Pow(10, (b + 0.5) / PerDecade + Lowest) / -Math.Log(1 - Quiet));
            }
        }
        return new NoiseProfile(power, size);
    }

    static int Bucket(float power) =>
        power <= 0 ? 0 : (int)Math.Clamp(Math.Floor((Math.Log10(power) - Lowest) * PerDecade), 0, Buckets - 1);
}

/// <summary>
/// Turns the steady noise of a recording down while it is read. What stands clearly above the noise, such as speech, stays; the
/// rest is turned down by up to 20 dB. Noise that changes quickly (traffic, other voices) is hardly affected. Gives exactly as
/// many samples as it takes in, at the same moments.
/// </summary>
public sealed class NoiseReducer
{
    /// <summary>The noise counts a bit louder than measured, so its peaks go too.</summary>
    const float Over = 1.5f;
    /// <summary>How much of the gain comes from the frame before.</summary>
    const float Smooth = 0.98f;
    /// <summary>The most a frequency is turned down (-20 dB); muting it completely sounds hollow.</summary>
    const float Least = 0.1f;

    readonly SampleReader source;
    readonly NoiseProfile noise;
    readonly int channels, size, hop, bins;
    readonly float[] window, re, im, gains, input, output;
    readonly float[][] frames, sum, clean;   // clean: what was left of each frequency in the frame before; it steadies the gain, so the rest of the noise does not warble
    readonly Fft fft;
    int inAt, inEnd, outAt, outEnd;
    int skip;                                // the first output frames lie before the start of the recording
    bool ended;
    long taken, given;

    public NoiseReducer(SampleReader source, int channels, NoiseProfile noise)
    {
        this.source = source; this.noise = noise; this.channels = Math.Max(1, channels);
        if (noise.Power.Length != this.channels) throw new ArgumentException("The noise was measured with another number of channels.", nameof(noise));
        size = noise.Size; hop = size / 4; bins = size / 2 + 1; skip = size - hop;
        window = NoiseProfile.Window(size);
        fft = new Fft(size);
        re = new float[size]; im = new float[size]; gains = new float[bins];
        input = new float[4096 * this.channels]; output = new float[hop * this.channels];
        float[][] PerChannel(int length) => Enumerable.Range(0, this.channels).Select(_ => new float[length]).ToArray();
        frames = PerChannel(size); sum = PerChannel(size); clean = PerChannel(bins);
    }

    public int Read(float[] buffer, int offset, int count)
    {
        var n = 0;
        while (n + channels <= count)
        {
            if (outAt == outEnd && !Step()) break;
            var take = Math.Min(outEnd - outAt, (count - n) / channels * channels);
            Array.Copy(output, outAt, buffer, offset + n, take);
            n += take;
            outAt += take;
        }
        return n;
    }

    /// <summary>Takes the next hop in and gives as much out; false at the end.</summary>
    bool Step()
    {
        if (ended && given >= taken) return false;
        foreach (var frame in frames) Array.Copy(frame, hop, frame, 0, size - hop);
        for (var i = size - hop; i < size; i++)
        {
            if (!ended && inAt >= inEnd)
            {
                var n = source(input, 0, input.Length);
                if (n < channels) ended = true; else { inAt = 0; inEnd = n / channels * channels; }
            }
            if (ended) { for (var c = 0; c < channels; c++) frames[c][i] = 0; continue; }
            for (var c = 0; c < channels; c++) frames[c][i] = input[inAt + c];
            inAt += channels;
            taken++;
        }
        for (var c = 0; c < channels; c++) Process(c);
        outAt = outEnd = 0;
        for (var i = 0; i < hop; i++)
        {
            if (skip > 0) { skip--; continue; }
            if (given >= taken) break;
            // The squared windows of four overlapping frames add up to 2.
            for (var c = 0; c < channels; c++) output[outEnd++] = sum[c][i] * 0.5f;
            given++;
        }
        return true;
    }

    void Process(int c)
    {
        var added = sum[c];
        Array.Copy(added, hop, added, 0, size - hop);   // the first hop was given out in the step before
        Array.Clear(added, size - hop, hop);
        for (var i = 0; i < size; i++) { re[i] = frames[c][i] * window[i]; im[i] = 0; }
        fft.Transform(re, im, inverse: false);
        for (var k = 0; k < bins; k++)
        {
            var power = re[k] * re[k] + im[k] * im[k];
            var level = Math.Max(noise.Power[c][k] * Over, 1e-12f);
            var ratio = Smooth * clean[c][k] / level + (1 - Smooth) * Math.Max(power / level - 1, 0);
            gains[k] = Math.Max(ratio / (1 + ratio), Least);
            clean[c][k] = gains[k] * gains[k] * power;
        }
        for (var k = 0; k < bins; k++)
        {
            var g = (gains[Math.Max(k - 1, 0)] + 2 * gains[k] + gains[Math.Min(k + 1, bins - 1)]) / 4;
            re[k] *= g; im[k] *= g;
            if (k > 0 && k < size / 2) { re[size - k] *= g; im[size - k] *= g; }
        }
        fft.Transform(re, im, inverse: true);
        for (var i = 0; i < size; i++) added[i] += re[i] * window[i];
    }
}

/// <summary>Radix-2 transform of a fixed power-of-two length; the inverse divides by it.</summary>
sealed class Fft
{
    readonly int n;
    readonly float[] cosines, sines;

    public Fft(int n)
    {
        this.n = n;
        cosines = new float[n / 2]; sines = new float[n / 2];
        for (var i = 0; i < n / 2; i++) { cosines[i] = (float)Math.Cos(2 * Math.PI * i / n); sines[i] = (float)Math.Sin(2 * Math.PI * i / n); }
    }

    public void Transform(float[] re, float[] im, bool inverse)
    {
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j |= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        var sign = inverse ? 1f : -1f;
        for (var length = 2; length <= n; length *= 2)
        {
            var stride = n / length;
            for (var start = 0; start < n; start += length)
                for (var k = 0; k < length / 2; k++)
                {
                    float wr = cosines[k * stride], wi = sign * sines[k * stride];
                    int a = start + k, b = a + length / 2;
                    float tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                }
        }
        if (inverse) for (var i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }
}
