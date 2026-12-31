using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Jotter.Core;

/// <summary>Connection data for one API backend. The key is only kept in memory; it is never logged.</summary>
public sealed record ApiEndpoint(ApiProvider Provider, string BaseUrl, string Key, string Model)
{
    /// <summary>Plain http is only allowed for local servers (LM Studio, Ollama, ...); everything else must use https.</summary>
    public Uri RequireSafeUri()
    {
        if (!Uri.TryCreate(BaseUrl.Trim(), UriKind.Absolute, out var u)) throw new InvalidOperationException("Invalid API endpoint URL.");
        if (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback)) return u;
        throw new InvalidOperationException("The API endpoint must use https (http is only allowed for localhost).");
    }

    /// <summary>
    /// Base URL + path. A custom URL that already contains the path (for example an Azure OpenAI deployment URL
    /// ".../audio/transcriptions?api-version=...") is used as it is.
    /// </summary>
    public Uri Url(string path)
    {
        var u = RequireSafeUri();
        if (u.AbsolutePath.Contains("/" + path.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)) return u;
        var b = new UriBuilder(u) { Path = u.AbsolutePath.TrimEnd('/') + "/" + path.TrimStart('/') };
        return b.Uri;
    }

    internal void AddOpenAiAuth(HttpRequestMessage req)
    {
        if (Key.Length == 0) return;
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        if (Provider == ApiProvider.Custom && new Uri(BaseUrl).Host.EndsWith(".openai.azure.com", StringComparison.OrdinalIgnoreCase))
            req.Headers.Add("api-key", Key);   // Azure OpenAI expects the key in this header
    }

    /// <summary>Shortens a provider error body for messages/logs and blanks out the key in case the provider echoes it.</summary>
    internal string Safe(string body)
    {
        if (Key.Length > 0) body = body.Replace(Key, "***");
        return body.Length > 300 ? body[..300] : body;
    }
}

/// <summary>
/// HTTP client for all online requests. .NET sends no User-Agent by default, and Groq's Cloudflare front rejects such
/// requests with 403 "Access denied. Please check your network settings." (found on a real PC), so every request identifies itself.
/// </summary>
public static class ApiHttp
{
    public static HttpClient Create(TimeSpan timeout, HttpMessageHandler? handler = null)
    {
        var c = handler == null ? new HttpClient(CreateHandler(), true) : new HttpClient(handler, false);
        c.Timeout = timeout;
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Jotter/1.0 (+https://github.com/Zytrel/Jotter)");
        return c;
    }

    /// <summary>
    /// The default handler opens one dual-stack IPv6 socket for every connection, IPv4 included (as an IPv4-mapped address).
    /// VPN split tunnels such as PIA's "Bypass VPN" do not redirect such sockets when they block IPv6, so the request still went
    /// through the VPN and Groq refused the VPN's exit address with 403 (found on a real PC). Connecting with a socket of the
    /// address's own family, IPv4 first, makes the split tunnel see a normal IPv4 connection.
    /// </summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = async (ctx, ct) =>
            new NetworkStream(await ConnectAsync(ctx.DnsEndPoint.Host, ctx.DnsEndPoint.Port, ct), ownsSocket: true),
    };

    /// <summary>Connects to the host's IPv4 addresses first, then IPv6, each with a single-family (not dual-stack) socket.</summary>
    public static async Task<Socket> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(host, out var ip) ? [ip] : await Dns.GetHostAddressesAsync(host, ct);
        Exception? last = null;
        foreach (var a in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            var s = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await s.ConnectAsync(new IPEndPoint(a, port), ct);
                return s;
            }
            catch (SocketException e)
            {
                s.Dispose();
                last = e;
            }
            catch
            {
                s.Dispose();
                throw;
            }
        }
        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }
}

