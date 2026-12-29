using System.Text.RegularExpressions;

namespace Jotter.Local;

/// <summary>
/// The local speech models. The names are part of the file names in the models folder (see <see cref="WhisperTranscriber.FileName"/>)
/// and of the talk with the helper process: do not rename them.
/// </summary>
public enum SpeechModel { Tiny, Base, Small, Medium, LargeV3, LargeV3Turbo, ParakeetV3 }

public sealed record WhisperModelInfo(string Id, SpeechModel Type, int SizeMb);

public static class WhisperModels
{
    public static readonly IReadOnlyList<WhisperModelInfo> All =
    [
        new("tiny", SpeechModel.Tiny, 75),
        new("base", SpeechModel.Base, 142),
        new("small", SpeechModel.Small, 466),
        new("medium", SpeechModel.Medium, 1500),
        new("large-v3-turbo", SpeechModel.LargeV3Turbo, 1620),
        new("large-v3", SpeechModel.LargeV3, 3100),        // only by choice, too
        new("parakeet-v3", SpeechModel.ParakeetV3, 670),   // only by choice: "Automatic" never takes it
    ];

    public static WhisperModelInfo Get(string id) => All.FirstOrDefault(m => m.Id == id) ?? All.First(m => m.Id == "small");

    /// <summary>
    /// Video memory in MB to load a model and run it, with some room to spare. Measured: turbo 2.1 to 2.3 GB, small 1 GB; Large v3 takes
    /// 3.8 GB by whisper.cpp's own count (3.1 GB for the model, 0.7 GB to run it).
    /// </summary>
    public static long NeededMb(SpeechModel t) => WhisperTranscriber.MinBytes(t) / 1_000_000 + (t == SpeechModel.LargeV3 ? 1100 : 800);

    /// <summary>What Windows itself and its programs hold of a card at the least.</summary>
    const long SystemMb = 500;

    /// <summary>False when the model cannot fit on a card of that size, however little else is going on there. Unknown size: true.</summary>
    public static bool Fits(SpeechModel t, long? vramMb) => vramMb is not { } mb || mb <= 0 || mb >= NeededMb(t) + SystemMb;

    /// <summary>False when a card of that size cannot hold the speech model and the text model (about 1.9 GB) at the same time.</summary>
    public static bool FitsWithTextModel(string modelId, long? vramMb) => !(vramMb < (modelId == "large-v3" ? 8000 : 6000));

    /// <summary>
    /// Maxwell cards with at least 4 GB from the GTX 970 up (GTX 970, 980, 980 Ti, Titan X). Measured on a GTX 970 4 GB:
    /// large-v3-turbo runs stably on it, about 40 times faster than "small" on a 4-core CPU. Mobile and smaller chips are not included.
    /// </summary>
    static bool RunsTurbo(string? gpuName, long? vramMb) =>
        vramMb >= 4000 && gpuName != null && Regex.IsMatch(gpuName, @"\bGTX\s*(970|980(\s*Ti)?|TITAN\s*X)\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// The model "Automatic" uses on the graphics card: one that fits its video memory with room to spare. No card, an unknown one
    /// or one of another maker (only NVIDIA was measured) gets "small", which also runs well on a CPU.
    /// </summary>
    public static string Recommend(string? gpuName, long? vramMb)
    {
        if (gpuName != null && !gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "small";
        if (RunsTurbo(gpuName, vramMb)) return "large-v3-turbo";
        return vramMb switch
        {
            null => "small",
            < 3000 => "base",
            < 5000 => "small",
            < 8000 => "medium",
            _ => "large-v3-turbo"
        };
    }

    /// <summary>What "Automatic" uses when it has to run on the CPU: nothing bigger than "small" (turbo takes 5 to 8 minutes per minute there).</summary>
    public static string ForCpu(string modelId) => modelId is "medium" or "large-v3-turbo" or "large-v3" ? "small" : modelId;

    /// <summary>
    /// True for cards where the GPU path is not worth it: less than 6 GB video memory or an old architecture
    /// (Maxwell and older, e.g. GTX 9xx/7xx/6xx; recent GPU builds are slow or unstable there), except the measured
    /// <see cref="RunsTurbo"/> cards. Unknown card: false (try it, with the watchdog).
    /// </summary>
    public static bool PreferCpu(string? gpuName, long? vramMb)
    {
        if (RunsTurbo(gpuName, vramMb)) return false;
        if (vramMb is < 6000) return true;
        // Graphics built into the processor can report a lot of (shared) memory but is no faster than the CPU.
        if (gpuName != null && Regex.IsMatch(gpuName, @"\bIntel\b.*\b(U?HD|Iris)\b|\bRadeon(\(TM\))?( Vega( \d+)?)? Graphics\b", RegexOptions.IgnoreCase)) return true;
        return gpuName != null && Regex.IsMatch(gpuName, @"\b(GTX\s*)?(9[0-9]{2}|7[0-9]{2}|6[0-9]{2})(\s*Ti)?\b|GTX\s*TITAN\s*X\b", RegexOptions.IgnoreCase);
    }
}
