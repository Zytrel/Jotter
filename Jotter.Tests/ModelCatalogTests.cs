using System.Net;
using Jotter.Core;

namespace Jotter.Tests;

public class ModelCatalogTests
{
    sealed class Fake(string body, List<HttpRequestMessage> seen) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            seen.Add(r);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    static async Task<(IReadOnlyList<string> Ids, HttpRequestMessage Request)> List(ApiProvider provider, string url, string body, bool transcription)
    {
        var seen = new List<HttpRequestMessage>();
        var ids = await ModelCatalog.ListAsync(new ApiEndpoint(provider, url, "k", ""), transcription, new HttpClient(new Fake(body, seen)));
        return (ids, seen.Single());
    }

    [Theory]
    [InlineData(true, "whisper-large-v3")]
    [InlineData(false, "qwen/qwen3.8-27b")]
    public async Task OpenAiStyleListIsSplitByTask(bool transcription, string expected)
    {
        var (ids, request) = await List(ApiProvider.Groq, "https://api.groq.com/openai/v1",
            """{"data":[{"id":"whisper-large-v3"},{"id":"qwen/qwen3.8-27b"}]}""", transcription);
        Assert.Equal([expected], ids);
        Assert.Equal("https://api.groq.com/openai/v1/models", request.RequestUri!.ToString());
        Assert.Equal("k", request.Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task GeminiKeepsModelsThatGenerateContent()
    {
        var (ids, request) = await List(ApiProvider.Gemini, "https://generativelanguage.googleapis.com/v1beta",
            """{"models":[{"name":"models/gemini-3.8-flash","supportedGenerationMethods":["generateContent"]},{"name":"models/gemini-embedding-001","supportedGenerationMethods":["embedContent"]}]}""", false);
        Assert.Equal(["gemini-3.8-flash"], ids);
        Assert.Equal("k", request.Headers.GetValues("x-goog-api-key").Single());
    }

    [Fact]
    public async Task AnthropicListUsesItsHeaders()
    {
        var (ids, request) = await List(ApiProvider.Anthropic, "https://api.anthropic.com", """{"data":[{"id":"claude-haiku-5-5"}]}""", false);
        Assert.Equal(["claude-haiku-5-5"], ids);
        Assert.Equal("https://api.anthropic.com/v1/models", request.RequestUri!.ToString());
        Assert.Equal("k", request.Headers.GetValues("x-api-key").Single());
    }

    [Fact]
    public async Task ProvidersWithoutAListAreNotAsked() =>
        Assert.Empty(await ModelCatalog.ListAsync(new ApiEndpoint(ApiProvider.Deepgram, "https://api.deepgram.com/v1", "k", ""), true));

    [Fact]
    public void EveryDefaultModelIsExplained()
    {
        foreach (var p in ApiProviders.All.Where(p => p.Provider != ApiProvider.Custom))
        {
            if (p.TranscribeModel.Length > 0) Assert.Contains(ModelCatalog.Known(p.Provider, true), m => m.Id == p.TranscribeModel);
            if (p.TextModel.Length > 0) Assert.Contains(ModelCatalog.Known(p.Provider, false), m => m.Id == p.TextModel);
        }
    }
}