public static class ApiTranscriber
{
    /// <summary>Creates the speech-to-text client for the endpoint's provider. All of them send the audio to the provider.</summary>
    /// <remarks>
    /// OpenAI and Groq take at most 25 MB in one upload, and Gemini takes the audio inside the request: a long recording goes
    /// to them in pieces (<see cref="LongAudioTranscriber"/>). Deepgram and AssemblyAI take hours of audio in one piece.
    /// </remarks>
    public static ITranscriber Create(ApiEndpoint ep, string language = "auto", HttpClient? http = null, Action<ProgressInfo>? report = null) => ep.Provider switch
    {
        ApiProvider.OpenAi or ApiProvider.Groq or ApiProvider.Custom => new LongAudioTranscriber(new OpenAiTranscriber(ep, language, http, report)),
        ApiProvider.Gemini => new LongAudioTranscriber(new GeminiTranscriber(ep, language, http, report)),
        ApiProvider.Deepgram => new DeepgramTranscriber(ep, language, http, report),
        ApiProvider.AssemblyAi => new AssemblyAiTranscriber(ep, language, http, report),
        _ => throw new NotSupportedException($"{ep.Provider} does not offer speech-to-text.")
    };

    internal static async Task<byte[]> ReadAllAsync(Stream s, CancellationToken ct)
    {
        // The decoded audio usually is a MemoryStream already: one copy instead of a growing buffer plus a copy (a long recording is 100+ MB).
        if (s is MemoryStream whole && whole.Position == 0) return whole.ToArray();
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    static string DescribeChain(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e != null; e = e.InnerException) parts.Add(e.GetType().Name + ": " + e.Message);
        return string.Join(" -> ", parts);
    }

    /// <summary>The proxy .NET would use for the address (system/VPN proxy settings), without credentials; "none" if direct.</summary>
    static string ProxyFor(Uri? uri)
    {
        try
        {
            if (uri == null) return "?";
            var p = System.Net.WebRequest.DefaultWebProxy?.GetProxy(uri);
            return p == null || p.Host == uri.Host ? "none" : p.GetLeftPart(UriPartial.Authority);
        }
        catch { return "unknown"; }
    }

    internal static async Task<string> SendAsync(HttpClient client, HttpRequestMessage req, ApiEndpoint ep, string what, CancellationToken ct)
    {
        using (req)
        {
            var host = req.RequestUri?.Host ?? "?";
            HttpResponseMessage resp;
            try { resp = await client.SendAsync(req, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // No HTTP answer at all: record the real reason (DNS, TLS, proxy, connection reset ...) instead of guessing.
                Log.Info($"{what}: request to {host} failed before any answer ({DescribeChain(ex)}); proxy: {ProxyFor(req.RequestUri)}");
                throw;
            }
            using var _ = resp;
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                var hdr = string.Join(", ", new[] { "Server", "CF-RAY", "Via", "Retry-After", "X-Request-Id" }
                    .Select(n => resp.Headers.TryGetValues(n, out var v) ? $"{n}={string.Join("|", v)}" : null).OfType<string>());
                var snippet = ep.Safe(body.Length > 500 ? body[..500] : body).ReplaceLineEndings(" ");
                Log.Info($"{what}: {host} answered {(int)resp.StatusCode} {resp.ReasonPhrase}; headers: {(hdr.Length == 0 ? "-" : hdr)}; proxy: {ProxyFor(req.RequestUri)}; body: {snippet}");
                var hint = (int)resp.StatusCode == 403 ? " Hint: 403 usually means the provider (or a firewall/VPN/proxy in front of it) blocks this connection; try without VPN/proxy or from another network." : "";
                throw new HttpRequestException($"{what} returned {(int)resp.StatusCode}: {ep.Safe(body)}{hint}", null, resp.StatusCode);
            }
            return body;
        }
    }
}

/// <summary>OpenAI, Groq and any OpenAI-compatible server (/audio/transcriptions, multipart).</summary>
public sealed class OpenAiTranscriber(ApiEndpoint ep, string language, HttpClient? http = null, Action<ProgressInfo>? report = null) : ITranscriber
{
    readonly HttpClient client = http ?? ApiHttp.Create(TimeSpan.FromMinutes(5));

