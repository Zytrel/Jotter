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

    /// <summary>Smaller than this (about 95% of the real size) means the file is incomplete, e.g. an interrupted download.</summary>
    static long MinBytes(GgmlType t) => t switch
    {
        GgmlType.LargeV3Turbo => 1_550_000_000, GgmlType.LargeV3 => 2_900_000_000, GgmlType.Medium => 1_400_000_000,
        GgmlType.Small => 440_000_000, GgmlType.Base => 130_000_000, GgmlType.Tiny => 70_000_000, _ => 0
    };

    Task DownloadAsync(CancellationToken ct) =>
        ModelDownloader.EnsureAsync(ModelUrlBase + $"ggml-{Slug(type)}.bin", modelPath, ProgressKind.DownloadingWhisper, report, ct, MinBytes(type));

    async Task EnsureAsync(CancellationToken ct)
    {
        if (factory != null) return;
        await DownloadAsync(ct);
        report?.Invoke(new ProgressInfo(ProgressKind.LoadingModel));

        // 1st try: model as is (GPU if available, Whisper.net falls back to its CPU runtime by itself).
        // 2nd try: forced CPU. 3rd: the file is probably damaged, so delete it, download it again and retry once.
        Exception? first = null;
        for (var round = 0; round < 2; round++)
        {
            if (round == 1)
            {
                Log.Error($"Whisper model could not be loaded ({SizeOf(modelPath)}), deleting it and downloading again", first);
                try { File.Delete(modelPath); } catch { }
                await DownloadAsync(ct);
                report?.Invoke(new ProgressInfo(ProgressKind.LoadingModel));
            }
            foreach (var useGpu in new[] { true, false })
            {
                try
                {
                    Log.Info($"Loading Whisper model {modelPath} ({SizeOf(modelPath)}, gpu={useGpu})");
                    factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseGpu = useGpu });
                    Log.Info(useGpu ? "Whisper model loaded" : "Whisper model loaded on the CPU (GPU was not usable)");
                    return;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    first ??= ex;
                    Log.Error($"Loading the Whisper model failed (gpu={useGpu})", ex);
                }
            }
        }
        throw new InvalidOperationException(
            $"The Whisper model could not be loaded ({SizeOf(modelPath)} at {modelPath}). Cause: {first?.Message}. " +
            "Details are in the log file; the Visual C++ runtime or a graphics driver problem can also cause this.", first);
    }

    static string SizeOf(string path) => File.Exists(path) ? $"{new FileInfo(path).Length / 1_000_000} MB" : "missing";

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
