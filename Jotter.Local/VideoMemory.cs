using System.Runtime.InteropServices;

namespace Jotter.Local;

/// <summary>Video memory in use by all programs, on Windows from the performance counters (what Task Manager shows).</summary>
public static class VideoMemory
{
    /// <summary>How it is read on a system other than Windows; set once at the start, in Jotter and in the helper.</summary>
    public static Func<long?>? OtherSystem { get; set; }

    /// <summary>MB in use on the busiest graphics adapter; null where it cannot be read.</summary>
    public static long? UsedMb()
    {
        if (!OperatingSystem.IsWindows()) return OtherSystem?.Invoke();
        IntPtr query = IntPtr.Zero, buffer = IntPtr.Zero;
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0) return null;
            if (PdhAddEnglishCounter(query, @"\GPU Adapter Memory(*)\Dedicated Usage", IntPtr.Zero, out var counter) != 0) return null;
            if (PdhCollectQueryData(query) != 0) return null;
            int size = 0, count = 0;
            PdhGetFormattedCounterArray(counter, Large, ref size, ref count, IntPtr.Zero);
            if (size <= 0) return null;
            buffer = Marshal.AllocHGlobal(size);
            if (PdhGetFormattedCounterArray(counter, Large, ref size, ref count, buffer) != 0) return null;
            long max = 0;
            var step = Marshal.SizeOf<Item>();
            for (var i = 0; i < count; i++) max = Math.Max(max, Marshal.PtrToStructure<Item>(buffer + i * step).Value);
            return max / (1024 * 1024);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            if (query != IntPtr.Zero) PdhCloseQuery(query);
        }
    }

    const int Large = 0x00000400;   // PDH_FMT_LARGE

    [StructLayout(LayoutKind.Sequential)]
    struct Item { public IntPtr Name; public uint Status; public long Value; }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? source, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")] static extern uint PdhGetFormattedCounterArray(IntPtr counter, int format, ref int size, ref int count, IntPtr items);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
}
