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

    public IAudioPlayback Open(string path) => new Playback(path);

    sealed class Playback : IAudioPlayback
    {
        readonly MediaFoundationReader reader;
        readonly WaveOutEvent output = new();

        public event Action? Stopped;

        public Playback(string path)
        {
            reader = new MediaFoundationReader(path);
            try
            {
                output.Init(reader);
                output.PlaybackStopped += (_, _) => Stopped?.Invoke();
            }
            catch { Dispose(); throw; }
        }

        public TimeSpan Duration => reader.TotalTime;
        public TimeSpan Position { get => reader.CurrentTime; set => reader.CurrentTime = value; }
        public void Play() => output.Play();
        public void Stop() => output.Stop();
        public void Dispose() { output.Dispose(); reader.Dispose(); }
    }
}
