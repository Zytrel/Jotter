namespace Jotter.Core;

/// <summary>Removes the user's files. Windows moves them to the Recycle Bin; Linux will use the freedesktop Trash.</summary>
public interface ITrash
{
    /// <summary>Removes the file. Throws when it cannot be removed.</summary>
    void Remove(string path);
}

/// <summary>Deletes for good: the default until an app registers its platform trash.</summary>
public sealed class DeletingTrash : ITrash
{
    public void Remove(string path) => File.Delete(path);
}

/// <summary>The trash used for the user's files. Each app sets its platform trash once at startup.</summary>
public static class Trash
{
    public static ITrash Current { get; set; } = new DeletingTrash();

    public static void Remove(string path) => Current.Remove(path);
}
