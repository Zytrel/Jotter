using System.IO;
using System.Runtime.InteropServices;
using Jotter.Core;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Jotter.App;

/// <summary>Records with WASAPI in shared mode; Windows brings the sound to the wanted sample rate and to mono.</summary>
public sealed class WindowsRecorder : IAudioRecorder
{
    public (string? Default, IReadOnlyList<Microphone> All) Microphones()
    {
        using var devices = new MMDeviceEnumerator();
        var all = new List<Microphone>();
        foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (d) all.Add(new(d.ID, d.FriendlyName));
        string? standard = null;
        if (devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
            using (var d = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)) standard = d.FriendlyName;
        return (standard, all);
    }

    public IMicrophoneCapture Open(string microphoneId, int sampleRate)
    {
        // On a thread without a dispatcher: the events then come on the recording thread and do not wait for the window.
        if (SynchronizationContext.Current != null) return Task.Run(() => Open(microphoneId, sampleRate)).GetAwaiter().GetResult();
        using var devices = new MMDeviceEnumerator();
        return new Capture(microphoneId.Length > 0 ? devices.GetDevice(microphoneId) : devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console), sampleRate);
    }

    sealed class Capture : IMicrophoneCapture
    {
        readonly MMDevice device;
        readonly WasapiCapture capture;
        volatile bool closing;

        public event Action<ReadOnlyMemory<byte>>? Data;
        public event Action<Exception?>? Ended;

        public Capture(MMDevice device, int sampleRate)
        {
            this.device = device;
            try { capture = new WasapiCapture(device, false, 200) { WaveFormat = new WaveFormat(sampleRate, 16, 1) }; }
            catch { device.Dispose(); throw; }
            capture.DataAvailable += (_, e) => { if (e.BytesRecorded > 0) Data?.Invoke(e.Buffer.AsMemory(0, e.BytesRecorded)); };
            capture.RecordingStopped += (_, e) => { if (!closing) Ended?.Invoke(e.Exception); };
        }

        public void Start() => capture.StartRecording();

        public void Dispose()
        {
            closing = true;
            capture.Dispose();   // waits for the recording thread
            device.Dispose();
        }
    }

    public void EncodeM4a(string wav, string target, int bitRate)
    {
        var (sound, rate) = RawWav.Open(wav);
        using (sound) MediaFoundationEncoder.EncodeToAac(new Pcm(sound, new WaveFormat(rate, 16, 1)), target, bitRate);
        // The raw recording is deleted on the strength of this file, so it has to hold all of it.
        TimeSpan length, wanted = RawWav.Length(wav);
        using (var reader = new MediaFoundationReader(target)) length = reader.TotalTime;
        if (length < wanted - TimeSpan.FromMilliseconds(500)) throw new InvalidDataException($"The encoded recording is too short: {length} instead of {wanted}");
    }

    sealed class Pcm(Stream sound, WaveFormat format) : IWaveProvider
    {
        public WaveFormat WaveFormat => format;
        public int Read(byte[] buffer, int offset, int count) => sound.ReadAtLeast(buffer.AsSpan(offset, count), count, throwOnEndOfStream: false) & ~1;
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint Continuous = 0x80000000, SystemRequired = 1;

    /// <summary>Belongs to the calling thread: call both times from the UI thread.</summary>
    public void KeepAwake(bool on) => SetThreadExecutionState(on ? Continuous | SystemRequired : Continuous);
}