    public async Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default)
    {
        var url = ep.Url("audio/transcriptions");
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(await ApiTranscriber.ReadAllAsync(wav16kMono, ct));   // a copy: disposing the request must not close the caller's stream
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "audio.wav");
        form.Add(new StringContent(ep.Model), "model");
        // gpt-transcribe replaces "language" with its own field and answers JSON by default: send neither.
        var ownLanguage = ep.Model.StartsWith("gpt-transcribe", StringComparison.OrdinalIgnoreCase);
        if (!ownLanguage) form.Add(new StringContent("json"), "response_format");
        if (language != "auto" && !ownLanguage) form.Add(new StringContent(language), "language");
        // Style hint: Whisper continues the style of this text, which avoids all-lowercase output without punctuation.
        if (TextTasks.StylePrompt(language) is { } style) form.Add(new StringContent(style), "prompt");
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        ep.AddOpenAiAuth(req);
        var body = await ApiTranscriber.SendAsync(client, req, ep, "Transcription API", ct);
        return JsonNode.Parse(body)?["text"]?.GetValue<string>()?.Trim() ?? throw new InvalidOperationException("Transcription API returned no text.");
    }
}

/// <summary>Google Gemini: the audio is sent inline to generateContent with a "transcribe" instruction.</summary>
public sealed class GeminiTranscriber(ApiEndpoint ep, string language, HttpClient? http = null, Action<ProgressInfo>? report = null) : ITranscriber
{
    readonly HttpClient client = http ?? ApiHttp.Create(TimeSpan.FromMinutes(5));

    public async Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default)
    {
        var url = ep.Url($"models/{ep.Model}:generateContent");
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        var bytes = await ApiTranscriber.ReadAllAsync(wav16kMono, ct);
        var hint = language == "auto" ? "" : $" The language is most likely '{language}'.";
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(
                    new JsonObject { ["text"] = "Transcribe this audio recording verbatim in its original language. Answer with the transcript text only, without comments." + hint },
                    new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = "audio/wav", ["data"] = Convert.ToBase64String(bytes) } })
            })
        };
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("x-goog-api-key", ep.Key);
        var resp = await ApiTranscriber.SendAsync(client, req, ep, "Gemini API", ct);
        return ApiTextClient.GeminiText(JsonNode.Parse(resp))?.Trim()
               ?? throw new InvalidOperationException("Gemini returned no text.");
    }
}

/// <summary>Deepgram pre-recorded audio: raw audio body to /listen. Every request opts out of its model improvement program (mip_opt_out).</summary>
public sealed class DeepgramTranscriber(ApiEndpoint ep, string language, HttpClient? http = null, Action<ProgressInfo>? report = null) : ITranscriber
{
    readonly HttpClient client = http ?? ApiHttp.Create(TimeSpan.FromMinutes(5));

    public async Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default)
    {
        var lang = language == "auto" ? "detect_language=true" : "language=" + Uri.EscapeDataString(language);
        var url = new Uri(ep.Url("listen").ToString() + $"?model={Uri.EscapeDataString(ep.Model)}&smart_format=true&mip_opt_out=true&{lang}");
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        var content = new ByteArrayContent(await ApiTranscriber.ReadAllAsync(wav16kMono, ct));
        content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Token", ep.Key);
        var body = await ApiTranscriber.SendAsync(client, req, ep, "Deepgram API", ct);
        return JsonNode.Parse(body)?["results"]?["channels"]?[0]?["alternatives"]?[0]?["transcript"]?.GetValue<string>()?.Trim()
               ?? throw new InvalidOperationException("Deepgram returned no transcript.");
    }
}

/// <summary>AssemblyAI: upload the audio, create a transcript job and poll until it is done.</summary>
public sealed class AssemblyAiTranscriber(ApiEndpoint ep, string language, HttpClient? http = null, Action<ProgressInfo>? report = null, TimeSpan? pollEvery = null) : ITranscriber
{
    readonly HttpClient client = http ?? ApiHttp.Create(TimeSpan.FromMinutes(5));
    readonly TimeSpan poll = pollEvery ?? TimeSpan.FromSeconds(2);

