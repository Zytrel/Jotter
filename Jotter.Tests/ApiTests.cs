using System.Net;
using System.Text;
using Jotter.Core;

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

    static ApiEndpoint Ep(ApiProvider s, string url = "https://api.example.com/v1") => new(s, url, "SECRET-KEY", "m1");

    [Fact] public async Task OpenAiChatRequestAndResponse()
    {
        var h = new Fake((_, _) => (HttpStatusCode.OK, """{"choices":[{"message":{"content":" Hello title "}}]}"""));
        var r = await new ApiTextClient(Ep(ApiProvider.OpenAi), new HttpClient(h)).AskAsync("sys", "usr", 20, default);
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
        var r = await new ApiTextClient(Ep(ApiProvider.Anthropic, "https://api.anthropic.com"), new HttpClient(h)).AskAsync("sys", "usr", 20, default);
        Assert.Equal("Titel", r);
        var (req, body) = h.Calls.Single();
        Assert.Equal("https://api.anthropic.com/v1/messages", req.RequestUri!.ToString());
        Assert.Equal("SECRET-KEY", req.Headers.GetValues("x-api-key").Single());
        Assert.Equal("2023-06-01", req.Headers.GetValues("anthropic-version").Single());
        Assert.Contains("\"system\":\"sys\"", body);
        Assert.DoesNotContain("temperature", body);   // refused with 400 by the current models
    }

    [Theory]
    [InlineData("claude-haiku-5-5", "disabled", null, 24)]
    [InlineData("claude-sonnet-5-5", "between_tools", null, 24)]
    [InlineData("claude-opus-5-5", null, "low", 4024)]   // always thinks: little effort, but room for it
    [InlineData("claude-sonnet-5-6", null, "low", 4024)]
    [InlineData("claude-haiku-4-5", null, null, 4024)]   // knows neither field
    public void AnthropicThinkingDoesNotEatTheShortAnswer(string model, string? thinking, string? effort, int limit)
    {
        var body = ApiTextClient.AnthropicBody(model, "s", "u", 24);
        Assert.Equal(thinking, body["thinking"]?["type"]?.GetValue<string>());
        Assert.Equal(effort, body["output_config"]?["effort"]?.GetValue<string>());
        Assert.Equal(limit, body["max_tokens"]!.GetValue<int>());
    }

    [Fact] public async Task AnthropicAnswerIsFoundBehindTheThinking()
    {
        var h = new Fake((_, _) => (HttpStatusCode.OK, """{"content":[{"type":"thinking","thinking":"","signature":"x"},{"type":"text","text":"Titel"}]}"""));
        Assert.Equal("Titel", await new ApiTextClient(Ep(ApiProvider.Anthropic), new HttpClient(h)).AskAsync("s", "u", 24, default));
    }

    [Fact] public async Task ErrorDoesNotLeakKey()
    {
        var h = new Fake((_, _) => (HttpStatusCode.Unauthorized, """{"error":"bad key"}"""));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => new ApiTextClient(Ep(ApiProvider.OpenAi), new HttpClient(h)).AskAsync("s", "u", 5, default));
        Assert.Contains("401", ex.Message);
        Assert.DoesNotContain("SECRET-KEY", ex.Message);
    }

    [Theory]
    [InlineData("http://api.example.com/v1")]
    [InlineData("ftp://x")]
    [InlineData("nonsense")]
    public void RejectsInsecureOrInvalidUrls(string url) => Assert.Throws<InvalidOperationException>(() => Ep(ApiProvider.OpenAi, url).RequireSafeUri());

    [Fact] public void AllowsLocalhostHttp() => Ep(ApiProvider.OpenAi, "http://localhost:1234/v1").RequireSafeUri();

    /// <summary>Regression: without a User-Agent Groq answered 403 "Access denied" (Cloudflare), so the app silently used the local model.</summary>
    [Fact] public async Task RequestsCarryAUserAgent()
    {
        var h = new Fake((_, _) => (HttpStatusCode.OK, """{"text":"x"}"""));
        var t = ApiTranscriber.Create(Ep(ApiProvider.Groq), "auto", ApiHttp.Create(TimeSpan.FromSeconds(30), h));
        await t.TranscribeAsync(new MemoryStream([1]));
        Assert.Contains("Jotter", h.Calls.Single().Req.Headers.UserAgent.ToString());
    }

    [Fact] public async Task Forbidden_error_explains_network_cause()
    {
        var h = new Fake((_, _) => (HttpStatusCode.Forbidden, """{"error":{"message":"Access denied. Please check your network settings."}}"""));
        var t = ApiTranscriber.Create(Ep(ApiProvider.Groq), "auto", new HttpClient(h));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => t.TranscribeAsync(new MemoryStream([1])));
        Assert.Contains("403", ex.Message); Assert.Contains("VPN", ex.Message);
    }

    /// <summary>Regression: PIA's split tunnel did not bypass .NET's dual-stack IPv6 sockets, so connections must use a plain IPv4 socket.</summary>
    [Fact] public async Task Connects_with_a_plain_ipv4_socket()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var accept = listener.AcceptSocketAsync();
            using var s = await ApiHttp.ConnectAsync("127.0.0.1", port, default);
            using var server = await accept;
            Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, s.AddressFamily);
            Assert.False(s.LocalEndPoint is IPEndPoint ep && ep.Address.IsIPv4MappedToIPv6);
        }
        finally { listener.Stop(); }
    }

    [Fact] public async Task Default_client_sends_requests_through_the_ipv4_connect()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var serve = Task.Run(async () =>
            {
                using var c = await listener.AcceptTcpClientAsync();
                var family = c.Client.RemoteEndPoint!.AddressFamily;
                var stream = c.GetStream();
                var buf = new byte[4096];
                await stream.ReadAsync(buf);
                var reply = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
                await stream.WriteAsync(reply);
                return family;
            });
            using var http = ApiHttp.Create(TimeSpan.FromSeconds(20));
            Assert.Equal("ok", await http.GetStringAsync($"http://127.0.0.1:{port}/"));
            Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, await serve);
        }
        finally { listener.Stop(); }
    }

    [Fact] public async Task Connect_failure_is_a_socket_exception()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();   // nothing listens there any more
        await Assert.ThrowsAnyAsync<System.Net.Sockets.SocketException>(() => ApiHttp.ConnectAsync("127.0.0.1", port, default));
    }

    sealed class Throws : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            => throw new HttpRequestException("name resolution failed", new System.Net.Sockets.SocketException(11001));
    }

    [Fact] public async Task Connection_failure_is_rethrown_unchanged_after_being_logged()
    {
        var t = ApiTranscriber.Create(Ep(ApiProvider.Groq), "auto", new HttpClient(new Throws()));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => t.TranscribeAsync(new MemoryStream([1])));
        Assert.Equal("name resolution failed", ex.Message);
    }

    [Fact] public async Task TranscriptionPostsMultipart()
    {
        var h = new Fake((_, _) => (HttpStatusCode.OK, """{"text":" Hallo Welt "}"""));
        var t = ApiTranscriber.Create(Ep(ApiProvider.OpenAi), "de", new HttpClient(h));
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

    /// <summary>Regression: a failing OpenAI-style upload disposed the request and closed the audio stream, so the local fallback crashed.</summary>
    [Fact] public async Task FallbackStillReadsAudioAfterFailedUpload()
    {
        var h = new Fake((_, _) => (HttpStatusCode.TooManyRequests, """{"error":"no credits"}"""));
        var api = ApiTranscriber.Create(Ep(ApiProvider.OpenAi), "de", new HttpClient(h));
        var warnings = new List<string>();
        var local = new ReadsAll();
        var r = await new FallbackTranscriber(api, local, warnings.Add).TranscribeAsync(new MemoryStream([1, 2, 3, 4]));
        Assert.Equal("4", r);
        Assert.Single(warnings);
        Assert.Contains("429", warnings[0]);
    }

    sealed class ReadsAll : ITranscriber
    {
        public async Task<string> TranscribeAsync(Stream s, CancellationToken ct = default)
        { using var ms = new MemoryStream(); await s.CopyToAsync(ms, ct); return ms.Length.ToString(); }
    }

    [Fact] public async Task Declined_fallback_fails_instead_of_switching_and_asks_only_once()
    {
        var asked = 0;
        var policy = new FallbackPolicy((_, _) => { asked++; return Task.FromResult(false); });
        var t = new FallbackTranscriber(new Boom(), new Ok("local"), _ => { }, policy);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.TranscribeAsync(new MemoryStream()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.TranscribeAsync(new MemoryStream()));
        Assert.Equal(1, asked);
    }

    /// <summary>An HttpClient timeout surfaces as TaskCanceledException; it must count as a failed online request, not as the user's cancel.</summary>
    sealed class TimesOut : ITranscriber
    {
        public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default)
            => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 300 seconds elapsing.", new TimeoutException());
    }

    [Fact] public async Task Timeout_of_the_online_backend_falls_back_to_local()
    {
        var warnings = new List<string>();
        Assert.Equal("local", await new FallbackTranscriber(new TimesOut(), new Ok("local"), warnings.Add).TranscribeAsync(new MemoryStream()));
        Assert.Single(warnings);
    }

    [Fact] public async Task Users_cancel_is_not_turned_into_a_fallback()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var warnings = new List<string>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FallbackTranscriber(new TimesOut(), new Ok("local"), warnings.Add).TranscribeAsync(new MemoryStream([1]), cts.Token));
        Assert.Empty(warnings);
    }

    [Fact] public async Task Accepted_fallback_uses_local_model()
    {
        var policy = new FallbackPolicy((_, _) => Task.FromResult(true));
        Assert.Equal("local", await new FallbackTranscriber(new Boom(), new Ok("local"), _ => { }, policy).TranscribeAsync(new MemoryStream()));
    }

    [Fact] public async Task TextFallsBackToHeuristicTitleWithWarning()
    {
        var warnings = new List<string>();
        var h = new Fake((_, _) => (HttpStatusCode.InternalServerError, "{}"));
        var api = new TextTasks(new ApiTextClient(Ep(ApiProvider.OpenAi), new HttpClient(h)).AskAsync, new HeuristicTitleGenerator());
        var fb = new FallbackText(api, api, new HeuristicTitleGenerator(), null, warnings.Add);
        Assert.Equal("Call the dentist tomorrow", await fb.GenerateAsync("Okay so I need to call the dentist tomorrow."));
        Assert.Equal("a (\"b\"?)", await fb.CorrectAsync("a (\"b\"?)"));
        Assert.Equal(2, warnings.Count);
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
        var a = Path.Combine(dir, "2026-12-03 0505 - Old.m4a"); File.WriteAllText(a, "x");
        File.WriteAllText(Path.ChangeExtension(a, ".txt"), "old");
        var p = new NoteProcessor(new Audio(), new Tr("Brand new transcript."), new HeuristicTitleGenerator());
        Assert.Equal("Brand new transcript.", await p.RetranscribeAsync(a));
        Assert.Equal("Brand new transcript.", File.ReadAllText(Path.ChangeExtension(a, ".txt")));
        Assert.True(File.Exists(a));
    }

    [Fact] public async Task EmptyResultKeepsOldTranscript()
    {
        var a = Path.Combine(dir, "2026-12-03 0505 - Old.m4a"); File.WriteAllText(a, "x");
        File.WriteAllText(Path.ChangeExtension(a, ".txt"), "old");
        var p = new NoteProcessor(new Audio(), new Tr(""), new HeuristicTitleGenerator());
        await Assert.ThrowsAsync<NoSpeechException>(() => p.RetranscribeAsync(a));
        Assert.Equal("old", File.ReadAllText(Path.ChangeExtension(a, ".txt")));
    }

    [Fact] public async Task RetranscribeNeverRenames()
    {
        var a = Path.Combine(dir, "2026-12-03 0505 - Old.m4a"); File.WriteAllText(a, "x");
        var p = new NoteProcessor(new Audio(), new Tr("Completely different content here."), new HeuristicTitleGenerator());
        await p.RetranscribeAsync(a);
        Assert.Equal([a, Path.ChangeExtension(a, ".txt")], Directory.GetFiles(dir).OrderBy(f => f.EndsWith(".txt")));
    }
}

