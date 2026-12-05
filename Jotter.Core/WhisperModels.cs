using Whisper.net.Ggml;

namespace Jotter.Core;

public sealed record WhisperModelInfo(string Id, GgmlType Type, int SizeMb);

public static class WhisperModels
{
    public static readonly IReadOnlyList<WhisperModelInfo> All =
    [
        new("tiny", GgmlType.Tiny, 75),
        new("base", GgmlType.Base, 142),
        new("small", GgmlType.Small, 466),
        new("medium", GgmlType.Medium, 1500),
        new("large-v3-turbo", GgmlType.LargeV3Turbo, 1620),
    ];

    public static WhisperModelInfo Get(string id) => All.FirstOrDefault(m => m.Id == id) ?? All.First(m => m.Id == "small");

    /// <summary>
    /// Model that fits the video memory of the graphics card with room to spare (older cards, e.g. 4 GB, hang or crash with
    /// the big models). Unknown video memory (no card, or not detectable) gets "small", which also runs well on a CPU.
    /// </summary>
    public static string Recommend(long? vramMb) => vramMb switch
    {
        null => "small",
        < 3000 => "base",
        < 5000 => "small",
        < 8000 => "medium",
        _ => "large-v3-turbo"
    };
}
