using Jotter.Core;
using NAudio.Wave;

namespace Jotter.App;

/// <summary>Playback through Media Foundation and the Windows wave output.</summary>
public sealed class NAudioPlayer : IAudioPlayer
{
    public TimeSpan Duration(string path)
    {
        using var reader = RecordingReader.Open(path);
        return reader.TotalTime;
    }

    public IAudioPlayback Open(string path) => new Playback(path, 1);

    public IAudioPlayback Open(string path, double speed) => new Playback(path, speed);

    sealed class Playback : IAudioPlayback
    {
        readonly MediaFoundationReader reader;
        readonly WaveOutEvent output = new();
        readonly Sound sound;

        public event Action? Stopped;

        public Playback(string path, double speed)
        {
            reader = new MediaFoundationReader(path);
            this.speed = Math.Abs(speed - 1) < 0.01 ? 1 : speed;
            try
            {
                output.Init(sound = new Sound(reader, this.speed));
                output.PlaybackStopped += (_, _) => Stopped?.Invoke();
            }
            catch { Dispose(); throw; }
        }

        public TimeSpan Duration => reader.TotalTime;

        // The decoder runs ahead of what is heard by the output buffers and moves in chunks, so the position is the place of the
        // last seek plus what the sound card has actually played since then (times the speed), and what was left out of it: smooth
        // and in step with the sound.
        long playedAtSeek;
        readonly double speed = 1;

        public TimeSpan Position
        {
            get
            {
                var bytesPerSecond = output.OutputWaveFormat?.AverageBytesPerSecond ?? 0;
                if (bytesPerSecond <= 0) return reader.CurrentTime;
                var pos = TimeSpan.FromMilliseconds(sound.Skipping.PlaceAt((Played() - playedAtSeek) * 1000.0 / bytesPerSecond * speed));
                return pos > reader.TotalTime ? reader.TotalTime : pos;
            }
            set
            {
                lock (sound.Gate) { reader.CurrentTime = value; sound.Skipping.Reset(value.TotalMilliseconds); sound.Stretcher?.Reset(); }
                playedAtSeek = Played();
            }
        }

        public IReadOnlyList<Pause> Skips { set => sound.Skipping.Skips = value; }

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

    /// <summary>The decoder output without the silence to skip and, at another speed, with the pitch kept (see <see cref="TimeStretcher"/>).</summary>
    internal sealed class Sound : ISampleProvider
    {
        public readonly object Gate = new();
        public readonly SkippingSource Skipping;
        public readonly TimeStretcher? Stretcher;

        public Sound(MediaFoundationReader reader, double speed)
        {
            var source = reader.ToSampleProvider();
            WaveFormat = source.WaveFormat;
            Skipping = new SkippingSource(WaveFormat.SampleRate, WaveFormat.Channels, source.Read, ms => reader.CurrentTime = TimeSpan.FromMilliseconds(ms));
            if (speed != 1) Stretcher = new TimeStretcher(WaveFormat.SampleRate, WaveFormat.Channels, Skipping.Read) { Speed = speed };
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            lock (Gate) return Stretcher?.Read(buffer, offset, count) ?? Skipping.Read(buffer, offset, count);
        }
    }
}
