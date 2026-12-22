using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// A file that exists while something runs on the graphics card. A driver failure can end the process without any exception;
/// the file left behind tells the next start to use the CPU instead of crashing again on the same recording.
/// </summary>
public static class GpuMarker
{
    static string? file;
    static int running;
    static readonly object Gate = new();

    /// <summary>Call once at the start. True if the previous start ended while the card was working.</summary>
    public static bool Init(string path)
    {
        lock (Gate)
        {
            file = path; running = 0;
            if (!File.Exists(path)) return false;
            try { File.Delete(path); } catch (Exception ex) { Log.Error("Could not delete " + path, ex); }
            return true;
        }
    }

    /// <summary>Around work on the card. Nothing is written before <see cref="Init"/> (tests, tools).</summary>
    public static IDisposable Enter()
    {
        lock (Gate)
            if (running++ == 0 && file != null)
                try { File.WriteAllText(file, DateTime.Now.ToString("s")); } catch (Exception ex) { Log.Error("Could not write " + file, ex); }
        return new Leave();
    }

    sealed class Leave : IDisposable
    {
        bool done;
        public void Dispose()
        {
            lock (Gate)
            {
                if (done) return;
                done = true;
                if (--running == 0 && file != null)
                    try { File.Delete(file); } catch (Exception ex) { Log.Error("Could not delete " + file, ex); }
            }
        }
    }
}
