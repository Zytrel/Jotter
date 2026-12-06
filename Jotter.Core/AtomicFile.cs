namespace Jotter.Core;

/// <summary>File writes that never leave a truncated file behind (crash, power loss, full disk).</summary>
public static class AtomicFile
{
    /// <summary>Writes next to the target and moves it over; on failure the old file stays as it was.</summary>
    public static void WriteAllText(string path, string text)
    {
        var tmp = path + ".tmp";
        try
        {
            File.WriteAllText(tmp, text);
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Keeps a copy of a file that could not be read (as "name.bad"), so that saving defaults over it does not destroy
    /// what is still in it. Returns the copy's path, or null if there was nothing to keep.
    /// </summary>
    public static string? KeepBrokenCopy(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var bad = path + ".bad";
            File.Copy(path, bad, overwrite: true);
            return bad;
        }
        catch (Exception ex) { Log.Error("Could not keep a copy of " + path, ex); return null; }
    }
}
