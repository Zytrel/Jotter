using Jotter.Core;

namespace Jotter.Tests;

public sealed class AudioEditHistoryTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-audio-").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    string Write(string name, string content)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_edit_orders_restore_the_same_original_after_rename_and_restart(bool trimFirst)
    {
        var history = new AudioEditHistory(dir);
        var path = Write("recording.wav", "original");
        var backup = new OriginalBackup(Path.Combine(dir, "Backup")).Backup(path);
        history.Commit(path, Write("encoded.wav", "first"), !trimFirst, trimFirst, backup);
        Assert.Equal(trimFirst, history.Read(path)!.Trimmed);
        var renamed = Path.Combine(dir, "new title.wav");
        File.Move(path, renamed);
        history.Commit(renamed, Write("encoded.wav", "second"), trimFirst, !trimFirst, null);
        var reopened = new AudioEditHistory(dir);
        var edit = reopened.Read(renamed)!;
        Assert.True(edit.Normalized && edit.Trimmed);
        Assert.Equal(backup, edit.Original);
        reopened.Restore(renamed, edit);
        Assert.Equal("original", File.ReadAllText(renamed));
        Assert.Equal("original", File.ReadAllText(backup));
        Assert.Null(reopened.Read(renamed));
        Assert.Null(reopened.Export(renamed));
    }

    [Fact]
    public void No_change_means_no_restore()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "same");
        history.Commit(path, Write("b.wav", "other"), false, false, null);
        history.Commit(path, Write("b.wav", "same"), true, false, null);
        Assert.Null(history.Read(path));
        Assert.Equal("same", File.ReadAllText(path));
    }

    [Fact]
    public void A_replaced_or_missing_backup_is_not_an_original()
    {
        var history = new AudioEditHistory(dir);
        var path = Write("a.wav", "before");
        var original = Write("backup.wav", "before");
        history.Commit(path, Write("b.wav", "after"), false, true, original);
        var edit = history.Read(path)!;
        File.WriteAllText(original, "unrelated");
        Assert.Null(history.Read(path)!.Original);
        Assert.Throws<IOException>(() => history.Restore(path, edit));
        File.Delete(original);
        Assert.Null(history.Read(path)!.Original);
        Assert.Equal("after", File.ReadAllText(path));
    }

    [Fact]
    public void Only_the_matching_version_gets_the_status_and_the_original_stays_local()
    {
        var history = new AudioEditHistory(Path.Combine(dir, "local"));
        var other = new AudioEditHistory(Path.Combine(dir, "other"));
        var path = Write("a.wav", "before");
        history.Commit(path, Write("encoded.wav", "after"), true, false, Write("backup.wav", "before"));
        var mark = history.Export(path);
        Assert.Matches("^N:[A-F0-9]{64}$", mark);
        other.Import(path, mark);
        var imported = other.Read(path)!;
        Assert.True(imported.Normalized);
        Assert.False(imported.Trimmed);
        Assert.Null(imported.Original);
        var timestamp = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "other");
        File.SetLastWriteTimeUtc(path, timestamp);
        other.Import(path, mark);
        Assert.Null(other.Read(path));
        Assert.Null(history.Read(path));
    }
}
