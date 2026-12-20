using Jotter.Core;
using NAudio.Wave;

namespace Jotter.App;

/// <summary>Playback through Media Foundation and the Windows wave output.</summary>
public sealed class NAudioPlayer : IAudioPlayer
{
    public TimeSpan Duration(string path)
    {
        using var reader = new MediaFoundationReader(path);
        return reader.TotalTime;
    }

    public IAudioPlayback Open(string path) => new Playback(path, 1);

    public IAudioPlayback Open(string path, double speed) => new Playback(path, speed);

    /// <summary>
    /// The loudness of a recording in slices (0 … 1, the loudest slice is 1) for the waveform. Decodes the whole file, so call
    /// it off the UI thread; stops early with null when "cancelled" says so.
    /// </summary>
    public static float[]? Peaks(string path, int slices, Func<bool> cancelled)
    {
        using var reader = new MediaFoundationReader(path);
        var samples = reader.ToSampleProvider();
        int channels = Math.Max(1, samples.WaveFormat.Channels);
        long totalFrames = Math.Max(1, (long)(reader.TotalTime.TotalSeconds * samples.WaveFormat.SampleRate));
        var peaks = new float[slices];
        var buffer = new float[16384 * channels];
        long frame = 0;
        for (int n; (n = samples.Read(buffer, 0, buffer.Length)) > 0;)
        {
            if (cancelled()) return null;
            for (int i = 0; i < n; i += channels, frame++)
            {
                int slice = (int)Math.Min(slices - 1, frame * slices / totalFrames);
                float v = Math.Abs(buffer[i]);
                if (v > peaks[slice]) peaks[slice] = v;
            }
        }
        float max = peaks.Max();
        if (max <= 0) return peaks;
        for (int i = 0; i < slices; i++) peaks[i] = MathF.Sqrt(peaks[i] / max);   // square root: quiet passages stay visible
        return peaks;
    }

    sealed class Playback : IAudioPlayback
    {
        readonly MediaFoundationReader reader;
        readonly WaveOutEvent output = new();
        readonly Stretched? stretched;   // only for speeds other than 1; normal speed plays the decoder output directly

        public event Action? Stopped;

        public Playback(string path, double speed)
        {
            reader = new MediaFoundationReader(path);
            try
            {
                if (Math.Abs(speed - 1) < 0.01) output.Init(reader);
                else output.Init(stretched = new Stretched(reader.ToSampleProvider(), speed));
                output.PlaybackStopped += (_, _) => Stopped?.Invoke();
            }
            catch { Dispose(); throw; }
        }

        public TimeSpan Duration => reader.TotalTime;

        public TimeSpan Position
        {
            get => reader.CurrentTime;
            set
            {
                if (stretched == null) { reader.CurrentTime = value; return; }
                lock (stretched.Gate) { reader.CurrentTime = value; stretched.Stretcher.Reset(); }
            }
        }

        public void Play() => output.Play();
        public void Stop() => output.Stop();
        public void Dispose() { output.Dispose(); reader.Dispose(); }
    }

    /// <summary>The decoder output at another speed with the pitch kept (see <see cref="TimeStretcher"/>).</summary>
    sealed class Stretched : ISampleProvider
    {
        public readonly object Gate = new();
        public readonly TimeStretcher Stretcher;

        public Stretched(ISampleProvider source, double speed)
        {
            WaveFormat = source.WaveFormat;
            Stretcher = new TimeStretcher(WaveFormat.SampleRate, WaveFormat.Channels, source.Read) { Speed = speed };
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            lock (Gate) return Stretcher.Read(buffer, offset, count);
        }
    }
}
