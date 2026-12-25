using Jotter.Core;

namespace Jotter.Desktop;

/// <summary>One provider in the window "How to get API keys".</summary>
/// <param name="Free">The provider has a free tier, so its label is highlighted.</param>
/// <param name="Url">The page that creates the key.</param>
/// <param name="Shown">The address as the window shows it.</param>
public sealed record ApiKeyHelpEntry(string Id, string Name, string Label, bool Free, string Text, string Url, string Shown);

/// <summary>Where to get a key for each online provider. The pages were checked in December 2026.</summary>
public static class ApiKeyHelp
{
    static readonly Dictionary<ApiProvider, (string Label, string Url, string Shown)> Pages = new()
    {
        [ApiProvider.Groq] = ("KeyHelpFree", "https://console.groq.com/keys", "console.groq.com/keys"),
        [ApiProvider.Gemini] = ("KeyHelpFree", "https://aistudio.google.com/apikey", "aistudio.google.com/apikey"),
        [ApiProvider.OpenAi] = ("KeyHelpPaid", "https://platform.openai.com/api-keys", "platform.openai.com/api-keys"),
        [ApiProvider.Anthropic] = ("KeyHelpPaid", "https://platform.claude.com/keys/api-keys", "platform.claude.com/keys/api-keys"),
        [ApiProvider.AssemblyAi] = ("KeyHelpCredit", "https://www.assemblyai.com/dashboard/home", "www.assemblyai.com/dashboard"),
        [ApiProvider.Deepgram] = ("KeyHelpCredit", "https://console.deepgram.com/signup?jump=keys", "console.deepgram.com"),
    };

    /// <summary>All providers in the order of the settings; an own server has no page to get a key from.</summary>
    public static IReadOnlyList<ApiKeyHelpEntry> Entries => ApiProviders.All.Where(p => Pages.ContainsKey(p.Provider)).Select(p =>
    {
        var (label, url, shown) = Pages[p.Provider];
        return new ApiKeyHelpEntry(p.Id, p.Name, Strings.Get(label), label == "KeyHelpFree", Strings.Get("KeyHelp." + p.Id), url, shown);
    }).ToList();
}
