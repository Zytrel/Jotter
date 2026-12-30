using Jotter.Core;

namespace Jotter.Local;

/// <summary>A local model file that Jotter can download: one of the speech models or the title/correction model.</summary>
public sealed record LocalModel(string Id, string FileName, string Url, ProgressKind Kind);

/// <summary>Lists, deletes and re-downloads the local model files (the explicit buttons in the settings).</summary>
public static class ModelManager
{
    public const string LlmId = "llm";

    /// <summary>All models Jotter knows, speech models first.</summary>
    public static IReadOnlyList<LocalModel> Catalog { get; } =
        WhisperModels.All
            .Select(m => new LocalModel(m.Id, WhisperTranscriber.FileName(m.Type), WhisperTranscriber.UrlOf(m.Type), ProgressKind.DownloadingWhisper))
            .Append(new LocalModel(LlmId, LocalLlm.ModelFile, LocalLlm.ModelUrl, ProgressKind.DownloadingLlm))
            .ToList();

    public static string PathOf(string modelsDir, LocalModel m) => Path.Combine(modelsDir, m.FileName);

    /// <summary>The models whose file exists in the models folder (partial downloads do not count).</summary>
    public static IReadOnlyList<LocalModel> Downloaded(string modelsDir) =>
        Catalog.Where(m => File.Exists(PathOf(modelsDir, m))).ToList();

    public static long SizeOf(string modelsDir, LocalModel m)
    {
        var p = PathOf(modelsDir, m);
        return File.Exists(p) ? new FileInfo(p).Length : 0;
    }

    /// <summary>Deletes the model file with its ETag and leftover partial download. Throws if the file is locked.</summary>
    public static void Delete(string modelsDir, LocalModel m)
    {
        var p = PathOf(modelsDir, m);
        var mb = SizeOf(modelsDir, m) / 1_000_000;
        File.Delete(p);
        foreach (var extra in new[] { p + ".etag", p + ".part" })
            if (File.Exists(extra)) File.Delete(extra);
        Log.Info($"Deleted model {m.FileName} ({mb} MB) by user request");
    }

    /// <summary>
    /// Downloads the model again. The old file stays in place until the new one is complete (the download goes to a .part file
    /// first); the remembered ETag is dropped so the next update check learns the new baseline.
    /// </summary>
    public static async Task RedownloadAsync(string modelsDir, LocalModel m, Action<ProgressInfo>? report, CancellationToken ct)
    {
        Directory.CreateDirectory(modelsDir);
        var p = PathOf(modelsDir, m);
        Log.Info($"Re-downloading model {m.FileName} by user request");
        await ModelDownloader.EnsureAsync(m.Url, p, m.Kind, report, ct, replace: true);
        if (File.Exists(p + ".etag")) File.Delete(p + ".etag");
    }

    /// <summary>
    /// The models Jotter works with under the given settings, whether or not one is loaded right now: the speech model, the
    /// smaller one "Automatic" falls back to on the CPU, and the title model. With an online service the local speech model only
    /// counts while it may stand in for it (fallback mode not "never").
    /// </summary>
    /// <param name="whisperModelId">The planned speech model.</param>
    /// <param name="cpuModelId">The planned reserve for CPU runs, or null.</param>
    public static ISet<string> Used(string whisperModelId, string? cpuModelId, bool useLlm, bool apiTranscribe, string fallbackMode)
    {
        var mayStandIn = fallbackMode != "never";
        var set = new HashSet<string>();
        if (!apiTranscribe || mayStandIn)
        {
            set.Add(whisperModelId);
            if (cpuModelId != null) set.Add(cpuModelId);
        }
        if (useLlm) set.Add(LlmId);   // also with titles from an online service: it makes them again at the next opening
        return set;
    }
}
