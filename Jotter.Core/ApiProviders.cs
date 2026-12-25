namespace Jotter.Core;

public enum ApiProvider { OpenAi, Groq, Gemini, Deepgram, AssemblyAi, Anthropic, Custom }

/// <summary>Static facts about a provider: what it can do and its defaults (user can override endpoint and models).</summary>
public sealed record ProviderInfo(ApiProvider Provider, string Id, string Name, bool Transcribes, bool Texts, string DefaultUrl, string TranscribeModel, string TextModel);

public static class ApiProviders
{
    /// <summary>In the order in which every list of the settings shows them: the ones with a free tier first, the own server last.</summary>
    public static readonly IReadOnlyList<ProviderInfo> All =
    [
        new(ApiProvider.Groq, "groq", "Groq", true, true, "https://api.groq.com/openai/v1", "whisper-large-v3-turbo", "qwen/qwen3.8-27b"),
        new(ApiProvider.Gemini, "gemini", "Google Gemini", true, true, "https://generativelanguage.googleapis.com/v1beta", "gemini-3.5-flash-lite", "gemini-3.5-flash-lite"),
        new(ApiProvider.OpenAi, "openai", "OpenAI", true, true, "https://api.openai.com/v1", "gpt-transcribe", "gpt-6-luna"),
        new(ApiProvider.Anthropic, "anthropic", "Anthropic", false, true, "https://api.anthropic.com", "", "claude-haiku-5-5"),
        new(ApiProvider.AssemblyAi, "assemblyai", "AssemblyAI", true, false, "https://api.assemblyai.com/v2", "", ""),
        new(ApiProvider.Deepgram, "deepgram", "Deepgram", true, false, "https://api.deepgram.com/v1", "nova-3", ""),
        new(ApiProvider.Custom, "custom", "OpenAI-compatible (custom)", true, true, "http://localhost:1234/v1", "whisper-1", "local-model"),
    ];

    /// <summary>An id that is not known means OpenAI, whatever the order of <see cref="All"/> is: old settings must not change their provider.</summary>
    public static ProviderInfo Get(string id) => All.FirstOrDefault(p => p.Id == id) ?? Get(ApiProvider.OpenAi);
    public static ProviderInfo Get(ApiProvider p) => All.First(x => x.Provider == p);
}
