using Jotter.Core;

namespace Jotter.Linux;

/// <summary>Playback through FFmpeg and the sound server.</summary>
public sealed class PulsePlayer : IAudioPlayer
{
    public TimeSpan Duration(string path) => Ffmpeg.Read(path).Length;

    public IAudioPlayback Open(string path) => new Playback(path, 1);

    public IAudioPlayback Open(string path, double speed) => new Playback(path, speed);

    sealed class Playback : IAudioPlayback
    {
        /// <summary>How much sound lies ready. Long enough for the jump over a pause, for which the decoder may have to start anew.</summary>
        const int BufferMs = 300;

        readonly DecodedSound sound;
        readonly SkippingSource skipping;
        readonly TimeStretcher? stretcher;
        readonly object gate = new();   // around the decoder and what follows it
        readonly double speed;
        readonly PulseConnection server;
        readonly IntPtr stream;
        readonly Pulse.Notify stateChanged;
        readonly Pulse.Request wanted;
        readonly Pulse.Done drained;
        Thread? feeder;
        volatile bool closing;
        int stoppedOnce;
        long writtenFrames;            // since the stream was made; under the lock of the server
        double framesAtSeek;           // the same, at the last seek
        int seeks;                     // counted under both locks
        bool finished, disposed;

        public event Action? Stopped;

        public Playback(string path, double speed)
        {
            this.speed = Math.Abs(speed - 1) < 0.01 ? 1 : speed;
            sound = new DecodedSound(path, maxChannels: 2);
            skipping = new SkippingSource(sound.SampleRate, sound.Channels, sound.Read, ms => sound.Seek(ms / 1000));
            if (this.speed != 1) stretcher = new TimeStretcher(sound.SampleRate, sound.Channels, skipping.Read) { Speed = this.speed };
            stateChanged = (_, _) => server!.Signal();
            wanted = (_, _, _) => server!.Signal();
            drained = (_, _, _) => { finished = true; server!.Signal(); };
            try { server = new PulseConnection(); }
            catch { sound.Dispose(); throw; }
            try
            {
                stream = server.Locked(() =>
                {
                    var spec = new Pulse.SampleSpec { Format = Pulse.Float32, Rate = (uint)sound.SampleRate, Channels = (byte)sound.Channels };
                    var s = Pulse.pa_stream_new(server.Context, "Jotter", spec, IntPtr.Zero);
                    if (s == IntPtr.Zero) throw server.Error();
                    Pulse.pa_stream_set_state_callback(s, stateChanged, IntPtr.Zero);
                    Pulse.pa_stream_set_write_callback(s, wanted, IntPtr.Zero);
                    var buffer = new Pulse.BufferAttr { MaxLength = Pulse.None, TargetLength = (uint)(sound.SampleRate * BufferMs / 1000 * FrameBytes), PreBuffer = Pulse.None, MinRequest = Pulse.None, FragmentSize = Pulse.None };
                    server.Check(Pulse.pa_stream_connect_playback(s, IntPtr.Zero, buffer, Pulse.StartCorked | Pulse.InterpolateTiming | Pulse.AutoTimingUpdate | Pulse.AdjustLatency, IntPtr.Zero, IntPtr.Zero));
                    while (Pulse.pa_stream_get_state(s) is var state && state != Pulse.StreamReady)
                    {
                        if (state is Pulse.StreamFailed or Pulse.StreamTerminated) throw server.Error();
                        server.ThrowIfGone();
                        server.Wait();
                    }
                    return s;
                });
            }
            catch { server.Dispose(); sound.Dispose(); throw; }
        }

        int FrameBytes => sound.Channels * 4;

        public TimeSpan Duration => sound.Length;

        public IReadOnlyList<Pause> Skips { set => skipping.Skips = value; }

