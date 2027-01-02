using Jotter.Core;
using Jotter.Linux;

namespace Jotter.App;

/// <summary>Opens the log file in the program for text files.</summary>
public static class LogOpener
{
    public static void Open()
    {
        var path = Log.Path;
        if (path == null || !File.Exists(path)) return;
        // Off the UI thread: the desktop may take a moment to answer.
        Task.Run(() => { try { Opener.Open(path); } catch (Exception ex) { Log.Error("The log could not be opened", ex); } });
    }
}
