using System.Runtime.InteropServices;
using Jotter.Core;

namespace Jotter.Linux;

/// <summary>
/// The sound server, through the PulseAudio client library (libpulse). PipeWire answers the same calls, so this is the one way that
/// works on practically every desktop. Only what Jotter uses; the structures are read at their fixed places (the ABI is stable).
/// </summary>
static partial class Pulse
{
    const string Lib = "libpulse.so.0";

    public const int S16 = 3, Float32 = 5;   // little endian
    public const int ContextReady = 4, ContextFailed = 5, ContextTerminated = 6, StreamReady = 2, StreamFailed = 3, StreamTerminated = 4;
    public const int StartCorked = 0x1, InterpolateTiming = 0x2, AutoTimingUpdate = 0x8, DontMove = 0x200, AdjustLatency = 0x2000;
    public const int SourceChanges = 0x2 | 0x80;   // sources, and the server itself (its default source)
    public const uint None = uint.MaxValue;

    /// <summary>Another server than the user's; set by the tests only.</summary>
    internal static string? Server { get; set; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SampleSpec { public int Format; public uint Rate; public byte Channels; }

    /// <summary>In bytes; <see cref="None"/> leaves a value to the server.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct BufferAttr { public uint MaxLength, TargetLength, PreBuffer, MinRequest, FragmentSize; }

    public delegate void Notify(IntPtr source, IntPtr user);
    public delegate void Request(IntPtr stream, nuint bytes, IntPtr user);
    public delegate void Done(IntPtr source, int success, IntPtr user);
    public delegate void Info(IntPtr context, IntPtr info, IntPtr user);
    public delegate void InfoList(IntPtr context, IntPtr info, int end, IntPtr user);
    public delegate void Event(IntPtr context, int type, uint index, IntPtr user);

    [DllImport(Lib)] public static extern IntPtr pa_threaded_mainloop_new();
    [DllImport(Lib)] public static extern void pa_threaded_mainloop_free(IntPtr loop);
    [DllImport(Lib)] public static extern int pa_threaded_mainloop_start(IntPtr loop);
    [DllImport(Lib)] public static extern void pa_threaded_mainloop_stop(IntPtr loop);
    [DllImport(Lib)] public static extern void pa_threaded_mainloop_lock(IntPtr loop);
    [DllImport(Lib)] public static extern void pa_threaded_mainloop_unlock(IntPtr loop);
    [DllImport(Lib)] public static extern void pa_threaded_mainloop_wait(IntPtr loop);
    [DllImport(Lib)] public static extern void pa_threaded_mainloop_signal(IntPtr loop, int waitForAccept);
    [DllImport(Lib)] public static extern IntPtr pa_threaded_mainloop_get_api(IntPtr loop);

    [DllImport(Lib)] public static extern IntPtr pa_context_new(IntPtr api, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Lib)] public static extern int pa_context_connect(IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string? server, int flags, IntPtr spawn);
    [DllImport(Lib)] public static extern void pa_context_set_state_callback(IntPtr context, Notify? callback, IntPtr user);
    [DllImport(Lib)] public static extern int pa_context_get_state(IntPtr context);
    [DllImport(Lib)] public static extern int pa_context_errno(IntPtr context);
    [DllImport(Lib)] public static extern void pa_context_disconnect(IntPtr context);
    [DllImport(Lib)] public static extern void pa_context_unref(IntPtr context);
    [DllImport(Lib)] public static extern IntPtr pa_context_get_server_info(IntPtr context, Info callback, IntPtr user);
    [DllImport(Lib)] public static extern IntPtr pa_context_get_source_info_list(IntPtr context, InfoList callback, IntPtr user);
    [DllImport(Lib)] public static extern void pa_context_set_subscribe_callback(IntPtr context, Event? callback, IntPtr user);
    [DllImport(Lib)] public static extern IntPtr pa_context_subscribe(IntPtr context, int mask, IntPtr callback, IntPtr user);
    [DllImport(Lib)] public static extern int pa_operation_get_state(IntPtr operation);
    [DllImport(Lib)] public static extern void pa_operation_unref(IntPtr operation);
    [DllImport(Lib)] public static extern IntPtr pa_strerror(int error);

    [DllImport(Lib)] public static extern IntPtr pa_stream_new(IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, in SampleSpec spec, IntPtr map);
    [DllImport(Lib)] public static extern void pa_stream_set_state_callback(IntPtr stream, Notify? callback, IntPtr user);
    [DllImport(Lib)] public static extern void pa_stream_set_write_callback(IntPtr stream, Request? callback, IntPtr user);
    [DllImport(Lib)] public static extern void pa_stream_set_read_callback(IntPtr stream, Request? callback, IntPtr user);
    [DllImport(Lib)] public static extern int pa_stream_connect_playback(IntPtr stream, IntPtr device, in BufferAttr attr, int flags, IntPtr volume, IntPtr sync);
    [DllImport(Lib)] public static extern int pa_stream_connect_record(IntPtr stream, [MarshalAs(UnmanagedType.LPUTF8Str)] string? device, in BufferAttr attr, int flags);
    [DllImport(Lib)] public static extern int pa_stream_get_state(IntPtr stream);
    [DllImport(Lib)] public static extern nuint pa_stream_writable_size(IntPtr stream);
    [DllImport(Lib)] public static extern unsafe int pa_stream_write(IntPtr stream, void* data, nuint bytes, IntPtr free, long offset, int seek);
    [DllImport(Lib)] public static extern int pa_stream_peek(IntPtr stream, out IntPtr data, out nuint bytes);
    [DllImport(Lib)] public static extern int pa_stream_drop(IntPtr stream);
    [DllImport(Lib)] public static extern IntPtr pa_stream_cork(IntPtr stream, int cork, IntPtr callback, IntPtr user);
    [DllImport(Lib)] public static extern IntPtr pa_stream_flush(IntPtr stream, IntPtr callback, IntPtr user);
    [DllImport(Lib)] public static extern IntPtr pa_stream_drain(IntPtr stream, Done callback, IntPtr user);
    [DllImport(Lib)] public static extern int pa_stream_get_time(IntPtr stream, out ulong microseconds);
    [DllImport(Lib)] public static extern int pa_stream_disconnect(IntPtr stream);
    [DllImport(Lib)] public static extern void pa_stream_unref(IntPtr stream);

