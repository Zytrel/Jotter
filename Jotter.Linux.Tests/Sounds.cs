using System.Diagnostics;
using Jotter.Core;

namespace Jotter.Linux.Tests;

/// <summary>A folder of its own for each test, removed afterwards.</summary>
public abstract class InFolder : IDisposable
{
    protected string Dir { get; } = Directory.CreateTempSubdirectory("jotter-linux-test-").FullName;
    protected string At(string name) => Path.Combine(Dir, name);
    public virtual void Dispose() { Directory.Delete(Dir, recursive: true); GC.SuppressFinalize(this); }
}

static class Sounds
{
    public const int Rate = 44100;

    /// <summary>Something like speech: a tone whose loudness goes up and down, between two times, with a little room noise around it.</summary>
    public static float[] Speech(double seconds, double from, double to, float loud, int channels = 1, float noise = 0.0005f)
    {
        var random = new Random(1);
        var sound = new float[(int)(seconds * Rate) * channels];
        for (var i = 0; i < sound.Length / channels; i++)
        {
            var t = i / (double)Rate;
            var v = noise * (random.NextSingle() * 2 - 1);
            if (t >= from && t < to) v += loud * (float)((0.6 + 0.4 * Math.Sin(2 * Math.PI * 4 * t)) * Math.Sin(2 * Math.PI * 300 * t));
            for (var c = 0; c < channels; c++) sound[i * channels + c] = v;
        }
        return sound;
    }

    public static void Save(string path, float[] sound, int channels = 1, int bitRate = 128_000)
    {
        var at = 0;
        Ffmpeg.Encode((buffer, offset, count) =>
        {
            var n = Math.Min(count, sound.Length - at);
            Array.Copy(sound, at, buffer, offset, n);
            at += n;
            return n;
        }, Rate, channels, path, bitRate);
    }

    /// <summary>All samples of a file, as the app decodes them.</summary>
    public static float[] Load(string path, double from = 0)
    {
        using var sound = new DecodedSound(path);
        if (from > 0) sound.Seek(from);
        var all = new List<float>();
        var buffer = new float[9999];
        for (int n; (n = sound.Read(buffer, 0, buffer.Length)) > 0;) all.AddRange(buffer.AsSpan(0, n));
        return all.ToArray();
    }

    public static double Rms(IEnumerable<float> sound) => Math.Sqrt(sound.Average(v => (double)v * v));

    /// <summary>How much of a frequency is in a piece of sound (one channel), 0 to 1.</summary>
    public static double Tone(float[] sound, double frequency, int rate)
    {
        double re = 0, im = 0;
        for (var i = 0; i < sound.Length; i++) { re += sound[i] * Math.Cos(2 * Math.PI * frequency * i / rate); im += sound[i] * Math.Sin(2 * Math.PI * frequency * i / rate); }
        return 2 * Math.Sqrt(re * re + im * im) / Math.Max(1, sound.Length);
    }

    public static async Task Until(Func<bool> done, string what, int seconds = 15)
    {
        for (var clock = Stopwatch.StartNew(); !done(); await Task.Delay(20))
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException("Not within " + seconds + " s: " + what);
    }
}
