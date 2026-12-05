using System.Net;
using System.Text;
using Jotter.Core;
using Xunit;

public class ApiTests
{
    sealed class Fake(Func<HttpRequestMessage, string, (HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Req, string Body)> Calls = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content == null ? "" : await r.Content.ReadAsStringAsync(ct);
            Calls.Add((r, body));
            var (code, json) = reply(r, body);
            return new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    static ApiEndpoint Ep(ApiStyle s, string url = "https://api.example.com/v1") => new(s, url, "SECRET-KEY", "m1");

    [Fact] public async Task OpenAiChatRequestAndResponse()
    {
        var h = new Fake((_, _) => (HttpStatusCode.OK, """{"choices":[{"message":{"content":" Hello title "}}]}"""));
        var r = await new ApiTextClient(Ep(ApiStyle.OpenAi), new HttpClient(h)).AskAsync("sys", "usr", 20, default);
        Assert.Equal("Hello title", r);
        var (req, body) = h.Calls.Single();
        Assert.Equal("https://api.example.com/v1/chat/completions", req.RequestUri!.ToString());
        Assert.Equal("Bearer SECRET-KEY", req.Headers.Authorization!.ToString());
        Assert.Contains("\"model\":\"m1\"", body);
        Assert.Contains("\"system\"", body);
    }

    [Fact] public async Task AnthropicRequestAndResponse()
    {
        var h = new Fake((_, _) => (HttpStatusCode.OK, """{"content":[{"type":"text","text":"Titel"}]}"""));
        var r = await new ApiTextClient(Ep(ApiStyle.Anthropic, "https://api.anthropic.com"), new HttpClient(h)).AskAsync("sys", "usr", 20, default);
        Assert.Equal("Titel", r);
        var (req, body) = h.Calls.Single();
        Assert.Equal("https://api.anthropic.com/v1/messages", req.RequestUri!.ToString());
        Assert.Equal("SECRET-KEY", req.Headers.GetValues("x-api-key").Single());
        Assert.Equal("2023-06-01", req.Headers.GetValues("anthropic-version").Single());
        Assert.Contains("\"system\":\"sys\"", body);
    }

    [Fact] public async Task ErrorDoesNotLeakKey()
    {
        var h = new Fake((_, _) => (HttpStatusCode.Unauthorized, """{"error":"bad key"}"""));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => new ApiTextClient(Ep(ApiStyle.OpenAi), new HttpClient(h)).AskAsync("s", "u", 5, default));
        Assert.Contains("401", ex.Message);
        Assert.DoesNotContain("SECRET-KEY", ex.Message);
    }

    [Theory]
    [InlineData("http://api.example.com/v1")]
    [InlineData("ftp://x")]
    [InlineData("nonsense")]
    public void RejectsInsecureOrInvalidUrls(string url) => Assert.Throws<InvalidOperationException>(() => Ep(ApiStyle.OpenAi, url).RequireSafeUri());

    [Fact] public void AllowsLocalhostHttp() => Ep(ApiStyle.OpenAi, "http://localhost:1234/v1").RequireSafeUri();

    [Fact] public async Task TranscriptionPostsMultipart()
    {
        var h = new Fake((_, _) => (HttpStatusCode.OK, """{"text":" Hallo Welt "}"""));
        var t = new ApiTranscriber(Ep(ApiStyle.OpenAi), "de", new HttpClient(h));
        Assert.Equal("Hallo Welt", await t.TranscribeAsync(new MemoryStream([1, 2, 3])));
        var (req, body) = h.Calls.Single();
        Assert.EndsWith("/v1/audio/transcriptions", req.RequestUri!.AbsolutePath);
        Assert.Contains("name=model", body); Assert.Contains("name=language", body);
    }

    sealed class Boom : ITranscriber { public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => throw new HttpRequestException("down"); }
    sealed class Ok(string t) : ITranscriber { public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => Task.FromResult(t); }

    [Fact] public async Task TranscriptionFallsBackToLocalWithWarning()
    {
        var warnings = new List<string>();
        var r = await new FallbackTranscriber(new Boom(), new Ok("local"), warnings.Add).TranscribeAsync(new MemoryStream());
        Assert.Equal("local", r);
        Assert.Single(warnings);
    }

