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
    readonly Action<ProgressInfo>? report;
    WhisperFactory? factory;

    // Same files as Whisper.net's own downloader, but with progress reporting.
    const string ModelUrlBase = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    /// <param name="language">Whisper language code such as "de" or "en", or "auto" for detection.</param>
    public WhisperTranscriber(string modelDir, string language = "auto", GgmlType type = GgmlType.LargeV3Turbo, Action<ProgressInfo>? report = null)
    {
        this.report = report;
        this.language = language;
        this.type = type;
        Directory.CreateDirectory(modelDir);
        modelPath = Path.Combine(modelDir, $"ggml-{type}.bin");
    }

    async Task EnsureAsync(CancellationToken ct)
    {
        if (factory != null) return;
        await ModelDownloader.EnsureAsync(ModelUrlBase + "ggml-large-v3-turbo.bin".Replace("large-v3-turbo", Slug(type)), modelPath, ProgressKind.DownloadingWhisper, report, ct);
        report?.Invoke(new ProgressInfo(ProgressKind.LoadingModel));
        Log.Info($"Loading Whisper model {modelPath}");
        factory = WhisperFactory.FromPath(modelPath);
        Log.Info("Whisper model loaded");
    }

    static string Slug(GgmlType t) => t switch
    {
        GgmlType.LargeV3Turbo => "large-v3-turbo",
        GgmlType.LargeV3 => "large-v3",
        GgmlType.Medium => "medium",
        GgmlType.Small => "small",
        GgmlType.Base => "base",
        GgmlType.Tiny => "tiny",
        _ => throw new NotSupportedException($"Model {t} is not supported")
    };

    public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
    {
        await EnsureAsync(ct);
        report?.Invoke(new ProgressInfo(ProgressKind.Transcribing));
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
