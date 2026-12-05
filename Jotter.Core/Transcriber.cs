using System.Text.RegularExpressions;
using Whisper.net;
using Whisper.net.Ggml;

namespace Jotter.Core;

public interface ITranscriber { Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default); }

/// <summary>Local Whisper; uses the Nvidia GPU (CUDA) and falls back to the CPU automatically. The model is downloaded on first use.</summary>
public sealed class WhisperTranscriber : ITranscriber, IAsyncDisposable
{
    readonly string modelPath;
    readonly GgmlType type;
    readonly string language;
    WhisperFactory? factory;

    /// <param name="language">Whisper language code such as "de" or "en", or "auto" for detection.</param>
    public WhisperTranscriber(string modelDir, string language = "auto", GgmlType type = GgmlType.LargeV3Turbo)
    {
        this.language = language;
        this.type = type;
        Directory.CreateDirectory(modelDir);
        modelPath = Path.Combine(modelDir, $"ggml-{type}.bin");
    }

    async Task EnsureAsync(CancellationToken ct)
    {
        if (factory != null) return;
        if (!File.Exists(modelPath))
        {
            await using var s = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(type, cancellationToken: ct);
            await using var f = File.Create(modelPath);
            await s.CopyToAsync(f, ct);
        }
        factory = WhisperFactory.FromPath(modelPath);
    }

    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        await EnsureAsync(ct);
        await using var p = factory!.CreateBuilder().WithLanguage(language).Build();
        var parts = new List<string>();
        await foreach (var seg in p.ProcessAsync(wav, ct))
            parts.Add(seg.Tokens is { Length: > 0 } t
                ? UnclearMarker.Render(t.Select(x => (x.Text ?? "", x.Probability)))
                : seg.Text);
        var text = string.Join(' ', parts);
        text = Regex.Replace(text, @"\[[A-Z_ ]+\]|\([A-Za-z ]+\)", " "); // [BLANK_AUDIO], (Musik) ...
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    public ValueTask DisposeAsync() { factory?.Dispose(); return ValueTask.CompletedTask; }
}
