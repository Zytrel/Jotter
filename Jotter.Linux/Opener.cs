using System.Diagnostics;

namespace Jotter.Linux;

/// <summary>Opens something in the program the user chose for it.</summary>
public static class Opener
{
    /// <summary>A folder, a file or a web address. Throws when there is no program for it.</summary>
    public static void Open(string target)
    {
        if (!target.Contains("://") && !Path.Exists(target)) throw new FileNotFoundException("It is not there any more.", target);
        var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add(target);
        Process p;
        try { p = Process.Start(start)!; }
        catch (System.ComponentModel.Win32Exception ex) { throw new InvalidOperationException("xdg-open was not found; install the package \"xdg-utils\".", ex); }
        // It hands over at once, or becomes the program itself: only a quick failure says something.
        if (p.WaitForExit(700) && p.ExitCode != 0)
            using (p) throw new InvalidOperationException($"No program opens {target}.");
        _ = p.WaitForExitAsync().ContinueWith(_ => p.Dispose(), TaskScheduler.Default);
    }
}
