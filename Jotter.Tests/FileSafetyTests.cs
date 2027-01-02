using Jotter.Core;

public class FileSafetyTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-files").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    /// <summary>Delivers some bytes, then fails, hangs or ends, like a real download can.</summary>
    sealed class Source(int bytes, string after) : Stream
    {
        int left = bytes;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (left > 0) { var n = Math.Min(left, buffer.Length); left -= n; return n; }
            if (after == "fail") throw new IOException("connection reset");
            if (after == "hang") await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
        public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }

    string Target => Path.Combine(dir, "ggml-Small.bin");
    void AssertNothingLeft() => Assert.Empty(Directory.GetFiles(dir));

    [Fact] public async Task Complete_download_appears_without_part_file()
    {
        Assert.Equal(1000, await ModelDownloader.SaveAsync(new Source(1000, "end"), Target, 1000, null, TimeSpan.FromSeconds(5), default));
        Assert.Equal([Target], Directory.GetFiles(dir));
        Assert.Equal(1000, new FileInfo(Target).Length);
    }

    [Fact] public async Task Broken_connection_leaves_no_partial_file()
    {
        await Assert.ThrowsAsync<IOException>(() => ModelDownloader.SaveAsync(new Source(500, "fail"), Target, 1000, null, TimeSpan.FromSeconds(5), default));
        AssertNothingLeft();
    }

    [Fact] public async Task Short_download_leaves_no_partial_file()
    {
        await Assert.ThrowsAsync<IOException>(() => ModelDownloader.SaveAsync(new Source(500, "end"), Target, 1000, null, TimeSpan.FromSeconds(5), default));
        AssertNothingLeft();
    }

    [Fact] public async Task Stalled_download_fails_instead_of_hanging()
    {
        var ex = await Assert.ThrowsAsync<IOException>(() => ModelDownloader.SaveAsync(new Source(500, "hang"), Target, 1000, null, TimeSpan.FromMilliseconds(200), default));
        Assert.Contains("stalled", ex.Message);
        AssertNothingLeft();
    }

    [Fact] public async Task Cancelled_download_leaves_no_partial_file()
    {
        using var cts = new CancellationTokenSource(200);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModelDownloader.SaveAsync(new Source(500, "hang"), Target, 1000, null, TimeSpan.FromMinutes(1), cts.Token));
        AssertNothingLeft();
    }

    [Fact] public void Atomic_write_replaces_the_file_and_leaves_no_temp()
    {
        var p = Path.Combine(dir, "settings.json");
        File.WriteAllText(p, "old");
        AtomicFile.WriteAllText(p, "new");
        Assert.Equal("new", File.ReadAllText(p));
        Assert.Equal([p], Directory.GetFiles(dir));
    }

    [Fact] public void Failed_atomic_write_keeps_the_old_file()
    {
        var p = Path.Combine(dir, "settings.json");
        File.WriteAllText(p, "old");
        Directory.CreateDirectory(p + ".tmp");   // the temp file cannot be created
        Assert.ThrowsAny<Exception>(() => AtomicFile.WriteAllText(p, "new"));
        Assert.Equal("old", File.ReadAllText(p));
    }

    /// <summary>
    /// Only Windows refuses to replace a file that is open. The reader is closed by a thread of its own: on the thread pool
    /// the other test classes running at the same time can hold it back for longer than the write waits.
    /// </summary>
    [Fact] public void Atomic_write_waits_for_a_reader_and_gives_up_without_loss()
    {
        if (!OperatingSystem.IsWindows()) return;
        var p = Path.Combine(dir, "note.txt");
        File.WriteAllText(p, "old");
        var reader = File.OpenRead(p);
        var release = new Thread(() => { Thread.Sleep(200); reader.Dispose(); });
        release.Start();
        try { AtomicFile.WriteAllText(p, "new"); }
        finally { release.Join(); }
        Assert.Equal("new", File.ReadAllText(p));
        using (File.OpenRead(p)) Assert.ThrowsAny<Exception>(() => AtomicFile.WriteAllText(p, "newer"));
        Assert.Equal("new", File.ReadAllText(p));
        Assert.Equal([p], Directory.GetFiles(dir));
    }

    [Fact] public void Broken_file_is_kept_as_copy()
    {
        var p = Path.Combine(dir, "settings.json");
        File.WriteAllText(p, "{ broken");
        Assert.Equal(p + ".bad", AtomicFile.KeepBrokenCopy(p));
        Assert.Equal("{ broken", File.ReadAllText(p + ".bad"));
        Assert.Null(AtomicFile.KeepBrokenCopy(Path.Combine(dir, "missing.json")));
    }

    [Fact] public void Old_log_name() => Assert.Equal(Path.Combine("x", "jotter.old.log"), Log.OldPath(Path.Combine("x", "jotter.log")));
}