public class TextModelDiscoveryTests
{
    sealed class Fake(Func<HttpRequestMessage, string, (HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string Body)> Calls = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content == null ? "" : await r.Content.ReadAsStringAsync(ct);
            Calls.Add((r.Method, r.RequestUri!.ToString(), body));
            var (code, json) = reply(r, body);
            return new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact] public async Task A_refused_model_is_replaced_by_one_the_key_can_use_and_remembered()
    {
        var h = new Fake((r, body) =>
            r.Method == HttpMethod.Get ? (HttpStatusCode.OK, """{"data":[{"id":"whisper-large-v3"},{"id":"openai/gpt-oss-20b"},{"id":"llama-guard-4"},{"id":"qwen/qwen3-32b"},{"id":"llama-3.3-70b-versatile"}]}""")
            : body.Contains("\"gone-model\"") ? (HttpStatusCode.NotFound, """{"error":{"message":"The model `gone-model` does not exist or you do not have access to it.","code":"model_not_found"}}""")
            : (HttpStatusCode.OK, """{"choices":[{"message":{"content":"A title"}}]}"""));
        var ep = new ApiEndpoint(ApiProvider.Groq, "https://api.groq.com/openai/v1", "KEY", "gone-model");
        var c = new ApiTextClient(ep, new HttpClient(h));
        Assert.Equal("A title", await c.AskAsync("s", "u", 20, default));
        Assert.Contains(h.Calls, x => x.Method == HttpMethod.Post && x.Body.Contains("\"llama-3.3-70b-versatile\""));
        var before = h.Calls.Count;
        Assert.Equal("A title", await c.AskAsync("s", "u", 20, default));
        Assert.Equal(before + 1, h.Calls.Count);   // remembered: one request, no new lookup
    }

