using System.Globalization;

namespace Jotter.Core;

/// <summary>How the info window writes the properties of a recording. android/core NoteInfo does the same.</summary>
public static class NoteInfo
{
    /// <summary>"M4A (AAC)"; only the container when the codec is unknown or has the same name ("MP3").</summary>
    public static string FormatName(string extension, string? codec)
    {
        var container = extension.TrimStart('.').ToUpperInvariant();
        return codec == null || codec.Equals(container, StringComparison.OrdinalIgnoreCase) ? container : $"{container} ({codec})";
    }

    /// <summary>"512 B", "48 KB" or "1.2 MB" (1 KB = 1024 bytes).</summary>
    public static string Size(long bytes, CultureInfo culture)
    {
        if (bytes < 1024) return $"{bytes} B";
        var kb = bytes / 1024.0;
        return kb < 1023.5
            ? Math.Round(kb, MidpointRounding.AwayFromZero).ToString("0", culture) + " KB"
            : Math.Round(kb / 1024, 1, MidpointRounding.AwayFromZero).ToString("0.#", culture) + " MB";
    }

    /// <summary>The average over the whole file, for when the stream does not name its bitrate; null without a length.</summary>
    public static long? AverageBitrate(long bytes, long durationMs) => bytes > 0 && durationMs > 0 ? bytes * 8000 / durationMs : null;

    public static string Bitrate(long bitsPerSecond) => (bitsPerSecond + 500) / 1000 + " kbit/s";

    public static string SampleRate(int hertz, CultureInfo culture) => (hertz / 1000.0).ToString("0.###", culture) + " kHz";

    public static string Channels(int count) => count switch { 1 => "Mono", 2 => "Stereo", _ => count.ToString(CultureInfo.InvariantCulture) };
}
