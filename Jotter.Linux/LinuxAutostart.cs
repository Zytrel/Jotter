using Jotter.Core;

namespace Jotter.Linux;

/// <summary>"Run at startup": a .desktop file in ~/.config/autostart. The Debug build uses its own, so it never replaces the Release one.</summary>
public sealed class LinuxAutostart : IAutostart
{
    public const string Arg = "--autostart";
    readonly string file, program;

    public LinuxAutostart() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "autostart"), Program()) { }

    internal LinuxAutostart(string folder, string program)
    {
        file = Path.Combine(folder, Settings.ConfigName == "Debug" ? "jotter-debug.desktop" : "jotter.desktop");
        this.program = program;
    }

    /// <summary>An AppImage runs from a place that is gone afterwards; it says itself where it lies.</summary>
    static string Program() => Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : Environment.ProcessPath ?? "";

    /// <summary>Desktops switch an entry off by writing into it instead of removing it.</summary>
    public bool IsEnabled()
    {
        try
        {
            return File.Exists(file) && !File.ReadLines(file).Any(l => l.Replace(" ", "") is var t &&
                (t.Equals("Hidden=true", StringComparison.OrdinalIgnoreCase) || t.Equals("X-GNOME-Autostart-enabled=false", StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Set(bool on)
    {
        if (!on) { if (File.Exists(file)) File.Delete(file); return; }
        if (program.Length == 0) throw new InvalidOperationException("Path of the program is unknown");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $"[Desktop Entry]\nType=Application\nName={(Settings.ConfigName == "Debug" ? "Jotter (Debug)" : "Jotter")}\nExec={Quote(program)} {Arg}\nIcon=jotter\nTerminal=false\n");
    }

    /// <summary>The Exec line is read twice: first like any value (\\ = \), then with the quoting of a command; % starts a placeholder.</summary>
    static string Quote(string path)
    {
        var command = string.Concat(path.Select(c => c is '"' or '`' or '$' or '\\' ? "\\" + c : c == '%' ? "%%" : c.ToString()));
        return "\"" + command.Replace("\\", "\\\\") + "\"";
    }
}
