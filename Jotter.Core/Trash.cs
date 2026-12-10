namespace Jotter.Core;

/// <summary>
/// How the user's files are removed. The platform app replaces this with its recycle bin (Windows); the default deletes.
/// </summary>
public static class Trash
{
    public static Action<string> Remove { get; set; } = File.Delete;
}