    public async Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default)
    {
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        var upload = new HttpRequestMessage(HttpMethod.Post, ep.Url("upload")) { Content = new ByteArrayContent(await ApiTranscriber.ReadAllAsync(wav16kMono, ct)) };
        upload.Headers.TryAddWithoutValidation("authorization", ep.Key);
        var audioUrl = JsonNode.Parse(await ApiTranscriber.SendAsync(client, upload, ep, "AssemblyAI upload", ct))?["upload_url"]?.GetValue<string>()
                       ?? throw new InvalidOperationException("AssemblyAI returned no upload URL.");

        var job = new JsonObject { ["audio_url"] = audioUrl };
        if (language == "auto") job["language_detection"] = true; else job["language_code"] = language;
        if (ep.Model.Length > 0) job["speech_models"] = new JsonArray(ep.Model);
        var create = new HttpRequestMessage(HttpMethod.Post, ep.Url("transcript")) { Content = JsonContent.Create(job) };
        create.Headers.TryAddWithoutValidation("authorization", ep.Key);
        var id = JsonNode.Parse(await ApiTranscriber.SendAsync(client, create, ep, "AssemblyAI", ct))?["id"]?.GetValue<string>()
                 ?? throw new InvalidOperationException("AssemblyAI returned no job id.");

        for (var i = 0; i < 300; i++)   // about 10 minutes at the default interval
        {
            var get = new HttpRequestMessage(HttpMethod.Get, ep.Url("transcript/" + id));
            get.Headers.TryAddWithoutValidation("authorization", ep.Key);
            var node = JsonNode.Parse(await ApiTranscriber.SendAsync(client, get, ep, "AssemblyAI", ct));
            switch (node?["status"]?.GetValue<string>())
            {
                case "completed": return node["text"]?.GetValue<string>()?.Trim() ?? "";
                case "error": throw new InvalidOperationException("AssemblyAI: " + ep.Safe(node["error"]?.GetValue<string>() ?? "transcription failed"));
            }
            await Task.Delay(poll, ct);
        }
        throw new TimeoutException("AssemblyAI did not finish in time.");
    }
}

/// <summary>Chat/messages APIs for titles and corrections: OpenAI-compatible (OpenAI, Groq, custom), Anthropic, Gemini.</summary>
public sealed class ApiTextClient(ApiEndpoint ep, HttpClient? http = null)
{
    readonly HttpClient client = http ?? ApiHttp.Create(TimeSpan.FromMinutes(2));

    string? discoveredModel;   // a model that this key can use, found after the configured one was refused

