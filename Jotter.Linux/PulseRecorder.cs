using System.Runtime.InteropServices;
using Jotter.Core;

namespace Jotter.Linux;

/// <summary>Records through the sound server, which brings the sound to the wanted sample rate. Encodes with FFmpeg.</summary>
public sealed class PulseRecorder : IAudioRecorder
{
    readonly SleepBlocker sleep = new();

    static bool IsMicrophone(Pulse.Source s) => !s.Monitor && !s.Unplugged;

    public (string? Default, IReadOnlyList<Microphone> All) Microphones()
    {
        using var server = new PulseConnection();
        var (standard, sources) = server.Sources();
        var all = sources.Where(IsMicrophone).Select(s => new Microphone(s.Id, s.Name)).ToList();
        return (all.Find(m => m.Id == standard)?.Name ?? all.FirstOrDefault()?.Name, all);
    }

    public bool HasMicrophone()
    {
        try
        {
            using var server = new PulseConnection();
            return server.Sources().All.Any(IsMicrophone);
        }
        catch (Exception ex) when (ex is IOException or DllNotFoundException)
        {
            Log.Info("No sound server, so no microphone: " + ex.Message);
            return false;
        }
    }

    public IDisposable WatchMicrophones(Action changed) => new Watch(changed);

    sealed class Watch : IDisposable
    {
        readonly PulseConnection server = new();
        readonly Pulse.Event heard;

        public Watch(Action changed)
        {
            heard = (_, _, _, _) => changed();
            server.Locked(() =>
            {
                Pulse.pa_context_set_subscribe_callback(server.Context, heard, IntPtr.Zero);
                PulseConnection.Forget(Pulse.pa_context_subscribe(server.Context, Pulse.SourceChanges, IntPtr.Zero, IntPtr.Zero));
            });
        }

        public void Dispose() { server.Dispose(); GC.KeepAlive(heard); }
    }

    public IMicrophoneCapture Open(string microphoneId, int sampleRate) => new Capture(microphoneId, sampleRate);

    sealed class Capture : IMicrophoneCapture
    {
        readonly PulseConnection server = new();
        readonly string id;
        readonly int sampleRate;
        readonly Pulse.Notify stateChanged;
        readonly Pulse.Request arrived;
        IntPtr stream;
        volatile bool closing;
        bool started;

        public int Channels { get; }
        public event Action<ReadOnlyMemory<byte>>? Data;
        public event Action<Exception?>? Ended;

        public Capture(string microphoneId, int sampleRate)
        {
            this.sampleRate = sampleRate;
            stateChanged = (_, _) => StateChanged();
            arrived = (_, _, _) => Arrived();
            try
            {
                var (standard, sources) = server.Sources();
                var microphones = sources.Where(IsMicrophone).ToList();
                // Without a default microphone the server would hand out the sound of the loudspeakers.
                var source = microphoneId.Length > 0 ? microphones.Find(s => s.Id == microphoneId) : microphones.Find(s => s.Id == standard) ?? microphones.FirstOrDefault();
                if (source == null) throw new IOException("This microphone is not connected.");
                id = source.Id;
                Channels = Math.Clamp(source.Channels, 1, 2);
            }
            catch { server.Dispose(); throw; }
        }

        public void Start()
        {
            server.Locked(() =>
            {
                var spec = new Pulse.SampleSpec { Format = Pulse.S16, Rate = (uint)sampleRate, Channels = (byte)Channels };
                stream = Pulse.pa_stream_new(server.Context, "Jotter", spec, IntPtr.Zero);
                if (stream == IntPtr.Zero) throw server.Error();
                Pulse.pa_stream_set_state_callback(stream, stateChanged, IntPtr.Zero);
                Pulse.pa_stream_set_read_callback(stream, arrived, IntPtr.Zero);
                var buffer = new Pulse.BufferAttr { MaxLength = Pulse.None, TargetLength = Pulse.None, PreBuffer = Pulse.None, MinRequest = Pulse.None, FragmentSize = (uint)(sampleRate / 20 * Channels * 2) };   // 50 ms
                // The recording stays with this microphone: once it is unplugged the recording ends instead of going on with another one.
                server.Check(Pulse.pa_stream_connect_record(stream, id, buffer, Pulse.DontMove | Pulse.AdjustLatency));
                while (Pulse.pa_stream_get_state(stream) is var state && state != Pulse.StreamReady)
                {
                    if (state is Pulse.StreamFailed or Pulse.StreamTerminated) throw server.Error();
                    server.ThrowIfGone();
                    server.Wait();
                }
                started = true;
            });
        }

        void StateChanged()
        {
            server.Signal();
            if (!started || closing || Pulse.pa_stream_get_state(stream) is not (Pulse.StreamFailed or Pulse.StreamTerminated)) return;
            started = false;
            Ended?.Invoke(new IOException("The microphone is gone."));
        }

        unsafe void Arrived()
        {
            while (!closing && Pulse.pa_stream_peek(stream, out var data, out var bytes) >= 0 && bytes > 0)
            {
                // Without data: a hole, because Jotter was too slow for a moment. Silence in its place keeps the length right.
                var piece = new byte[(int)bytes];
                if (data != IntPtr.Zero) Marshal.Copy(data, piece, 0, piece.Length);
                Pulse.pa_stream_drop(stream);
                Data?.Invoke(piece);
            }
        }

        public void Dispose()
        {
            if (closing) return;
            closing = true;
            if (stream != IntPtr.Zero)
                server.Locked(() =>
                {
                    Pulse.pa_stream_set_state_callback(stream, null, IntPtr.Zero);
                    Pulse.pa_stream_set_read_callback(stream, null, IntPtr.Zero);
                    Pulse.pa_stream_disconnect(stream);
                    Pulse.pa_stream_unref(stream);
                });
            server.Dispose();
            GC.KeepAlive(stateChanged); GC.KeepAlive(arrived);
        }
    }

    public void EncodeM4a(string wav, string target, int bitRate)
    {
        using (var sound = new RawSound(wav))
        {
            Log.Info($"The microphone gave {(sound.Report is { } r ? "two channels: " + r : "one channel")}");
            Ffmpeg.Encode("s16le", sound.SampleRate, sound.Channels, target, bitRate, sound.Read);
        }
        // The raw recording is deleted on the strength of this file, so it has to hold all of it.
        TimeSpan length = Ffmpeg.Read(target).Length, wanted = RawWav.Length(wav);
        if (length < wanted - TimeSpan.FromMilliseconds(500)) throw new InvalidDataException($"The encoded recording is too short: {length} instead of {wanted}");
    }

    public void KeepAwake(bool on) => sleep.Set(on);
}
