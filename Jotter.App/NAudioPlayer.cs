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

    /// <summary>The loudness of a recording in slices (0 … 1) for the waveform; see <see cref="AudioTools.Analyze"/>.</summary>
    public static float[]? Peaks(string path, int slices, Func<bool> cancelled) => AudioTools.Analyze(path, slices, cancelled)?.Peaks;

    sealed class Playback : IAudioPlayback
    {
        readonly MediaFoundationReader reader;
        readonly WaveOutEvent output = new();
        readonly Stretched? stretched;   // only for speeds other than 1; normal speed plays the decoder output directly

        public event Action? Stopped;

        public Playback(string path, double speed)
        {
            reader = new MediaFoundationReader(path);
            this.speed = Math.Abs(speed - 1) < 0.01 ? 1 : speed;
            try
            {
                if (Math.Abs(speed - 1) < 0.01) output.Init(reader);
                else output.Init(stretched = new Stretched(reader.ToSampleProvider(), speed));
                output.PlaybackStopped += (_, _) => Stopped?.Invoke();
            }
            catch { Dispose(); throw; }
        }

        public TimeSpan Duration => reader.TotalTime;

        // The decoder runs ahead of what is heard by the output buffers and moves in chunks, so the position is the place of the
        // last seek plus what the sound card has actually played since then (times the speed): smooth and in step with the sound.
        TimeSpan seekedTo;
        long playedAtSeek;
        readonly double speed = 1;

        public TimeSpan Position
        {
            get
            {
                var bytesPerSecond = output.OutputWaveFormat?.AverageBytesPerSecond ?? 0;
                if (bytesPerSecond <= 0) return reader.CurrentTime;
                var played = TimeSpan.FromSeconds((Played() - playedAtSeek) / (double)bytesPerSecond * speed);
                var pos = seekedTo + played;
                return pos > reader.TotalTime ? reader.TotalTime : pos;
            }
            set
            {
                if (stretched == null) reader.CurrentTime = value;
                else lock (stretched.Gate) { reader.CurrentTime = value; stretched.Stretcher.Reset(); }
                seekedTo = value;
                playedAtSeek = Played();
            }
        }

        long lastPlayed;
        bool outputGone;

        /// <summary>
        /// What the sound card has played so far, in bytes. Asking fails once the output device is gone (headphones unplugged while
        /// playing); the position is read for every frame on the UI thread, so that must not end the app: the last value stays.
        /// </summary>
        long Played()
        {
            try { return lastPlayed = output.GetPosition(); }
            catch (Exception ex)
            {
                if (!outputGone) { outputGone = true; Log.Info("The audio output no longer tells its position: " + ex.Message); }
                return lastPlayed;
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