    /// <summary>Throws on any failure so that the caller can fall back to the local model.</summary>
    public async Task<string?> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        try { return await AskCoreAsync(discoveredModel ?? ep.Model, system, user, maxTokens, ct); }
        catch (HttpRequestException ex) when (ep.Provider is ApiProvider.OpenAi or ApiProvider.Groq && discoveredModel == null
            && ex.Message.Contains("model_not_found", StringComparison.Ordinal))
        {
            // The configured model is gone or not enabled for this key (Groq retires models; projects can restrict them): ask the
            // provider which models this key can use and take the best one for short texts, instead of failing every recording.
            string? alt = null;
            try { alt = await FindUsableModelAsync(ct); }
            catch (Exception lookup) when (lookup is not OperationCanceledException) { Log.Error("Looking up the available models failed", lookup); }
            if (alt == null || alt == ep.Model) throw;
            var result = await AskCoreAsync(alt, system, user, maxTokens, ct);
            discoveredModel = alt;
            Log.Info($"Text model '{ep.Model}' is not available for this key; using '{alt}' instead (change it in Settings, Online services, to make it permanent)");
            return result;
        }
    }

    /// <summary>Lower is better: small instruction models first, reasoning models last (they spend the short token limit on thinking).</summary>
    public static int ModelRank(string id)
    {
        var m = id.ToLowerInvariant();
        string[] good = ["llama-3.1-8b", "gpt-6-luna", "gpt-4o-mini", "gpt-4.1-mini", "gpt-4.1-nano", "llama-3.3-70b", "llama-4", "mistral", "qwen", "gemma"];
        for (var i = 0; i < good.Length; i++) if (m.Contains(good[i])) return i;
        return m.Contains("gpt-oss") || m.Contains("o1") || m.Contains("o3") || m.Contains("o4") ? 100 : 50;
    }

    public static bool IsChatModel(string id)
    {
        var m = id.ToLowerInvariant();
        string[] other = ["whisper", "tts", "orpheus", "embed", "guard", "moderation", "safeguard", "compound", "dall-e", "image", "audio", "realtime", "transcribe", "playai", "vision-preview", "search"];
        return !other.Any(m.Contains);
    }

    async Task<string?> FindUsableModelAsync(CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, ep.Url("models"));
        ep.AddOpenAiAuth(req);
        var root = JsonNode.Parse(await ApiTranscriber.SendAsync(client, req, ep, "Model list", ct));
        var ids = (root?["data"]?.AsArray() ?? []).Select(n => n?["id"]?.GetValue<string>()).OfType<string>().ToList();
        var chat = ids.Where(IsChatModel).OrderBy(ModelRank).ThenBy(i => i, StringComparer.Ordinal).ToList();
        Log.Info($"Models this key can list: {ids.Count}; usable for text: {(chat.Count == 0 ? "none" : string.Join(", ", chat.Take(12)))}");
        return chat.FirstOrDefault();
    }

    /// <summary>
    /// Body of an OpenAI-style chat request. OpenAI's reasoning models (gpt-5, gpt-6, o1/o3/o4) refuse "max_tokens" and count their
    /// thinking against the limit; gpt-6 also refuses a temperature unless reasoning is off. So: gpt-6 runs without reasoning (short
    /// answers need none), gpt-5 and o-models get the new limit field without temperature, everything else (gpt-4o, Groq, local
    /// servers) keeps the classic fields that every OpenAI-compatible server understands.
    /// </summary>
    public static JsonObject ChatBody(string model, string system, string user, int maxTokens)
    {
        var m = model.ToLowerInvariant();
        var body = new JsonObject { ["model"] = model };
        if (m.StartsWith("gpt-6")) { body["max_completion_tokens"] = maxTokens; body["reasoning_effort"] = "none"; body["temperature"] = 0.2; }
        else if (m.StartsWith("gpt-5") || System.Text.RegularExpressions.Regex.IsMatch(m, @"^o\d")) body["max_completion_tokens"] = maxTokens;
        else { body["max_tokens"] = maxTokens; body["temperature"] = 0.2; }
        body["messages"] = new JsonArray(
            new JsonObject { ["role"] = "system", ["content"] = system },
            new JsonObject { ["role"] = "user", ["content"] = user });
        return body;
    }

    /// <summary>Room for the thinking of models that count it against the token limit. Only a limit: a short answer still ends by itself.</summary>
    const int ThinkingRoom = 4000;

    /// <summary>
    /// Body of an Anthropic request. Current models refuse a temperature and think before they answer unless told not to, which would
    /// use up the short limit of a title. How to switch that off depends on the model; those that always think get low effort and room.
    /// </summary>
    public static JsonObject AnthropicBody(string model, string system, string user, int maxTokens)
    {
        var m = model.ToLowerInvariant();
        var off = m.StartsWith("claude-haiku-5") || System.Text.RegularExpressions.Regex.IsMatch(m, @"^claude-(sonnet|opus)-5(-\d{8})?$") ? "disabled"
            : m.StartsWith("claude-sonnet-5-5") ? "between_tools" : null;
        var body = new JsonObject { ["model"] = model, ["max_tokens"] = off != null ? maxTokens : maxTokens + ThinkingRoom, ["system"] = system };
        if (off != null) body["thinking"] = new JsonObject { ["type"] = off };
        else if (new[] { "claude-opus-5", "claude-sonnet-5", "claude-fable-5" }.Any(m.StartsWith)) body["output_config"] = new JsonObject { ["effort"] = "low" };
        body["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user });
        return body;
    }

    /// <summary>
    /// Body of a Gemini text request. Thinking counts against maxOutputTokens, so there is room for it; the 3.x Flash models think at
    /// length by default and get the low level (Flash-Lite thinks the least by default). Google advises against another temperature.
    /// </summary>
    public static JsonObject GeminiBody(string model, string system, string user, int maxTokens)
    {
        var config = new JsonObject { ["maxOutputTokens"] = maxTokens + ThinkingRoom };
        if (model.StartsWith("gemini-3", StringComparison.OrdinalIgnoreCase) && !model.Contains("lite", StringComparison.OrdinalIgnoreCase))
            config["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
        return new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = system }) },
            ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray(new JsonObject { ["text"] = user }) }),
            ["generationConfig"] = config
        };
    }

    /// <summary>The answer of a Gemini response: all its text parts without the thoughts; null when there is none.</summary>
    internal static string? GeminiText(JsonNode? root)
    {
        var texts = (root?["candidates"]?[0]?["content"]?["parts"]?.AsArray() ?? [])
            .Where(p => p?["thought"]?.GetValue<bool>() != true).Select(p => p?["text"]?.GetValue<string>()).OfType<string>().ToList();
        return texts.Count == 0 ? null : string.Concat(texts);
    }

    /// <summary>The answer of an Anthropic response; blocks with the model's thinking can come before it.</summary>
    static string? AnthropicText(JsonNode? root)
    {
        var texts = (root?["content"]?.AsArray() ?? [])
            .Where(b => b?["type"]?.GetValue<string>() == "text").Select(b => b?["text"]?.GetValue<string>()).OfType<string>().ToList();
        return texts.Count == 0 ? null : string.Concat(texts);
    }

    async Task<string?> AskCoreAsync(string model, string system, string user, int maxTokens, CancellationToken ct)
    {
        HttpRequestMessage req;
        switch (ep.Provider)
        {
            case ApiProvider.Anthropic:
                req = new HttpRequestMessage(HttpMethod.Post, ep.Url("v1/messages"))
                {
                    Content = JsonContent.Create(AnthropicBody(model, system, user, maxTokens))
                };
                req.Headers.Add("x-api-key", ep.Key);
                req.Headers.Add("anthropic-version", "2023-06-01");
                break;
            case ApiProvider.Gemini:
                req = new HttpRequestMessage(HttpMethod.Post, ep.Url($"models/{model}:generateContent"))
                {
                    Content = JsonContent.Create(GeminiBody(model, system, user, maxTokens))
                };
                req.Headers.Add("x-goog-api-key", ep.Key);
                break;
            case ApiProvider.OpenAi or ApiProvider.Groq or ApiProvider.Custom:
                req = new HttpRequestMessage(HttpMethod.Post, ep.Url("chat/completions")) { Content = JsonContent.Create(ChatBody(model, system, user, maxTokens)) };
                ep.AddOpenAiAuth(req);
                break;
            default: throw new NotSupportedException($"{ep.Provider} does not offer text generation.");
        }

        var body = await ApiTranscriber.SendAsync(client, req, ep, "Text API", ct);
        var root = JsonNode.Parse(body);
        var text = ep.Provider switch
        {
            ApiProvider.Anthropic => AnthropicText(root),
            ApiProvider.Gemini => GeminiText(root),
            _ => root?["choices"]?[0]?["message"]?["content"]?.GetValue<string>()
        };
        return text?.Trim() ?? throw new InvalidOperationException("Text API returned no text.");
    }
}

