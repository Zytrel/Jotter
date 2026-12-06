using System.IO;

namespace Jotter.App;

/// <summary>The audio folder is empty on a fresh install; nothing is scanned, watched or processed until the user chooses one.</summary>
public static class AudioFolder
{
    /// <summary>True when a folder is configured at all (not empty or blank).</summary>
    public static bool IsSet(string? folder) => !string.IsNullOrWhiteSpace(folder);

    /// <summary>True when a folder is configured and exists, so it is safe to scan and watch.</summary>
    public static bool IsUsable(string? folder) => IsSet(folder) && Directory.Exists(folder);
}
