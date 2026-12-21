using Jotter.Core;
using Xunit;

public class BackupPruneTests : IDisposable
{
    static readonly DateTime Now = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
    readonly string root = Directory.CreateTempSubdirectory("jotter").FullName;
    string Bk => Path.Combine(root, "Backup");
    string Audio => Path.Combine(root, "Audio");
    public void Dispose() => Directory.Delete(root, true);

    public BackupPruneTests() { Directory.CreateDirectory(Bk); Directory.CreateDirectory(Audio); }

    string Make(string dir, string name) { var p = Path.Combine(dir, name); File.WriteAllText(p, "x"); return p; }
    static Func<string, DateTime> Ages(Dictionary<string, DateTime> ages) => p => ages[Path.GetFileName(p)];

    [Fact] public void Settings_default_is_off()
    {
        var s = new Settings();
        Assert.False(s.BackupPrune);
    }

    [Fact] public void The_replaced_folder_loses_old_transcripts_too()
    {
        var dir = Path.Combine(Audio, DriveSync.ReplacedFolder); Directory.CreateDirectory(dir);
        var audio = Make(dir, "a.m4a"); var text = Make(dir, "a.txt"); var fresh = Make(dir, "b.txt");
        var ages = new Dictionary<string, DateTime> { ["a.m4a"] = Now.AddDays(-31), ["a.txt"] = Now.AddDays(-31), ["b.txt"] = Now.AddDays(-1) };
        Assert.Equal(new[] { audio, text }, BackupPruner.Prune(dir, Audio, 30, BackupPruner.Days, Now, Ages(ages), transcriptsToo: true).OrderBy(p => p));
        Assert.True(File.Exists(fresh));
        Assert.Empty(BackupPruner.Prune(Bk, Audio, 30, BackupPruner.Days, Now, Ages(ages)));   // backups: audio only, as before
    }

    [Fact] public void Removes_only_files_older_than_the_period()
    {
        var old = Make(Bk, "old.m4a"); var edge = Make(Bk, "edge.m4a"); var fresh = Make(Bk, "fresh.m4a");
        var ages = new Dictionary<string, DateTime> { ["old.m4a"] = Now.AddDays(-30).AddSeconds(-1), ["edge.m4a"] = Now.AddDays(-30), ["fresh.m4a"] = Now.AddDays(-1) };
        var removed = BackupPruner.Prune(Bk, Audio, 30, BackupPruner.Days, Now, Ages(ages));
        Assert.Equal(new[] { old }, removed);
        Assert.False(File.Exists(old)); Assert.True(File.Exists(edge)); Assert.True(File.Exists(fresh));   // exactly at the limit is kept
    }

    [Theory]
    [InlineData(2, BackupPruner.Weeks, 14)]
    [InlineData(1, BackupPruner.Days, 1)]
    public void Units_days_and_weeks(int value, string unit, int days) =>
        Assert.Equal(Now.AddDays(-days), BackupPruner.Cutoff(value, unit, Now));

    [Fact] public void Months_use_calendar_months() =>
        Assert.Equal(new DateTime(2026, 9, 7, 12, 0, 0, DateTimeKind.Utc), BackupPruner.Cutoff(3, BackupPruner.Months, Now));

    [Theory] [InlineData(0)] [InlineData(-5)]
    public void Invalid_period_deletes_nothing(int value)
    {
        var f = Make(Bk, "a.m4a");
        Assert.Null(BackupPruner.Cutoff(value, BackupPruner.Days, Now));
        Assert.Empty(BackupPruner.Prune(Bk, Audio, value, BackupPruner.Days, Now, _ => DateTime.MinValue));
        Assert.True(File.Exists(f));
    }

    [Fact] public void Huge_period_deletes_nothing()
    {
        var f = Make(Bk, "a.m4a");
        Assert.Empty(BackupPruner.Prune(Bk, Audio, int.MaxValue, BackupPruner.Months, Now, _ => DateTime.MinValue));
        Assert.True(File.Exists(f));
    }

    [Fact] public void Only_audio_files_directly_in_the_backup_folder()
    {
        var note = Make(Bk, "notes.txt"); var audio = Make(Bk, "a.M4A");
        var sub = Directory.CreateDirectory(Path.Combine(Bk, "sub")).FullName; var inSub = Make(sub, "b.m4a");
        var outside = Make(Audio, "c.m4a"); var sibling = Make(root, "d.m4a");
        var removed = BackupPruner.Prune(Bk, Audio, 1, BackupPruner.Days, Now, _ => DateTime.MinValue);
        Assert.Equal(new[] { audio }, removed);
        Assert.True(File.Exists(note)); Assert.True(File.Exists(inSub)); Assert.True(File.Exists(outside)); Assert.True(File.Exists(sibling));
    }

    [Fact] public void Refuses_when_backup_folder_is_the_audio_folder()
    {
        var f = Make(Audio, "rec.m4a");
        Assert.Empty(BackupPruner.Prune(Audio, Audio, 1, BackupPruner.Days, Now, _ => DateTime.MinValue));
        Assert.True(File.Exists(f));
    }

    [Fact] public void Refuses_when_backup_folder_contains_the_audio_folder()
    {
        var f = Make(Audio, "rec.m4a"); var g = Make(root, "x.m4a");
        Assert.Empty(BackupPruner.Prune(root, Audio, 1, BackupPruner.Days, Now, _ => DateTime.MinValue));
        Assert.True(File.Exists(f)); Assert.True(File.Exists(g));
    }

    [Fact] public void Missing_folder_is_ignored() =>
        Assert.Empty(BackupPruner.Prune(Path.Combine(root, "nope"), Audio, 1, BackupPruner.Days, Now, _ => DateTime.MinValue));

    [Fact] public void Symlinked_file_and_folder_are_not_followed()
    {
        var target = Make(Audio, "real.m4a");
        try { File.CreateSymbolicLink(Path.Combine(Bk, "link.m4a"), target); }
        catch (Exception) { return; }   // symlinks not permitted here
        BackupPruner.Prune(Bk, Audio, 1, BackupPruner.Days, Now, _ => DateTime.MinValue);
        Assert.True(File.Exists(target));
        var linkDir = Path.Combine(root, "LinkBackup");
        Directory.CreateSymbolicLink(linkDir, Audio);
        Assert.Empty(BackupPruner.Prune(linkDir, "", 1, BackupPruner.Days, Now, _ => DateTime.MinValue));
        Assert.True(File.Exists(target));
    }

    [Fact] public void Real_creation_time_is_used_by_default()
    {
        var f = Make(Bk, "new.m4a");   // just created: far younger than a day
        Assert.Empty(BackupPruner.Prune(Bk, Audio, 1, BackupPruner.Days, DateTime.UtcNow));
        Assert.True(File.Exists(f));
    }
}