    [Fact] public async Task Without_any_usable_model_the_original_error_is_thrown()
    {
        var h = new Fake((r, _) => r.Method == HttpMethod.Get ? (HttpStatusCode.OK, """{"data":[{"id":"whisper-large-v3"}]}""")
            : (HttpStatusCode.NotFound, """{"error":{"message":"nope","code":"model_not_found"}}"""));
        var c = new ApiTextClient(new ApiEndpoint(ApiProvider.Groq, "https://api.groq.com/openai/v1", "KEY", "x"), new HttpClient(h));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => c.AskAsync("s", "u", 20, default));
        Assert.Contains("model_not_found", ex.Message);
    }

    [Theory]
    [InlineData("whisper-large-v3", false)]
    [InlineData("llama-guard-4-12b", false)]
    [InlineData("canopylabs/orpheus-v1-english", false)]
    [InlineData("llama-3.1-8b-instant", true)]
    [InlineData("openai/gpt-oss-20b", true)]
    public void Chat_models_are_told_apart(string id, bool chat) => Assert.Equal(chat, ApiTextClient.IsChatModel(id));

    [Theory]
    [InlineData("gpt-6-luna", "max_completion_tokens", true, true)]
    [InlineData("gpt-5-mini", "max_completion_tokens", false, false)]
    [InlineData("o4-mini", "max_completion_tokens", false, false)]
    [InlineData("gpt-4o-mini", "max_tokens", true, false)]
    [InlineData("qwen/qwen3.8-27b", "max_tokens", true, false)]
    [InlineData("openai/gpt-oss-20b", "max_tokens", true, false)]
    public void Chat_body_uses_the_fields_the_model_accepts(string model, string limit, bool temperature, bool noReasoning)
    {
        var b = ApiTextClient.ChatBody(model, "sys", "user", 24);
        Assert.Equal(24, (int)b[limit]!);
        Assert.False(b.ContainsKey(limit == "max_tokens" ? "max_completion_tokens" : "max_tokens"));   // never both
        Assert.Equal(temperature, b.ContainsKey("temperature"));
        Assert.Equal(noReasoning, b["reasoning_effort"]?.GetValue<string>() == "none");
        Assert.Equal(2, b["messages"]!.AsArray().Count);
    }

    [Fact] public void Reasoning_models_rank_last() => Assert.True(ApiTextClient.ModelRank("openai/gpt-oss-120b") > ApiTextClient.ModelRank("llama-3.3-70b-versatile"));
}