    [Fact] public async Task TextFallsBackToHeuristicTitleWithWarning()
    {
        var warnings = new List<string>();
        var h = new Fake((_, _) => (HttpStatusCode.InternalServerError, "{}"));
        var api = new TextTasks(new ApiTextClient(Ep(ApiStyle.OpenAi), new HttpClient(h)).AskAsync, new HeuristicTitleGenerator());
        var fb = new FallbackText(api, api, new HeuristicTitleGenerator(), null, warnings.Add);
        Assert.Equal("Call the dentist tomorrow", await fb.GenerateAsync("Okay so I need to call the dentist tomorrow."));
        Assert.Equal("a (\"b\"?)", await fb.CorrectAsync("a (\"b\"?)"));
        Assert.Equal(2, warnings.Count);
    }

    [Fact] public void ReplaceTitleKeepsPrefixAndCounter()
    {
        Assert.Equal("2026-12-03 0505h (2) - New", NoteNaming.ReplaceTitle("2026-12-03 0505h (2) - Old", "New"));
        Assert.Null(NoteNaming.ReplaceTitle("2026-12-03 0902h Legacy", "New"));
    }
}

public class RetranscribeTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    sealed class Audio : IAudioTools { public Stream DecodeTo16kWav(string p) => new MemoryStream(); public void NormalizeInPlace(string p) { } }
    sealed class Tr(string t) : ITranscriber { public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => Task.FromResult(t); }

    [Fact] public async Task OverwritesTranscriptButKeepsName()
    {
        var a = Path.Combine(dir, "2026-12-03 0505h - Old.m4a"); File.WriteAllText(a, "x");
        File.WriteAllText(Path.ChangeExtension(a, ".txt"), "old");
        var p = new NoteProcessor(new Audio(), new Tr("Brand new transcript."), new HeuristicTitleGenerator());
        Assert.Equal("Brand new transcript.", await p.RetranscribeAsync(a));
        Assert.Equal("Brand new transcript.", File.ReadAllText(Path.ChangeExtension(a, ".txt")));
        Assert.True(File.Exists(a));
    }

    [Fact] public async Task EmptyResultKeepsOldTranscript()
    {
        var a = Path.Combine(dir, "2026-12-03 0505h - Old.m4a"); File.WriteAllText(a, "x");
        File.WriteAllText(Path.ChangeExtension(a, ".txt"), "old");
        var p = new NoteProcessor(new Audio(), new Tr(""), new HeuristicTitleGenerator());
        await Assert.ThrowsAsync<InvalidOperationException>(() => p.RetranscribeAsync(a));
        Assert.Equal("old", File.ReadAllText(Path.ChangeExtension(a, ".txt")));
    }

    [Fact] public async Task RetitleRenamesAudioAndText()
    {
        var a = Path.Combine(dir, "2026-12-03 0505h (2) - Old.m4a"); File.WriteAllText(a, "x");
        File.WriteAllText(Path.ChangeExtension(a, ".txt"), "t");
        var p = new NoteProcessor(new Audio(), new Tr("x"), new HeuristicTitleGenerator());
        var n = await p.RetitleAsync(a, "Buy milk tomorrow morning.");
        Assert.Equal(Path.Combine(dir, "2026-12-03 0505h (2) - Buy milk tomorrow morning.m4a"), n);
        Assert.True(File.Exists(Path.ChangeExtension(n!, ".txt")));
        Assert.False(File.Exists(a));
    }
}

public class ApiRedactionTests
{
    sealed class H : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new StringContent("bad key SECRET-KEY here") });
    }

    [Fact] public async Task EchoedKeyIsBlankedInErrors()
    {
        var ep = new ApiEndpoint(ApiStyle.OpenAi, "https://api.example.com/v1", "SECRET-KEY", "m");
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => new ApiTextClient(ep, new HttpClient(new H())).AskAsync("s", "u", 5, default));
        Assert.DoesNotContain("SECRET-KEY", ex.Message);
        Assert.Contains("***", ex.Message);
    }
}
