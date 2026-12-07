using Jotter.Core;
using Xunit;

public class BackupTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    sealed class Audio : IAudioTools
    {
        public Stream DecodeTo16kWav(string path) => new MemoryStream();
        public void NormalizeInPlace(string path) => File.WriteAllText(path, "normalized");
    }
    sealed class Tr(string text) : ITranscriber
    {
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => Task.FromResult(text);
    }

    string Make(string name) { var p = Path.Combine(dir, name); File.WriteAllText(p, "original"); return p; }

    [Fact] public async Task Original_is_backed_up_before_normalizing()
    {
        var bk = Path.Combine(dir, "Backup");
        var p = Make("rec.m4a");
        await new NoteProcessor(new Audio(), new Tr("Hello world today."), new HeuristicTitleGenerator(), backup: new OriginalBackup(bk)).ProcessAsync(p);
        Assert.Equal("original", File.ReadAllText(Path.Combine(bk, "rec.m4a")));
    }

    [Fact] public async Task No_speech_recording_is_backed_up_before_deletion()
    {
        var bk = Path.Combine(dir, "Backup");
        var p = Make("quiet.m4a");
        await new NoteProcessor(new Audio(), new Tr(""), new HeuristicTitleGenerator(), backup: new OriginalBackup(bk)).ProcessAsync(p);
        Assert.False(File.Exists(p));
        Assert.True(File.Exists(Path.Combine(bk, "quiet.m4a")));
    }

    [Fact] public async Task No_backup_when_off()
    {
        var p = Make("rec.m4a");
        await new NoteProcessor(new Audio(), new Tr("Hello world today."), new HeuristicTitleGenerator()).ProcessAsync(p);
        Assert.False(Directory.Exists(Path.Combine(dir, "Backup")));
    }

    [Fact] public async Task Failed_backup_leaves_recording_untouched()
    {
        var blocker = Path.Combine(dir, "blocker"); File.WriteAllText(blocker, "x");   // a file where the folder should be
        var p = Make("rec.m4a");
        await Assert.ThrowsAnyAsync<Exception>(() => new NoteProcessor(new Audio(), new Tr("Hello world today."), new HeuristicTitleGenerator(), backup: new OriginalBackup(blocker)).ProcessAsync(p));
        Assert.Equal("original", File.ReadAllText(p));
    }

    [Fact] public void Existing_backup_is_never_overwritten()
    {
        var bk = new OriginalBackup(Path.Combine(dir, "Backup"));
        var p = Make("rec.m4a");
        var a = bk.Backup(p); File.WriteAllText(p, "second"); var b = bk.Backup(p);
        Assert.NotEqual(a, b);
        Assert.Equal("original", File.ReadAllText(a));
        Assert.Equal("second", File.ReadAllText(b));
    }

    [Fact] public void Folder_resolution()
    {
        Assert.Null(OriginalBackup.FromSettings(false, "", dir));
        Assert.Equal(Path.Combine(dir, "Backup"), OriginalBackup.FromSettings(true, "", dir)!.Folder);
        Assert.Equal(@"X:\b", OriginalBackup.FromSettings(true, @"X:\b", dir)!.Folder);
        Assert.Null(OriginalBackup.FromSettings(true, "", ""));
        Assert.True(new Settings().BackupOriginals);
    }
}