/// <summary>
/// Decides whether a failed online backend may be replaced by the local model. With an "ask" callback the user is asked once
/// per kind of task and per run (the answer is remembered); without one the local model is always used.
/// </summary>
public sealed class FallbackPolicy(Func<string, string, Task<bool>>? ask = null)
{
    readonly Dictionary<string, bool> decided = [];
    readonly SemaphoreSlim gate = new(1, 1);

    /// <param name="task">"transcription" or "text"</param>
    public async Task<bool> AllowAsync(string task, string error)
    {
        if (ask == null) return true;
        await gate.WaitAsync();
        try
        {
            if (decided.TryGetValue(task, out var known)) return known;
            var yes = await ask(task, error);
            decided[task] = yes;
            Log.Info($"Fallback to the local model for {task}: {(yes ? "allowed" : "declined")} by the user");
            return yes;
        }
        finally { gate.Release(); }
    }
}

/// <summary>Uses the primary transcriber; if it fails, reports a warning and uses the fallback (local Whisper).</summary>
/// <param name="onFallback">Told why the online service could not be used, before the local model takes over.</param>
public sealed class FallbackTranscriber(ITranscriber primary, ITranscriber fallback, Action<string> warn, FallbackPolicy? policy = null, Action<Exception>? onFallback = null) : ITranscriber
{
    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        // Each backend gets its own copy: a backend may close the stream it is given (it did, for OpenAI-style uploads),
        // and the fallback must still be able to read the audio.
        var bytes = await ApiTranscriber.ReadAllAsync(wav, ct);
        try { return await primary.TranscribeAsync(new MemoryStream(bytes), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }   // a timeout of the online request is a failure like any other
        catch (Exception ex)
        {
            Log.Error("API transcription failed", ex);
            if (policy != null && !await policy.AllowAsync("transcription", ex.Message))
                throw new InvalidOperationException("API transcription failed (" + ex.Message + "). The local model was not used (declined or switched off in the settings); the recording stays queued, use Retry.", ex);
            warn("API transcription failed (" + ex.Message + "). Used local Whisper instead.");
            onFallback?.Invoke(ex);
            return await fallback.TranscribeAsync(new MemoryStream(bytes), ct);
        }
    }
}

