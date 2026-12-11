using System.Text.Json.Nodes;

namespace Jotter.Core;

/// <summary>A model offered in the settings, with a short explanation (empty for models only known from the provider's list).</summary>
public sealed record ModelChoice(string Id, string En = "", string De = "")
{
    public override string ToString() => Id;
}

/// <summary>
/// The models Jotter explains in the settings, and the lookup of what a provider currently offers. The built-in list is a
/// snapshot (December 2026); the live list from the provider and free typing cover everything newer.
/// </summary>
public static class ModelCatalog
{
    public static IReadOnlyList<ModelChoice> Known(ApiProvider provider, bool transcription) => (provider, transcription) switch
    {
        (ApiProvider.OpenAi, true) =>
        [
            new("gpt-transcribe", "current model, detects the language itself", "aktuelles Modell, erkennt die Sprache selbst"),
            new("whisper-1", "classic Whisper, OpenAI ends it on 2027-02-26", "klassisches Whisper, OpenAI stellt es am 26.02.2027 ein"),
        ],
        (ApiProvider.OpenAi, false) =>
        [
            new("gpt-6-luna", "small and cheap, successor of gpt-4o-mini", "klein und günstig, Nachfolger von gpt-4o-mini"),
            new("gpt-4o-mini", "OpenAI ends it on 2027-01-14", "OpenAI stellt es am 14.01.2027 ein"),
            new("gpt-4.1-mini", "a bit stronger, OpenAI ends it on 2027-01-14", "etwas stärker, OpenAI stellt es am 14.01.2027 ein"),
        ],
        (ApiProvider.Groq, true) =>
        [
            new("whisper-large-v3-turbo", "very fast and cheap", "sehr schnell und günstig"),
            new("whisper-large-v3", "a bit more accurate, slower", "etwas genauer, langsamer"),
        ],
        (ApiProvider.Groq, false) =>
        [
            new("qwen/qwen3.8-27b", "good for titles and corrections", "gut für Titel und Korrekturen"),
            new("openai/gpt-oss-20b", "reasoning model, may fail on short answers", "denkt erst nach, kann bei kurzen Antworten scheitern"),
            new("openai/gpt-oss-120b", "larger reasoning model, slower", "größeres Modell mit Nachdenken, langsamer"),
        ],
        (ApiProvider.Gemini, _) =>
        [
            new("gemini-3.5-flash-lite", "fast and cheap", "schnell und günstig"),
            new("gemini-3.8-flash", "stronger, more expensive", "stärker, teurer"),
        ],
        (ApiProvider.Deepgram, true) =>
        [
            new("nova-3", "best accuracy", "höchste Genauigkeit"),
            new("nova-2", "older, for languages nova-3 lacks", "älter, für Sprachen, die nova-3 nicht kann"),
        ],
        (ApiProvider.AssemblyAi, true) =>
        [
            new("assemblyai-stt-3-7", "current main model", "aktuelles Hauptmodell"),
            new("universal-2", "older, more languages", "älter, mehr Sprachen"),
        ],
        (ApiProvider.Anthropic, false) =>
        [
            new("claude-haiku-5-5", "fastest and cheapest", "am schnellsten und günstigsten"),
            new("claude-sonnet-5-5", "stronger, more expensive", "stärker, teurer"),
            new("claude-opus-5-5", "strongest, most expensive", "am stärksten, am teuersten"),
        ],
        _ => []
    };

    /// <summary>Deepgram and AssemblyAI have no model list that fits; their models come from <see cref="Known"/> only.</summary>
    public static bool CanList(ApiProvider provider) => provider is not (ApiProvider.Deepgram or ApiProvider.AssemblyAi);

    /// <summary>Asks the provider which models this key can use for the task. Only the key is sent.</summary>
    public static async Task<IReadOnlyList<string>> ListAsync(ApiEndpoint ep, bool transcription, HttpClient? http = null, CancellationToken ct = default)
    {
        if (!CanList(ep.Provider)) return [];
        using var own = http == null ? ApiHttp.Create(TimeSpan.FromSeconds(15)) : null;
        var path = ep.Provider == ApiProvider.Anthropic ? "v1/models" : "models";
        var req = new HttpRequestMessage(HttpMethod.Get, ep.Url(path));
        switch (ep.Provider)
        {
            case ApiProvider.Anthropic:
                req.Headers.Add("x-api-key", ep.Key);
                req.Headers.Add("anthropic-version", "2023-06-01");
                break;
            case ApiProvider.Gemini:
                req.Headers.Add("x-goog-api-key", ep.Key);
                break;
            default:
                ep.AddOpenAiAuth(req);
                break;
        }
        var root = JsonNode.Parse(await ApiTranscriber.SendAsync(http ?? own!, req, ep, "Model list", ct));

        var ids = ep.Provider == ApiProvider.Gemini
            ? (root?["models"]?.AsArray() ?? [])
                .Where(m => m?["supportedGenerationMethods"]?.AsArray().Any(g => g?.GetValue<string>() == "generateContent") == true)
                .Select(m => m?["name"]?.GetValue<string>()?.Replace("models/", ""))
            : (root?["data"]?.AsArray() ?? []).Select(m => m?["id"]?.GetValue<string>());

        return ids.OfType<string>().Where(id => Fits(ep.Provider, id, transcription)).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    static bool Fits(ApiProvider provider, string id, bool transcription)
    {
        var m = id.ToLowerInvariant();
        return provider switch
        {
            ApiProvider.Custom => true,   // the names on an own server say nothing reliable
            ApiProvider.Gemini => m.StartsWith("gemini") && !new[] { "image", "tts", "embed", "live" }.Any(m.Contains),
            _ when transcription => (m.Contains("whisper") || m.Contains("transcribe")) && !new[] { "diarize", "live", "realtime" }.Any(m.Contains),
            _ => ApiTextClient.IsChatModel(id)
        };
    }
}