public class RetranscribeRenameTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    sealed class Audio : IAudioTools { public Stream DecodeTo16kWav(string p) => new MemoryStream(); public void NormalizeInPlace(string p) { } }
    sealed class Tr(string t) : ITranscriber { public Task<string> TranscribeAsync(Stream s, CancellationToken ct = default) => Task.FromResult(t); }
    sealed class Title(string t) : ITitleGenerator { public string Generate(string transcript) => t; }

    string[] Files() => Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

    [Fact] public async Task Legacy_name_gets_the_current_format_and_a_new_title()
    {
        var a = Path.Combine(dir, "2026-12-06 11-35 - Recording.m4a"); File.WriteAllText(a, "x");
        var p = new NoteProcessor(new Audio(), new Tr("Call the dentist tomorrow."), new Title("Dentist call"));
        var r = await p.RetranscribeAndRenameAsync(a);
        Assert.Equal(Path.Combine(dir, "2026-12-06 1135 - Dentist call.m4a"), r.AudioPath);
        Assert.Equal(["2026-12-06 1135 - Dentist call.m4a", "2026-12-06 1135 - Dentist call.txt"], Files());
        Assert.Equal("Call the dentist tomorrow.", File.ReadAllText(Path.Combine(dir, "2026-12-06 1135 - Dentist call.txt")));
    }

    [Fact] public async Task Time_and_counter_are_kept_and_the_old_transcript_goes_away()
    {
        var a = Path.Combine(dir, "2026-12-06 0621 (2) - Old title.m4a"); File.WriteAllText(a, "x");
        File.WriteAllText(Path.ChangeExtension(a, ".txt"), "old");
        File.WriteAllText(Path.Combine(dir, "2026-12-06 0621 - Other.m4a"), "y");
        var p = new NoteProcessor(new Audio(), new Tr("Something new to say."), new Title("New title"));
        var r = await p.RetranscribeAndRenameAsync(a);
        Assert.Equal(Path.Combine(dir, "2026-12-06 0621 (2) - New title.m4a"), r.AudioPath);
        Assert.Equal(["2026-12-06 0621 (2) - New title.m4a", "2026-12-06 0621 (2) - New title.txt", "2026-12-06 0621 - Other.m4a"], Files().Order(StringComparer.Ordinal).ToArray());
    }

    [Fact] public async Task Same_title_only_rewrites_the_transcript()
    {
        var a = Path.Combine(dir, "2026-12-06 0621 - Same.m4a"); File.WriteAllText(a, "x");
        var p = new NoteProcessor(new Audio(), new Tr("Some words here."), new Title("Same"));
        var r = await p.RetranscribeAndRenameAsync(a);
        Assert.Equal(a, r.AudioPath);
        Assert.Equal(["2026-12-06 0621 - Same.m4a", "2026-12-06 0621 - Same.txt"], Files());
    }

    [Fact] public async Task Empty_result_changes_nothing()
    {
        var a = Path.Combine(dir, "2026-12-06 0621 - Keep.m4a"); File.WriteAllText(a, "x");
        File.WriteAllText(Path.ChangeExtension(a, ".txt"), "old");
        var p = new NoteProcessor(new Audio(), new Tr(""), new Title("Other"));
        await Assert.ThrowsAsync<NoSpeechException>(() => p.RetranscribeAndRenameAsync(a));
        Assert.Equal(["2026-12-06 0621 - Keep.m4a", "2026-12-06 0621 - Keep.txt"], Files());
        Assert.Equal("old", File.ReadAllText(Path.ChangeExtension(a, ".txt")));
    }

    [Fact] public async Task Cancelled_run_changes_nothing()
    {
        var a = Path.Combine(dir, "2026-12-06 11-35 - Recording.m4a"); File.WriteAllText(a, "x");
        using var cts = new CancellationTokenSource(); cts.Cancel();
        var p = new NoteProcessor(new Audio(), new Tr("Some words here."), new Title("T"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.RetranscribeAndRenameAsync(a, cts.Token));
        Assert.Equal(["2026-12-06 11-35 - Recording.m4a"], Files());
    }
}