        // The decoder runs ahead of what is heard, so the position is the place of the last seek plus what was really played since
        // then (times the speed), and what was left out of it: smooth and in step with the sound.
        public TimeSpan Position
        {
            get
            {
                var played = disposed ? 0 : server.Locked(() =>
                    !server.Gone && Pulse.pa_stream_get_time(stream, out var us) >= 0 ? Math.Clamp(us / 1e6 * sound.SampleRate, framesAtSeek, Math.Max(framesAtSeek, writtenFrames)) - framesAtSeek : lastPlayed);
                lastPlayed = played;
                var pos = TimeSpan.FromMilliseconds(skipping.PlaceAt(played * 1000 / sound.SampleRate * speed));
                return pos > Duration ? Duration : pos;
            }
            set
            {
                if (disposed) return;
                lock (gate)
                {
                    sound.Seek(value.TotalSeconds);
                    skipping.Reset(value.TotalMilliseconds);
                    stretcher?.Reset();
                    server.Locked(() =>
                    {
                        PulseConnection.Forget(Pulse.pa_stream_flush(stream, IntPtr.Zero, IntPtr.Zero));   // what lies ready is from the old place
                        framesAtSeek = writtenFrames;
                        seeks++;
                        server.Signal();
                    });
                }
                lastPlayed = 0;
            }
        }
        double lastPlayed;

        public void Play()
        {
            if (disposed) return;
            server.Locked(() => PulseConnection.Forget(Pulse.pa_stream_cork(stream, 0, IntPtr.Zero, IntPtr.Zero)));
            if (feeder != null) return;
            feeder = new Thread(Feed) { IsBackground = true, Name = "Playback" };
            feeder.Start();
        }

        void Feed()
        {
            try
            {
                var buffer = new float[sound.SampleRate / 20 * sound.Channels];   // 50 ms
                while (!closing)
                {
                    int n, seek;
                    lock (gate) { seek = seeks; n = stretcher?.Read(buffer, 0, buffer.Length) ?? skipping.Read(buffer, 0, buffer.Length); }
                    var ended = server.Locked(() => n == 0 ? Drain(seek) : !Write(buffer, n, seek));
                    if (ended) break;
                }
            }
            catch (Exception ex) when (!closing) { Log.Error("Playing failed", ex); }
            catch (Exception) { /* closed while it read */ }
            RaiseStopped();
        }

        /// <summary>Waits until there is room and hands the sound over; what was read before a seek is dropped. False when it is over.</summary>
        unsafe bool Write(float[] buffer, int count, int seek)
        {
            fixed (float* data = buffer)
                for (int done = 0; done < count;)
                {
                    if (closing || server.Gone || Pulse.pa_stream_get_state(stream) != Pulse.StreamReady) return false;
                    if (seek != seeks) return true;
                    var room = (int)Math.Min(int.MaxValue, Pulse.pa_stream_writable_size(stream)) / FrameBytes * sound.Channels;
                    if (room == 0) { server.Wait(); continue; }
                    var now = Math.Min(room, count - done);
                    server.Check(Pulse.pa_stream_write(stream, data + done, (nuint)now * 4, IntPtr.Zero, 0, 0));
                    done += now; writtenFrames += now / sound.Channels;
                }
            return true;
        }

        /// <summary>At the end: waits until everything was heard. False when the place was changed meanwhile, so that it goes on.</summary>
        bool Drain(int seek)
        {
            finished = false;
            PulseConnection.Forget(Pulse.pa_stream_drain(stream, drained, IntPtr.Zero));
            while (!finished && seek == seeks && !closing && !server.Gone) server.Wait();
            return seek == seeks;
        }

        // On a thread of its own: whoever listens may close the player right there, and that waits for the thread that feeds it.
        void RaiseStopped() { if (Interlocked.Exchange(ref stoppedOnce, 1) == 0) Task.Run(() => Stopped?.Invoke()); }

        public void Stop()
        {
            if (!disposed) Close();
            RaiseStopped();
        }

        void Close()
        {
            closing = true;
            server.Locked(() =>
            {
                PulseConnection.Forget(Pulse.pa_stream_cork(stream, 1, IntPtr.Zero, IntPtr.Zero));
                PulseConnection.Forget(Pulse.pa_stream_flush(stream, IntPtr.Zero, IntPtr.Zero));   // silent at once, not after what lies ready
                server.Signal();
            });
        }

        public void Dispose()
        {
            if (disposed) return;
            Close();
            disposed = true;
            sound.Dispose();   // ends a decoder the feeder may be waiting for
            feeder?.Join();
            server.Locked(() =>
            {
                Pulse.pa_stream_set_state_callback(stream, null, IntPtr.Zero);
                Pulse.pa_stream_set_write_callback(stream, null, IntPtr.Zero);
                Pulse.pa_stream_disconnect(stream);
                Pulse.pa_stream_unref(stream);
            });
            server.Dispose();
            GC.KeepAlive(stateChanged); GC.KeepAlive(wanted); GC.KeepAlive(drained);
        }
    }
}