    /// <summary>A source of sound. A monitor hears what a loudspeaker plays; it is not a microphone.</summary>
    public sealed record Source(string Id, string Name, int Channels, bool Monitor, bool Unplugged)
    {
        /// <summary>From a pa_source_info.</summary>
        public static Source From(IntPtr info)
        {
            const int portUnavailable = 1;
            var port = Marshal.ReadIntPtr(info, 392);   // active_port
            return new(Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(info, 0)) ?? "", Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(info, 16)) ?? "",
                Marshal.ReadByte(info, 32), (uint)Marshal.ReadInt32(info, 308) != None, port != IntPtr.Zero && Marshal.ReadInt32(port, 20) == portUnavailable);
        }
    }
}

/// <summary>
/// A connection to the sound server with a thread of its own. Everything about it, except <see cref="Dispose"/>, happens under
/// <see cref="Locked{T}"/>; callbacks come on its thread, which then holds the lock already.
/// </summary>
sealed class PulseConnection : IDisposable
{
    readonly IntPtr loop;
    public IntPtr Context { get; }
    readonly Pulse.Notify stateChanged;
    bool disposed;

    /// <summary>Throws when there is no sound server, or no libpulse.</summary>
    public PulseConnection()
    {
        loop = Pulse.pa_threaded_mainloop_new();
        stateChanged = (_, _) => Signal();
        Context = Pulse.pa_context_new(Pulse.pa_threaded_mainloop_get_api(loop), "Jotter");
        try
        {
            Pulse.pa_context_set_state_callback(Context, stateChanged, IntPtr.Zero);
            Locked(() =>
            {
                Check(Pulse.pa_context_connect(Context, Pulse.Server, 0, IntPtr.Zero));
                Check(Pulse.pa_threaded_mainloop_start(loop));
                while (Pulse.pa_context_get_state(Context) != Pulse.ContextReady) { ThrowIfGone(); Wait(); }
            });
        }
        catch { Dispose(); throw; }
    }

    public T Locked<T>(Func<T> act)
    {
        Pulse.pa_threaded_mainloop_lock(loop);
        try { return act(); }
        finally { Pulse.pa_threaded_mainloop_unlock(loop); }
    }

    public void Locked(Action act) => Locked(() => { act(); return 0; });

    /// <summary>Gives the lock away until the next <see cref="Signal"/>.</summary>
    public void Wait() => Pulse.pa_threaded_mainloop_wait(loop);
    public void Signal() => Pulse.pa_threaded_mainloop_signal(loop, 0);

    public bool Gone => Pulse.pa_context_get_state(Context) is Pulse.ContextFailed or Pulse.ContextTerminated;

    public void ThrowIfGone() { if (Gone) throw Error(); }

    public IOException Error() => new("Sound server: " + (Marshal.PtrToStringUTF8(Pulse.pa_strerror(Pulse.pa_context_errno(Context))) ?? "unknown error"));

    public void Check(int result) { if (result < 0) throw Error(); }

    /// <summary>For operations nobody waits for.</summary>
    public static void Forget(IntPtr operation) { if (operation != IntPtr.Zero) Pulse.pa_operation_unref(operation); }

    void Complete(IntPtr operation)
    {
        if (operation == IntPtr.Zero) throw Error();
        try { while (Pulse.pa_operation_get_state(operation) == 0) { ThrowIfGone(); Wait(); } }   // 0: running
        finally { Pulse.pa_operation_unref(operation); }
    }

    /// <summary>All sources, and the id of the one the system uses by default.</summary>
    public (string? Default, List<Pulse.Source> All) Sources()
    {
        string? standard = null;
        var all = new List<Pulse.Source>();
        Pulse.Info server = (_, info, _) => { if (info != IntPtr.Zero) standard = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(info, 56)); Signal(); };
        Pulse.InfoList source = (_, info, end, _) => { if (end == 0 && info != IntPtr.Zero) all.Add(Pulse.Source.From(info)); else Signal(); };
        Locked(() =>
        {
            Complete(Pulse.pa_context_get_server_info(Context, server, IntPtr.Zero));
            Complete(Pulse.pa_context_get_source_info_list(Context, source, IntPtr.Zero));
        });
        GC.KeepAlive(server); GC.KeepAlive(source);
        return (standard, all);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        // With the thread stopped, nothing calls back any more; then the rest can go in peace.
        Pulse.pa_threaded_mainloop_stop(loop);
        Pulse.pa_context_set_state_callback(Context, null, IntPtr.Zero);
        Pulse.pa_context_disconnect(Context);
        Pulse.pa_context_unref(Context);
        Pulse.pa_threaded_mainloop_free(loop);
        GC.KeepAlive(stateChanged);
    }
}
