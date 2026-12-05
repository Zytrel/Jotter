using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jotter.Core;

public enum ApiStyle { OpenAi, Anthropic }

/// <summary>Connection data for one API backend. The key is only kept in memory; it is never logged.</summary>
public sealed record ApiEndpoint(ApiStyle Style, string BaseUrl, string Key, string Model)
{
    /// <summary>Plain http is only allowed for local servers (LM Studio, Ollama, ...); everything else must use https.</summary>
    public Uri RequireSafeUri()
    {
        if (!Uri.TryCreate(BaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var u)) throw new InvalidOperationException("Invalid API endpoint URL.");
        if (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback)) return u;
        throw new InvalidOperationException("The API endpoint must use https (http is only allowed for localhost).");
    }
}

/// <summary>Speech-to-text through an OpenAI-compatible /audio/transcriptions endpoint. Sends the audio to the provider.</summary>
public sealed class ApiTranscriber(ApiEndpoint endpoint, string language = "auto", HttpClient? http = null, Action<ProgressInfo>? report = null) : ITranscriber
{
    readonly HttpClient client = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };

    public async Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default)
    {
        var baseUri = endpoint.RequireSafeUri();
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
        using var form = new MultipartFormDataContent();
        var file = new StreamContent(wav16kMono);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "audio.wav");
        form.Add(new StringContent(endpoint.Model), "model");
        form.Add(new StringContent("json"), "response_format");
        if (language != "auto") form.Add(new StringContent(language), "language");

        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "audio/transcriptions")) { Content = form };
        if (endpoint.Key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Key);
        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"Transcription API returned {(int)resp.StatusCode}: {Trim(body, endpoint.Key)}");
        var text = JsonNode.Parse(body)?["text"]?.GetValue<string>();
        return text?.Trim() ?? throw new InvalidOperationException("Transcription API returned no text.");
    }

    /// <summary>Shortens a provider error body for messages/logs and blanks out the key in case the provider echoes it.</summary>
    internal static string Trim(string s, string key = "")
    {
        if (key.Length > 0) s = s.Replace(key, "***");
        return s.Length > 300 ? s[..300] : s;
    }
}

/// <summary>Chat/messages API for titles and corrections: OpenAI-compatible (/chat/completions) or Anthropic (/v1/messages).</summary>
public sealed class ApiTextClient(ApiEndpoint endpoint, HttpClient? http = null)
{
    readonly HttpClient client = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(2) };

    /// <summary>Throws on any failure so that the caller can fall back to the local model.</summary>
    public async Task<string?> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        var baseUri = endpoint.RequireSafeUri();
        HttpRequestMessage req;
        if (endpoint.Style == ApiStyle.Anthropic)
        {
            req = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "v1/messages"))
            {
                Content = JsonContent.Create(new JsonObject
                {
                    ["model"] = endpoint.Model, ["max_tokens"] = maxTokens, ["temperature"] = 0.2, ["system"] = system,
                    ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = user })
                })
            };
            req.Headers.Add("x-api-key", endpoint.Key);
            req.Headers.Add("anthropic-version", "2023-06-01");
        }
        else
        {
            req = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "chat/completions"))
            {
                Content = JsonContent.Create(new JsonObject
                {
                    ["model"] = endpoint.Model, ["max_tokens"] = maxTokens, ["temperature"] = 0.2,
                    ["messages"] = new JsonArray(
                        new JsonObject { ["role"] = "system", ["content"] = system },
                        new JsonObject { ["role"] = "user", ["content"] = user })
                })
            };
            if (endpoint.Key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.Key);
        }

        using (req)
        {
            using var resp = await client.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"Text API returned {(int)resp.StatusCode}: {ApiTranscriber.Trim(body, endpoint.Key)}");
            var root = JsonNode.Parse(body);
            var text = endpoint.Style == ApiStyle.Anthropic
                ? root?["content"]?[0]?["text"]?.GetValue<string>()
                : root?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
            return text?.Trim() ?? throw new InvalidOperationException("Text API returned no text.");
        }
    }
}

/// <summary>Uses the primary transcriber; if it fails, reports a warning and uses the fallback (local Whisper).</summary>
public sealed class FallbackTranscriber(ITranscriber primary, ITranscriber fallback, Action<string> warn) : ITranscriber
{
    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        var start = wav.CanSeek ? wav.Position : 0;
        try { return await primary.TranscribeAsync(wav, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error("API transcription failed, using local Whisper", ex);
            warn("API transcription failed (" + ex.Message + "). Used local Whisper instead.");
            if (wav.CanSeek) wav.Position = start;
            return await fallback.TranscribeAsync(wav, ct);
        }
    }
}

/// <summary>Uses the primary text backend (API); on failure reports a warning and uses the local title/correction instead.</summary>
public sealed class FallbackText(IAsyncTitleGenerator primaryTitles, ITranscriptCorrector primaryCorrector,
    ITitleGenerator fallbackTitles, ITranscriptCorrector? fallbackCorrector, Action<string> warn) : IAsyncTitleGenerator, ITranscriptCorrector
{
    public string Generate(string transcript) => GenerateAsync(transcript).GetAwaiter().GetResult();

    public async Task<string> GenerateAsync(string transcript, CancellationToken ct = default)
    {
        try { return await primaryTitles.GenerateAsync(transcript, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error("API title failed, using local title", ex);
            warn("API title failed (" + ex.Message + "). Used the local title instead.");
            return fallbackTitles is IAsyncTitleGenerator a ? await a.GenerateAsync(transcript, ct) : fallbackTitles.Generate(transcript);
        }
    }

    public async Task<string> CorrectAsync(string transcript, CancellationToken ct = default)
    {
        try { return await primaryCorrector.CorrectAsync(transcript, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Error("API correction failed, using local correction", ex);
            warn("API correction failed (" + ex.Message + "). Used the local correction instead.");
            return fallbackCorrector != null ? await fallbackCorrector.CorrectAsync(transcript, ct) : transcript;
        }
    }
}
