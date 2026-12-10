using Jotter.Core;
using Microsoft.Win32;

namespace Jotter.App;

/// <summary>"Run at startup": a value under HKCU\...\Run (no admin rights needed). The Debug build uses its own entry so it never replaces the Release one.</summary>
public sealed class WindowsAutostart : IAutostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string Arg = "--autostart";
    static string ValueName => Settings.ConfigName == "Debug" ? "Jotter (Debug)" : "Jotter";

    public bool IsEnabled()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(ValueName) is string; }
        catch { return false; }
    }

    public void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on)
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Path of the program is unknown");
            k.SetValue(ValueName, $"\"{exe}\" {Arg}");
        }
        else k.DeleteValue(ValueName, false);
    }
}
