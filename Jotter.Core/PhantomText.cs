using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>
/// Speech models invent stock phrases for recordings that hold only noise ("Thank you.", "Untertitel der Amara.org-Community").
/// Such a recording counts as one without speech, but only when both signs agree: the whole text is a known stock phrase
/// (<see cref="IsStockPhrase"/>) and nothing in the audio stands out like a word (<see cref="HasSound"/>). Somebody may really say
/// "Thank you", and a recording without speech is deleted, so when in doubt it counts as speech.
/// Same rule as the Android app (PhantomText.kt); shared cases in testdata/shared/audio.json.
/// </summary>
public static class PhantomText
{
    const int MinWindows = 150;     // 3 s: a shorter recording says too little about its own background noise
    const int StartWindows = 35;    // 0.7 s: the press of the record button and the hand on the phone
    const int WordSpan = 25;        // within half a second ...
    const int WordWindows = 8;      // ... 160 ms of sound could be a short word
    const double SoundRatio = 2;    // sound is at least twice as loud (6 dB) as the background

    // As Normalize leaves them: lower case, letters only, single spaces.
    static readonly HashSet<string> Phrases =
    [
        "thank you", "thank you very much", "thank you so much", "thanks", "thank you for watching", "thanks for watching",
        "thank you for listening", "thanks for listening", "please subscribe", "you", "bye", "bye bye",
        "danke", "danke schön", "vielen dank", "vielen dank fürs zuschauen", "danke fürs zuschauen", "vielen dank fürs zuhören",
        "vielen dank für die aufmerksamkeit", "vielen dank für ihre aufmerksamkeit", "bis zum nächsten mal", "tschüss",
        "untertitel der amara org community", "untertitel von stephanie geiges", "untertitelung des zdf",
        "untertitel im auftrag des zdf", "untertitel im auftrag des zdf für funk", "untertitelung im auftrag des zdf",
        "subtitles by the amara org community",
    ];

    static readonly Regex SentenceEnd = new(@"[.!?…]+(?:\s+|$)", RegexOptions.Compiled);
    static readonly Regex NotLetters = new(@"[^\p{L}]+", RegexOptions.Compiled);

    static string Normalize(string s) => NotLetters.Replace(s, " ").Trim().ToLowerInvariant();

    /// <summary>True when every sentence of the text is a stock phrase (they often come repeated). Marks of unclear words do not matter.</summary>
    public static bool IsStockPhrase(string text)
    {
        var sentences = SentenceEnd.Split(text).Select(Normalize).Where(s => s.Length > 0).ToList();
        return sentences.Count > 0 && sentences.All(Phrases.Contains);
    }

    /// <summary>
    /// Whether something in the recording could be a word, from the loudness (RMS) of consecutive <see cref="SilenceTrim.Window"/>-long
    /// windows: sound that stands out from the background for longer than a click, after the first moment. The background is the
    /// level the quietest quarter of the recording stays below, so the result does not depend on the volume.
    /// </summary>
    public static bool HasSound(IReadOnlyList<float> windowRms)
    {
        int n = windowRms.Count;
        if (n < MinWindows) return true;
        var sorted = windowRms.ToArray();
        Array.Sort(sorted);
        double threshold = sorted[n / 4] * SoundRatio;
        int count = 0;
        for (int i = StartWindows; i < n; i++)
        {
            if (windowRms[i] > threshold) count++;
            if (i - WordSpan >= StartWindows && windowRms[i - WordSpan] > threshold) count--;
            if (count >= WordWindows) return true;
        }
        return false;
    }

    /// <summary>The loudness per <see cref="SilenceTrim.Window"/> of a 16 kHz mono 16-bit WAV, as <see cref="IAudioTools.DecodeTo16kWav"/> gives it.</summary>
    public static List<float> WindowsOf(Stream wav16kMono)
    {
        using var reader = new BinaryReader(wav16kMono, System.Text.Encoding.ASCII, leaveOpen: true);
        var windows = new List<float>();
        // RIFF header (12 bytes), then chunks: skip to "data".
        if (reader.ReadBytes(12).Length < 12) return windows;
        while (true)
        {
            var head = reader.ReadBytes(8);
            if (head.Length < 8) return windows;
            if (head.AsSpan(0, 4).SequenceEqual("data"u8)) break;
            var size = BitConverter.ToUInt32(head, 4);
            size += size & 1;   // chunks are padded to even sizes
            if (reader.ReadBytes((int)Math.Min(size, int.MaxValue)).Length < size) return windows;
        }
        const int samples = (int)(16000 * SilenceTrim.Window);
        for (byte[] b; (b = reader.ReadBytes(samples * 2)).Length == samples * 2;)
        {
            double sum = 0;
            for (int i = 0; i < b.Length; i += 2) { var v = BitConverter.ToInt16(b, i) / 32768.0; sum += v * v; }
            windows.Add((float)Math.Sqrt(sum / samples));
        }
        return windows;
    }
}