public class ModelDownloaderTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    [Fact] public async Task CompleteFileIsKept()
    {
        var f = Path.Combine(dir, "m.bin"); File.WriteAllBytes(f, new byte[100]);
        await ModelDownloader.EnsureAsync("http://127.0.0.1:1/none", f, ProgressKind.DownloadingWhisper, null, default);   // existing file: no download attempted
        Assert.Equal(100, new FileInfo(f).Length);
    }
}

public class ProviderTests
{
    sealed class Fake(Func<HttpRequestMessage, string, (System.Net.HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Req, string Body)> Calls = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content == null ? "" : r.Content is ByteArrayContent ? "<bytes>" : await r.Content.ReadAsStringAsync(ct);
            Calls.Add((r, body));
            var (code, json) = reply(r, body);
            return new HttpResponseMessage(code) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        }
    }

    static ApiEndpoint Ep(ApiProvider p, string model = "m") => new(p, ApiProviders.Get(p).DefaultUrl, "KEY", model);
    static Stream Audio() => new MemoryStream([1, 2, 3, 4]);
    const System.Net.HttpStatusCode Ok = System.Net.HttpStatusCode.OK;

    [Fact] public async Task GroqUsesItsOpenAiCompatibleUrl()
    {
        var h = new Fake((_, _) => (Ok, """{"text":"hi"}"""));
        Assert.Equal("hi", await ApiTranscriber.Create(Ep(ApiProvider.Groq), "auto", new HttpClient(h)).TranscribeAsync(Audio()));
        Assert.Equal("https://api.groq.com/openai/v1/audio/transcriptions", h.Calls.Single().Req.RequestUri!.ToString());
    }

    [Fact] public async Task GeminiTranscriptionSendsInlineAudioAndKeyHeader()
    {
        var h = new Fake((_, _) => (Ok, """{"candidates":[{"content":{"parts":[{"text":" Hallo "}]}}]}"""));
        var r = await ApiTranscriber.Create(Ep(ApiProvider.Gemini, "gemini-x"), "de", new HttpClient(h)).TranscribeAsync(Audio());
        Assert.Equal("Hallo", r);
        var (req, body) = h.Calls.Single();
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-x:generateContent", req.RequestUri!.GetLeftPart(UriPartial.Path));
        Assert.Equal("KEY", req.Headers.GetValues("x-goog-api-key").Single());
        Assert.DoesNotContain("KEY", req.RequestUri.ToString());   // the key is never put into the URL
        Assert.Contains("inline_data", body); Assert.Contains("audio/wav", body); Assert.Contains("most likely", body);
    }

    [Fact] public async Task DeepgramSendsRawAudioWithTokenAuth()
    {
        var h = new Fake((_, _) => (Ok, """{"results":{"channels":[{"alternatives":[{"transcript":"guten tag"}]}]}}"""));
        var r = await ApiTranscriber.Create(Ep(ApiProvider.Deepgram, "nova-3"), "auto", new HttpClient(h)).TranscribeAsync(Audio());
        Assert.Equal("guten tag", r);
        var req = h.Calls.Single().Req;
        Assert.Equal("Token KEY", req.Headers.Authorization!.ToString());
        Assert.Contains("model=nova-3", req.RequestUri!.Query);
        Assert.Contains("detect_language=true", req.RequestUri.Query);
        Assert.Contains("mip_opt_out=true", req.RequestUri.Query);   // the audio must not be used to improve the models
        Assert.Equal("audio/wav", req.Content!.Headers.ContentType!.MediaType);
    }

    [Fact] public async Task AssemblyAiUploadsCreatesJobAndPolls()
    {
        var polls = 0;
        var h = new Fake((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v2/upload" => (Ok, """{"upload_url":"https://cdn.example/a"}"""),
            "/v2/transcript" => (Ok, """{"id":"job1"}"""),
            _ => (Ok, ++polls < 2 ? """{"status":"processing"}""" : """{"status":"completed","text":"fertig"}""")
        });
        var t = new AssemblyAiTranscriber(Ep(ApiProvider.AssemblyAi, ""), "de", new HttpClient(h), null, TimeSpan.FromMilliseconds(1));
        Assert.Equal("fertig", await t.TranscribeAsync(Audio()));
        Assert.All(h.Calls, c => Assert.Equal("KEY", c.Req.Headers.GetValues("authorization").Single()));
        Assert.Contains("language_code", h.Calls[1].Body);
        Assert.DoesNotContain("speech_model", h.Calls[1].Body);   // empty model = provider default
    }

    [Fact] public async Task AssemblyAiReportsJobError()
    {
        var h = new Fake((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v2/upload" => (Ok, """{"upload_url":"u"}"""),
            "/v2/transcript" => (Ok, """{"id":"j"}"""),
            _ => (Ok, """{"status":"error","error":"bad audio KEY"}""")
        });
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssemblyAiTranscriber(Ep(ApiProvider.AssemblyAi, ""), "auto", new HttpClient(h), null, TimeSpan.FromMilliseconds(1)).TranscribeAsync(Audio()));
        Assert.DoesNotContain("KEY", ex.Message);
    }

    [Fact] public async Task GeminiTextUsesSystemInstruction()
    {
        var h = new Fake((_, _) => (Ok, """{"candidates":[{"content":{"parts":[{"text":"Titel"}]}}]}"""));
        Assert.Equal("Titel", await new ApiTextClient(Ep(ApiProvider.Gemini), new HttpClient(h)).AskAsync("sys", "usr", 20, default));
        Assert.Contains("systemInstruction", h.Calls.Single().Body);
        Assert.Equal("KEY", h.Calls.Single().Req.Headers.GetValues("x-goog-api-key").Single());
    }

    [Fact] public async Task GeminiLeavesRoomForThinkingAndSkipsThoughts()
    {
        var h = new Fake((_, _) => (Ok, """{"candidates":[{"content":{"parts":[{"text":"hmm","thought":true},{"text":"Ein "},{"text":"Titel"}]}}]}"""));
        Assert.Equal("Ein Titel", await new ApiTextClient(Ep(ApiProvider.Gemini, "gemini-3.8-flash"), new HttpClient(h)).AskAsync("sys", "usr", 24, default));
        Assert.Contains("\"maxOutputTokens\":4024", h.Calls.Single().Body);
        Assert.Contains("\"thinkingLevel\":\"low\"", h.Calls.Single().Body);
        Assert.Null(ApiTextClient.GeminiBody("gemini-3.5-flash-lite", "s", "u", 24)["generationConfig"]!["thinkingConfig"]);
    }

    [Fact] public async Task GroqTextUsesChatCompletions()
    {
        var h = new Fake((_, _) => (Ok, """{"choices":[{"message":{"content":"T"}}]}"""));
        await new ApiTextClient(Ep(ApiProvider.Groq), new HttpClient(h)).AskAsync("s", "u", 5, default);
        Assert.Equal("https://api.groq.com/openai/v1/chat/completions", h.Calls.Single().Req.RequestUri!.ToString());
    }

    [Fact] public async Task CustomAzureStyleUrlIsUsedAsIsWithApiKeyHeader()
    {
        var url = "https://res.openai.azure.com/openai/deployments/whisper/audio/transcriptions?api-version=2024-06-01";
        var h = new Fake((_, _) => (Ok, """{"text":"x"}"""));
        await ApiTranscriber.Create(new ApiEndpoint(ApiProvider.Custom, url, "KEY", "whisper"), "auto", new HttpClient(h)).TranscribeAsync(Audio());
        var req = h.Calls.Single().Req;
        Assert.Equal(url, req.RequestUri!.ToString());
        Assert.Equal("KEY", req.Headers.GetValues("api-key").Single());
    }

    [Fact] public void ProvidersComeInTheirFixedOrder() =>
        Assert.Equal(["groq", "gemini", "openai", "anthropic", "assemblyai", "deepgram", "custom"], ApiProviders.All.Select(p => p.Id));

    [Fact] public void TheOrderDoesNotChangeTheProviderOfOldSettings()
    {
        Assert.Equal(ApiProvider.OpenAi, ApiProviders.Get("something else").Provider);
        foreach (var p in ApiProviders.All) Assert.Equal(p.Provider, ApiProviders.Get(p.Id).Provider);
    }

    [Fact] public void ProvidersWithoutAbilityAreRejected()
    {
        Assert.Throws<NotSupportedException>(() => ApiTranscriber.Create(Ep(ApiProvider.Anthropic)));
        Assert.False(ApiProviders.Get(ApiProvider.Anthropic).Transcribes);
        Assert.False(ApiProviders.Get(ApiProvider.Deepgram).Texts);
        Assert.False(ApiProviders.Get(ApiProvider.AssemblyAi).Texts);
    }
}
