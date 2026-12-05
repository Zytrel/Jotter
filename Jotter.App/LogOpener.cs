using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Jotter.Core;

namespace Jotter.App;

/// <summary>Opens the log file in the default program (Notepad if .log has no association).</summary>
public static class LogOpener
{
    public static void Open()
    {
        var path = Log.Path;
        if (path == null || !File.Exists(path)) return;
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Win32Exception) { Process.Start("notepad.exe", "\"" + path + "\""); }
    }
}
