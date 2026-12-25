namespace Jotter.Core;

/// <summary>
/// Sample rate and bitrate of recordings made on this computer: always AAC (.m4a), in stereo when the microphone
/// delivers it, as on Android. The lists hold what the
/// AAC encoder of Windows takes (44.1 and 48 kHz; 96, 128, 160 and 192 kbps).
/// </summary>
public static class RecordingFormat
{
    public static readonly int[] SampleRates = [44_100, 48_000];
    public static readonly int[] BitRates = [96_000, 128_000, 160_000, 192_000];

    /// <summary>Quick picks for both values. The same as on Android, except that Low has 32 kHz there, which the encoder of Windows does not take.</summary>
    public static readonly (string Id, int SampleRate, int BitRate)[] Levels = [("high", 48_000, 160_000), ("medium", 44_100, 128_000), ("low", 44_100, 96_000)];

    public const int DefaultSampleRate = 44_100, DefaultBitRate = 128_000;
    /// <summary>Both values were chosen by hand and match no level.</summary>
    public const string Custom = "custom";

    public static string LevelOf(int sampleRate, int bitRate) =>
        Levels.FirstOrDefault(l => l.SampleRate == sampleRate && l.BitRate == bitRate).Id ?? Custom;

    /// <summary>A value of the settings file the encoder can work with.</summary>
    public static int ValidSampleRate(int stored) => SampleRates.Contains(stored) ? stored : DefaultSampleRate;
    public static int ValidBitRate(int stored) => BitRates.Contains(stored) ? stored : DefaultBitRate;

    /// <summary>The bitrate to encode an edited recording with: the one it has, or the nearest the encoder takes.</summary>
    public static int NearestBitRate(long? bitsPerSecond) =>
        bitsPerSecond is not > 0 ? DefaultBitRate : BitRates.MinBy(b => Math.Abs(b - bitsPerSecond.Value));

    public static int MegabytesPerHour(int bitRate) => bitRate / 8 * 3600 / 1_000_000;
}
