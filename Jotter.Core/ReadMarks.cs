namespace Jotter.Core;

/// <summary>
/// Shares the "opened" state of notes (the green dot) between devices through Google Drive: a note that was opened anywhere carries a
/// custom property on its Drive files. "Read" always wins: a mark is only ever added, so devices never fight over it.
/// Notes are matched by name without extension, so the audio file and its transcript belong together.
/// </summary>
public static class ReadMarks
{
    public const string Key = "jotterRead";
    public const string Value = "1";

    /// <summary>
    /// Marks the Drive files of every note in <paramref name="openedHere"/> (and the files of notes already read elsewhere that miss the mark),
    /// and returns the names of all notes that are read on Drive. Call after the file sync, so that renamed notes are up there.
    /// </summary>
    public static async Task<HashSet<string>> SyncAsync(IDriveApi api, string folderId, IReadOnlyCollection<string> openedHere, CancellationToken ct = default, IReadOnlyList<DriveFile>? listing = null)
    {
        var files = (listing ?? await api.ListAsync(folderId, ct)).Where(f => !f.IsFolder && !f.IsGoogleDoc && DriveSync.IsSupported(f.Name));
        var groups = files.GroupBy(f => Path.GetFileNameWithoutExtension(f.Name), FileNames.Comparer);
        var opened = new HashSet<string>(openedHere, FileNames.Comparer);
        var read = new HashSet<string>(FileNames.Comparer);
        foreach (var g in groups)
        {
            var isRead = g.Any(f => f.Read);
            if (isRead) read.Add(g.Key);
            if (!isRead && !opened.Contains(g.Key)) continue;
            foreach (var f in g.Where(f => !f.Read))
            {
                ct.ThrowIfCancellationRequested();
                await api.MarkReadAsync(f.Id, ct);
            }
            read.Add(g.Key);
        }
        return read;
    }
}
