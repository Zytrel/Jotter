using System.Net;
using Jotter.Core;

public class DownloadRetryTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-download").FullName;
    public void Dispose() => Directory.Delete(dir, true);
    string Target => Path.Combine(dir, "ggml-Small.bin");

    static readonly TimeSpan[] NoPauses = [TimeSpan.Zero, TimeSpan.Zero];
    static readonly byte[] File3 = [.. Enumerable.Range(0, 3_000_000).Select(i => (byte)(i % 251))];

    sealed class Server(Func<int, HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(answer(Requests++, request));
    }

    /// <summary>Delivers the first bytes, then loses the connection.</summary>
    sealed class Broken(byte[] bytes, Action? lost = null) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (Position < Length) return base.ReadAsync(buffer, ct);
            lost?.Invoke();
            throw new IOException("connection reset");
        }
    }

    static HttpResponseMessage Status(HttpStatusCode code) => new(code);

    static HttpResponseMessage Ok(Stream body, long length, string etag = "\"v1\"")
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
        r.Content.Headers.ContentLength = length;
        r.Headers.ETag = new(etag);
        return r;
    }

    Task Fetch(Server server, CancellationToken ct = default, TimeSpan[]? pauses = null)
        => ModelDownloader.EnsureAsync("https://example.test/m.bin", Target, ProgressKind.DownloadingWhisper, null, ct, handler: server, pauses: pauses ?? NoPauses);

    [Fact] public async Task A_gateway_timeout_is_tried_again()
    {
        var server = new Server((n, _) => n == 0 ? Status(HttpStatusCode.GatewayTimeout) : Ok(new MemoryStream(File3), File3.Length));
        await Fetch(server);
        Assert.Equal(2, server.Requests);
        Assert.Equal(File3, File.ReadAllBytes(Target));
    }

    [Theory]
    [InlineData(HttpStatusCode.GatewayTimeout, 3)]
    [InlineData(HttpStatusCode.NotFound, 1)]   // trying again cannot help
    public async Task The_final_failure_leaves_nothing_behind(HttpStatusCode code, int requests)
    {
        var server = new Server((_, _) => Status(code));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => Fetch(server));
        Assert.Equal(code, ex.StatusCode);
        Assert.Equal(requests, server.Requests);
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact] public async Task A_lost_connection_goes_on_where_it_stopped()
    {
        var server = new Server((n, request) =>
        {
            if (n == 0) return Ok(new Broken(File3[..2_000_000]), File3.Length);
            Assert.Equal(2_000_000, request.Headers.Range!.Ranges.Single().From);
            Assert.Equal("\"v1\"", request.Headers.IfRange!.EntityTag!.Tag);
            var r = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(File3[2_000_000..]) };
            r.Content.Headers.ContentRange = new(2_000_000, File3.Length - 1, File3.Length);
            return r;
        });
        await Fetch(server);
        Assert.Equal(File3, File.ReadAllBytes(Target));
        Assert.Equal([Target], Directory.GetFiles(dir));
    }

    [Fact] public async Task A_file_that_changed_meanwhile_is_fetched_from_the_start()
    {
        var server = new Server((n, _) => n == 0 ? Ok(new Broken(File3[..2_000_000]), File3.Length) : Ok(new MemoryStream(File3), File3.Length, "\"v2\""));
        await Fetch(server);
        Assert.Equal(File3, File.ReadAllBytes(Target));
    }

    [Fact] public async Task Cancel_while_the_connection_breaks_is_no_failure()
    {
        using var cancel = new CancellationTokenSource();
        var server = new Server((_, _) => { cancel.Cancel(); throw new HttpRequestException("connection reset"); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Fetch(server, cancel.Token));
        Assert.Empty(Directory.GetFiles(dir));
    }

    [Fact] public async Task Cancel_ends_a_pause_at_once()
    {
        using var cancel = new CancellationTokenSource();
        // The time runs from the lost connection on, so that a slow computer is not cancelled before the pause has begun.
        var server = new Server((n, _) => n == 0 ? Ok(new Broken(File3[..1000], () => cancel.CancelAfter(200)), File3.Length) : throw new InvalidOperationException("asked again"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Fetch(server, cancel.Token, [TimeSpan.FromMinutes(5)]));
        Assert.Empty(Directory.GetFiles(dir));
    }
}