/// <summary>Reports which backend made a transcript, after it did.</summary>
public sealed class TrackedTranscriber(ITranscriber inner, TranscriptSource source, Action<TranscriptSource> used) : ITranscriber
{
    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        var text = await inner.TranscribeAsync(wav, ct);
        used(source);
        return text;
    }
}

/// <summary>Reports what wrote a title, after it did; null for the plain title made without a model.</summary>
public sealed class TrackedTitles(ITitleGenerator inner, Func<TranscriptSource?> source, Action<TranscriptSource?> used) : IAsyncTitleGenerator
{
    public string Generate(string transcript) => GenerateAsync(transcript).GetAwaiter().GetResult();

    public async Task<string> GenerateAsync(string transcript, CancellationToken ct = default)
    {
        var title = inner is IAsyncTitleGenerator a ? await a.GenerateAsync(transcript, ct) : inner.Generate(transcript);
        used(source());
        return title;
    }
}

/// <summary>Uses the primary text backend (API); on failure reports a warning and uses the local title/correction instead.</summary>
public sealed class FallbackText(IAsyncTitleGenerator primaryTitles, ITranscriptCorrector primaryCorrector,
    ITitleGenerator fallbackTitles, ITranscriptCorrector? fallbackCorrector, Action<string> warn, FallbackPolicy? policy = null) : IAsyncTitleGenerator, ITranscriptCorrector
{
    public string Generate(string transcript) => GenerateAsync(transcript).GetAwaiter().GetResult();

    public async Task<string> GenerateAsync(string transcript, CancellationToken ct = default)
    {
        try { return await primaryTitles.GenerateAsync(transcript, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }   // a timeout of the online request is a failure like any other
        catch (Exception ex)
        {
            Log.Error("API title failed", ex);
            if (policy != null && !await policy.AllowAsync("text", ex.Message))
                throw new InvalidOperationException("API title failed (" + ex.Message + "). The local model was not used (declined or switched off in the settings); the recording stays queued, use Retry.", ex);
            warn("API title failed (" + ex.Message + "). Used the local title instead.");
            return fallbackTitles is IAsyncTitleGenerator a ? await a.GenerateAsync(transcript, ct) : fallbackTitles.Generate(transcript);
        }
    }

    public async Task<string> CorrectAsync(string transcript, CancellationToken ct = default)
    {
        try { return await primaryCorrector.CorrectAsync(transcript, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }   // a timeout of the online request is a failure like any other
        catch (Exception ex)
        {
            Log.Error("API correction failed", ex);
            if (policy != null && !await policy.AllowAsync("text", ex.Message))
                throw new InvalidOperationException("API correction failed (" + ex.Message + "). The local model was not used (declined or switched off in the settings); the recording stays queued, use Retry.", ex);
            warn("API correction failed (" + ex.Message + "). Used the local correction instead.");
            return fallbackCorrector != null ? await fallbackCorrector.CorrectAsync(transcript, ct) : transcript;
        }
    }
}
