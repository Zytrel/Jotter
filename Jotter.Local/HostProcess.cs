using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// The helper is <see cref="Program"/>, started with <see cref="Argument"/>: no window, two private pipes, and it ends with
/// Jotter (it sees the pipe close; on Windows a job object also ends it when Jotter is killed in the middle of its work).
/// </summary>
public sealed class HostProcess : IHostLink
{
    /// <summary>The helper's file name, next to Jotter's.</summary>
    public static string Program => OperatingSystem.IsWindows() ? "Jotter.LocalAI.exe" : "Jotter.LocalAI";
    public const string Argument = "--model-host";
    const string CpuOnly = "--cpu-only";

    readonly AnonymousPipeServerStream to, from;
    readonly Process process;

    public Stream ToHost => to;
    public Stream FromHost => from;
    public int Id => process.Id;

    static readonly object Starting = new();   // one start at a time: a helper must not inherit another helper's pipes

    public HostProcess(string path, bool cpuOnly)
    {
        lock (Starting)
        {
            // Made inside the lock: until the start below is over, their helper ends can be inherited, and a helper that held
            // another one's pipe open would keep Jotter from noticing that the other one died.
            to = new(PipeDirection.Out, HandleInheritability.Inheritable);
            from = new(PipeDirection.In, HandleInheritability.Inheritable);
            var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { Argument, to.GetClientHandleAsString(), from.GetClientHandleAsString() }) start.ArgumentList.Add(a);
            if (cpuOnly)
            {
                start.ArgumentList.Add(CpuOnly);
                // The text model's library starts Vulkan either way: without drivers it loads none and finds no card.
                start.Environment["VK_LOADER_DRIVERS_DISABLE"] = "*";
            }
            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("The model helper did not start.");
            }
            catch { to.Dispose(); from.Dispose(); throw; }
            to.DisposeLocalCopyOfClientHandle(); from.DisposeLocalCopyOfClientHandle();
        }
        if (OperatingSystem.IsWindows()) Jobs.Add(process);
        Log.Info($"Model helper {process.Id} started{(cpuOnly ? " (CPU only)" : "")}");
    }

    void Kill()
    {
        try { if (!process.HasExited) process.Kill(); } catch (Exception ex) { Log.Error("Could not end the model helper", ex); }
    }

    public void Dispose()
    {
        // Closing the pipe lets the helper leave by itself; killing a process that works on the card upsets the driver.
        to.Dispose();
        try { if (!process.WaitForExit(3000)) Kill(); process.WaitForExit(5000); }
        catch (Exception ex) { Log.Error("Could not end the model helper", ex); }
        from.Dispose();
        process.Dispose();
    }

    /// <summary>The helper side: runs until Jotter closes the pipe, then the process ends.</summary>
    public static void RunHelper(string[] args, IGpuBackend gpu)
    {
        // A crash inside the driver must not put up a Windows error window.
        if (OperatingSystem.IsWindows()) { SetErrorMode(0x0001 | 0x0002); _ = WerSetFlags(0x20 /* no error window */); }
        // Nor may an error nobody caught, on whatever thread: the helper ends quietly, and Jotter goes on without it.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { if (e.ExceptionObject is Exception ex) Log.Error("Unexpected error in the model helper", ex); } catch { }
            Environment.Exit(1);
        };
        try
        {
            using var input = new AnonymousPipeClientStream(PipeDirection.In, args[1]);
            using var output = new AnonymousPipeClientStream(PipeDirection.Out, args[2]);
            var cpuOnly = args.Contains(CpuOnly);
            ModelHost.Serve(input, output, first => ModelHost.CreateEngine(first, gpu, cpuOnly), forwardLog: true);
        }
        finally { Environment.Exit(0); }   // native code may still be busy (cancelled or hung): leave anyway
    }

    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    [DllImport("kernel32.dll")] static extern int WerSetFlags(uint flags);

    /// <summary>A job that ends its processes when the last handle closes, which is when Jotter ends, however it ends.</summary>
    static class Jobs
    {
        static readonly nint Job = Create();

        public static void Add(Process p)
        {
            if (Job == 0 || !AssignProcessToJobObject(Job, p.Handle)) Log.Error($"The model helper is not tied to Jotter (error {Marshal.GetLastWin32Error()})");
        }

        static nint Create()
        {
            var job = CreateJobObjectW(0, 0);
            var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = 0x2000 /* kill on job close */ } };
            if (job != 0 && !SetInformationJobObject(job, 9 /* extended limits */, ref limits, Marshal.SizeOf<ExtendedLimits>())) return 0;
            return job;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            public long PerProcessUserTime, PerJobUserTime;
            public uint LimitFlags;
            public nuint MinimumWorkingSet, MaximumWorkingSet;
            public uint ActiveProcessLimit;
            public nuint Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public BasicLimits Basic;
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory;
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern nint CreateJobObjectW(nint attributes, nint name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(nint job, int kind, ref ExtendedLimits info, int length);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(nint job, nint process);
    }
}
