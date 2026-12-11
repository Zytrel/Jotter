using Jotter.Core;

namespace Jotter.Tests;

public sealed class NoteFilesTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(dir, true);

    void Make(params string[] names) { foreach (var n in names) File.WriteAllText(Path.Combine(dir, n), "x"); }
    bool Has(string name) => File.Exists(Path.Combine(dir, name));

    [Fact]
    public void Lists_recordings_and_transcript_only_notes()
    {
        Make("a.m4a", "a.txt", "b.txt", "c.WAV", "ignored.pdf");
        Assert.Equal(["c", "b", "a"], NoteFiles.Names(dir));
        Assert.Equal(2, NoteFiles.CountRecordings(dir));
        Assert.Null(NoteFiles.FindAudio(dir, "b"));
    }

    [Fact]
    public void Renaming_a_named_note_changes_only_the_title()
    {
        const string old = "2026-12-03 0505h - Old";
        Make(old + ".m4a", old + ".txt");
        var name = NoteFiles.RenameTarget(dir, old, "New");
        Assert.Equal("2026-12-03 0505h - New", name);
        Assert.True(NoteFiles.Rename(dir, old, name));
        Assert.True(Has(name + ".m4a") && Has(name + ".txt"));
    }

    [Fact]
    public void A_taken_name_changes_nothing()
    {
        Make("a.m4a", "a.txt", "b.txt");
        Assert.False(NoteFiles.Rename(dir, "a", "b"));
        Assert.True(Has("a.m4a") && Has("a.txt"));
    }

    [Fact]
    public void Delete_removes_recording_and_transcript()
    {
        Make("a.m4a", "a.txt", "b.m4a");
        NoteFiles.Delete(dir, "a");
        Assert.Equal(["b"], NoteFiles.Names(dir));
    }

    [Fact]
    public void Long_folder_paths_are_cut_at_the_beginning()
    {
        var s = Path.DirectorySeparatorChar;
        var path = $"root{s}parent{s}folder";
        Assert.Equal(path, FolderDisplay.Shorten(path, p => p, _ => true));
        Assert.Equal($"...{s}folder", FolderDisplay.Shorten(path, p => p, t => t.Length <= 10));
    }
}
