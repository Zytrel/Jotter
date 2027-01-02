using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Jotter.Core;

namespace Jotter.Linux;

/// <summary>
/// Moves files to the trash every Linux desktop shows (freedesktop.org Trash specification 1.0): the one in the home folder, or for
/// files on another disk the one of that disk, so that nothing has to be copied.
/// </summary>
public sealed class FreedesktopTrash : ITrash
{
    readonly string home;
    readonly Func<string, string> mountOf;

    public FreedesktopTrash() : this(Path.Combine(DataHome, "Trash"), MountOf) { }

    internal FreedesktopTrash(string home, Func<string, string> mountOf) { this.home = home; this.mountOf = mountOf; }

    static string DataHome => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);

    public void Remove(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException($"{Path.GetFileName(path)} is gone already.", path);
        var mount = mountOf(path);
        if (mount != mountOf(home))
            foreach (var trash in OfDisk(mount))
                try { Move(path, trash, Path.GetRelativePath(mount, path)); return; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path)) { Log.Info($"No trash in {trash}: {ex.Message}"); }
        Move(path, home, path);   // copied there when it lies on another disk
    }

    /// <summary>The two places for the trash of a disk, in the order of the specification.</summary>
    static IEnumerable<string> OfDisk(string mount)
    {
        var user = getuid().ToString(CultureInfo.InvariantCulture);
        var shared = new DirectoryInfo(Path.Combine(mount, ".Trash"));
        // Only one that everybody may use without touching the files of others (sticky), and no link to somewhere else.
        if (shared is { Exists: true, LinkTarget: null } && shared.UnixFileMode.HasFlag(UnixFileMode.StickyBit)) yield return Path.Combine(shared.FullName, user);
        yield return Path.Combine(mount, ".Trash-" + user);
    }

    static void Move(string path, string trash, string original)
    {
        string files = Path.Combine(trash, "files"), infos = Path.Combine(trash, "info");
        const UnixFileMode mine = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (!OperatingSystem.IsWindows()) { Directory.CreateDirectory(trash, mine); Directory.CreateDirectory(files, mine); Directory.CreateDirectory(infos, mine); }
        var info = $"[Trash Info]\nPath={Escape(original)}\nDeletionDate={DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)}\n";
        string name = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path);
        for (var i = 1; ; i++)
        {
            var free = i == 1 ? name + ext : $"{name}.{i}{ext}";
            var note = Path.Combine(infos, free + ".trashinfo");
            // The note comes first and is created only if it is new: that is what reserves the name, also against other programs.
            try { using var f = new FileStream(note, FileMode.CreateNew, FileAccess.Write); f.Write(Encoding.UTF8.GetBytes(info)); }
            catch (IOException) when (File.Exists(note)) { continue; }
            try { File.Move(path, Path.Combine(files, free)); return; }
            catch (IOException) when (File.Exists(path) && File.Exists(Path.Combine(files, free))) { File.Delete(note); }   // left there without a note
            catch { File.Delete(note); throw; }
        }
    }

    /// <summary>As in a web address, but with the slashes left in.</summary>
    static string Escape(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    /// <summary>The disk (mount point) a file or folder lies on, which need not exist yet.</summary>
    internal static string MountOf(string path)
    {
        path = Path.GetFullPath(path);
        var best = "/";
        try
        {
            foreach (var line in File.ReadLines("/proc/self/mountinfo"))
            {
                var at = Unescape(line.Split(' ')[4]);
                if (at.Length > best.Length && (path == at || path.StartsWith(at + "/", StringComparison.Ordinal))) best = at;
            }
        }
        catch (IOException) { }
        return best;
    }

    /// <summary>Blanks and the like are written as \040 there.</summary>
    static string Unescape(string text)
    {
        if (!text.Contains('\\')) return text;
        var bytes = new List<byte>();
        var raw = Encoding.UTF8.GetBytes(text);
        for (var i = 0; i < raw.Length; i++)
            if (raw[i] == '\\' && i + 3 < raw.Length) { bytes.Add((byte)((raw[i + 1] - '0') * 64 + (raw[i + 2] - '0') * 8 + raw[i + 3] - '0')); i += 3; }
            else bytes.Add(raw[i]);
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    [DllImport("libc")] static extern uint getuid();
}
