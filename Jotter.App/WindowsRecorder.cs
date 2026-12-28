using System.IO;
using System.Runtime.InteropServices;
using Jotter.Core;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Jotter.App;

/// <summary>Records with WASAPI in shared mode; Windows brings the sound to the wanted sample rate.</summary>
public sealed class WindowsRecorder : IAudioRecorder
{
    /// <summary>Not for the UI thread: NAudio walks through all properties of a device to find its name, about a quarter of a second each.</summary>
    public (string? Default, IReadOnlyList<Microphone> All) Microphones()
    {
        using var devices = new MMDeviceEnumerator();
        var all = new List<Microphone>();
        foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            using (d) all.Add(new(d.ID, d.FriendlyName));
        string? standard = null;
        if (devices.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Console))
            using (var d = devices.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console)) standard = all.Find(m => m.Id == d.ID)?.Name ?? d.FriendlyName;
        return (standard, all);
    }

    /// <summary>One that is only blocked by the privacy settings of Windows counts: it stays active there, just opening it fails.</summary>
    public bool HasMicrophone()
    {
        using var devices = new MMDeviceEnumerator();
        return devices.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Count > 0;
    }

    public IDisposable WatchMicrophones(Action changed) => new Watch(changed);

    /// <summary>Windows calls this on a thread of its own, which must not be held up.</summary>
    sealed class Watch : IMMNotificationClient, IDisposable
    {
        readonly MMDeviceEnumerator devices = new();
        readonly Action changed;

        public Watch(Action changed)
        {
            this.changed = changed;
            try { Marshal.ThrowExceptionForHR(devices.RegisterEndpointNotificationCallback(this)); }
            catch { devices.Dispose(); throw; }
        }

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => changed();
        public void OnDeviceAdded(string deviceId) => changed();
        public void OnDeviceRemoved(string deviceId) => changed();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { }
        public void OnPropertyValueChanged(string deviceId, PropertyKey key) { }

        public void Dispose()
        {
            devices.UnregisterEndpointNotificationCallback(this);
            devices.Dispose();
        }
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
        readonly int sampleRate;
        WasapiCapture capture;
        volatile bool closing;

        /// <summary>Two when the microphone has two or more. What it then really delivers is looked at when the recording is saved.</summary>
        public int Channels { get; }
        public event Action<ReadOnlyMemory<byte>>? Data;
        public event Action<Exception?>? Ended;

        public Capture(MMDevice device, int sampleRate)
        {
            this.device = device; this.sampleRate = sampleRate;
            try
            {
                capture = new WasapiCapture(device, false, 200);   // comes with the format the device is set to in Windows
                native = Math.Max(1, capture.WaveFormat.Channels);
                Channels = Math.Min(2, native);
            }
            catch { capture?.Dispose(); device.Dispose(); throw; }
        }
        readonly int native;

        public void Start()
        {
            // Two channels always work where the device has them; more are mixed here, and where Windows does not hand them out it mixes.
            var wanted = new[] { native, 2, 1 }.Where(n => n <= native).Distinct().ToArray();
            for (var i = 0; ; i++)
            {
                if (i > 0) capture = new WasapiCapture(device, false, 200);
                try { Start(wanted[i]); return; }
                catch (Exception ex) when (i < wanted.Length - 1)
                {
                    Log.Info($"The microphone does not start with {wanted[i]} channels: {ex.Message}");
                    capture.Dispose();
                }
            }
        }

        void Start(int channels)
        {
            capture.WaveFormat = channels > 2 ? new WaveFormatExtensible(sampleRate, 16, channels) : new WaveFormat(sampleRate, 16, channels);
            capture.DataAvailable += (_, e) =>
            {
                if (e.BytesRecorded <= 0) return;
                if (channels == Channels) { Data?.Invoke(e.Buffer.AsMemory(0, e.BytesRecorded)); return; }
                var stereo = StereoCheck.ToStereo(MemoryMarshal.Cast<byte, short>(e.Buffer.AsSpan(0, e.BytesRecorded)), channels);
                Data?.Invoke(MemoryMarshal.AsBytes(stereo.AsSpan()).ToArray());
            };
            var mine = capture;
            capture.RecordingStopped += (_, e) => { if (!closing && capture == mine) Ended?.Invoke(e.Exception); };
            capture.StartRecording();
        }

        public void Dispose()
        {
            closing = true;
            capture.Dispose();   // waits for the recording thread
            device.Dispose();
        }
    }

    public void EncodeM4a(string wav, string target, int bitRate)
    {
        using (var sound = new RawSound(wav))
        {
            Log.Info($"The microphone gave {(sound.Report is { } r ? "two channels: " + r : "one channel")}");
            MediaFoundationEncoder.EncodeToAac(new Pcm(sound), target, bitRate);
        }
        // The raw recording is deleted on the strength of this file, so it has to hold all of it.
        TimeSpan length, wanted = RawWav.Length(wav);
        using (var reader = new MediaFoundationReader(target)) length = reader.TotalTime;
        if (length < wanted - TimeSpan.FromMilliseconds(500)) throw new InvalidDataException($"The encoded recording is too short: {length} instead of {wanted}");
    }

    sealed class Pcm(RawSound sound) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = new(sound.SampleRate, 16, sound.Channels);
        public int Read(byte[] buffer, int offset, int count) => sound.Read(buffer.AsSpan(offset, count));
    }

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
    const uint Continuous = 0x80000000, SystemRequired = 1;

    /// <summary>Belongs to the calling thread: call both times from the UI thread.</summary>
    public void KeepAwake(bool on) => SetThreadExecutionState(on ? Continuous | SystemRequired : Continuous);
}
