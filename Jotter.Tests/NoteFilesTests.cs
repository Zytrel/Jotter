using Jotter.Core;

namespace Jotter.Tests;

public sealed class NoteFilesTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(dir, true);

    void Make(params string[] names) { foreach (var n in names) File.WriteAllText(Path.Combine(dir, n), "x"); }
    bool Has(string name) => File.Exists(Path.Combine(dir, name));

    [Fact] public void FindAudio_in_a_missing_folder_is_null_not_an_exception() =>
        Assert.Null(NoteFiles.FindAudio(Path.Combine(Path.GetTempPath(), "jotter-missing-" + Guid.NewGuid().ToString("N")), "Meeting"));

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
        const string old = "2026-12-03 0505 - Old";
        Make(old + ".m4a", old + ".txt");
        var name = NoteFiles.RenameTarget(dir, old, "New");
        Assert.Equal("2026-12-03 0505 - New", name);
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
    public void A_failed_transcript_move_puts_the_audio_back()
    {
        Make("a.m4a", "a.txt");
        Directory.CreateDirectory(Path.Combine(dir, "b.txt"));
        Assert.ThrowsAny<IOException>(() => NoteFiles.Rename(dir, "a", "b"));
        Assert.True(Has("a.m4a") && Has("a.txt"));
        Assert.False(Has("b.m4a"));
    }

    [Theory]
    [InlineData("a.m4a", "b.txt")]
    [InlineData("a.txt", "b.wav")]
    [InlineData("a.m4a", "b.wav")]
    public void A_rename_cannot_combine_different_notes(string source, string taken)
    {
        Make(source, taken);
        Assert.False(NoteFiles.Rename(dir, "a", "b"));
        Assert.True(Has(source) && Has(taken));
    }

    [Fact]
    public void Delete_removes_recording_and_transcript()
    {
        Make("a.m4a", "a.txt", "b.m4a");
        NoteFiles.Delete(dir, "a");
        Assert.Equal(["b"], NoteFiles.Names(dir));
    }

    /// <summary>Regression: "Meeting.*" also matched "Meeting.v2.m4a", so deleting the transcript-only note "Meeting" trashed the other note's recording.</summary>
    [Fact]
    public void A_longer_name_with_a_dot_is_another_note()
    {
        Make("Meeting.txt", "Meeting.v2.m4a", "Meeting.v2.txt");
        Assert.Null(NoteFiles.FindAudio(dir, "Meeting"));
        NoteFiles.Delete(dir, "Meeting");
        Assert.True(Has("Meeting.v2.m4a") && Has("Meeting.v2.txt"));
        Assert.False(Has("Meeting.txt"));
    }

    [Fact]
    public void A_left_over_normalization_temp_file_is_not_a_note()
    {
        Make("Recording 1.m4a", "Recording 1.m4a.tmp.m4a");
        Assert.Equal(["Recording 1"], NoteFiles.Names(dir));
        Assert.Equal(Path.Combine(dir, "Recording 1.m4a"), NoteFiles.FindAudio(dir, "Recording 1"));
        Assert.Equal([Path.Combine(dir, "Recording 1.m4a")], NoteProcessor.FindNew(dir));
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
