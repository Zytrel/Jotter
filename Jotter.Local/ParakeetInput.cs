using System.Text.RegularExpressions;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>What Parakeet needs done around it that Whisper does by itself.</summary>
public static class ParakeetInput
{
    /// <summary>The longest piece in seconds. Memory grows with the length of what is heard in one go, and the text only comes at its end.</summary>
    public const int MaxSeconds = 30;
    const int SearchSeconds = 10;
    /// <summary>Recordings shorter than this get silence around them: Parakeet easily takes a few words for another language.</summary>
    const double ShortSeconds = 5, PadSeconds = 0.5;

    /// <summary>The recording in the pieces it is heard in, cut in pauses.</summary>
    public static IReadOnlyList<byte[]> Pieces(byte[] wav16kMono)
    {
        if (WhisperTranscriber.Seconds(wav16kMono.Length) < ShortSeconds) return [LongAudio.Pad(wav16kMono, PadSeconds)];
        return LongAudio.Split(wav16kMono, MaxSeconds, SearchSeconds) ?? [wav16kMono];
    }

    /// <summary>Where the first piece begins in the recording, in milliseconds: before it, when there is silence around it.</summary>
    public static int StartMs(byte[] wav16kMono) => WhisperTranscriber.Seconds(wav16kMono.Length) < ShortSeconds ? -(int)(PadSeconds * 1000) : 0;

    // Common German words that are no English ones.
    static readonly Regex German = new(@"\b(und|ich|nicht|ist|der|das|ein|eine|einen|mit|auf|für|noch|auch)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The text of one piece with its unsure words marked. Parakeet marks the start of a word with "▁" and does not say which language it heard.</summary>
    /// <param name="language">The language of the settings, or "auto".</param>
    public static string Render(IEnumerable<(string Text, float Probability)> tokens, string language)
    {
        var list = tokens.Select(t => (t.Text.Replace('▁', ' '), t.Text.Any(char.IsLetterOrDigit) ? t.Probability : 1)).ToList();   // a doubtful comma is no doubtful word
        if (language == "auto" && German.IsMatch(string.Concat(list.Select(t => t.Item1)))) language = "de";
        return UnclearMarker.Render(list, language).Trim();
    }
}
