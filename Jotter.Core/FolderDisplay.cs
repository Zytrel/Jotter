namespace Jotter.Core;

public static class FolderDisplay
{
    /// <summary>The complete path when it fits; otherwise cut at the beginning ("...\parent\folder") as far as needed.</summary>
    /// <param name="label">Makes the shown text from a path.</param>
    /// <param name="fits">Whether a text fits into the space.</param>
    public static string Shorten(string folder, Func<string, string> label, Func<string, bool> fits)
    {
        char[] separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];
        var parts = folder.TrimEnd(separators).Split(separators);
        var text = label(folder);
        for (var keep = parts.Length - 1; keep >= 1 && !fits(text); keep--)
            text = label("..." + Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, parts[^keep..]));
        return text;
    }
}
