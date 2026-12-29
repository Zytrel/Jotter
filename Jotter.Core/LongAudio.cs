using System.Buffers.Binary;

namespace Jotter.Core;

/// <summary>
/// Where a long recording is cut into pieces for an online service that limits the size of one upload (Groq and OpenAI: 25 MB).
/// Each cut lies in the quietest moment near the end of a piece, so no word is split, lost or sent twice. Same rule as the
/// Android app (LongAudio.kt).
/// </summary>
public static class LongAudio
{
    /// <summary>The longest piece in seconds: as 16 kHz mono WAV about 19 MB.</summary>
    public const int MaxSeconds = 600;
    /// <summary>How far before the end of a piece the pause to cut in is looked for, in seconds.</summary>
    public const int SearchSeconds = 60;
    const int PauseWindows = 15;   // 0.3 s: the quietest stretch of this length is the pause
    const int MinTailWindows = 50; // 1 s: no cut leaves less than this as the last piece (a service refuses a scrap, or invents a phrase for it)

    /// <summary>
    /// The windows (of <see cref="SilenceTrim.Window"/> each) a recording is cut before, from its loudness per window; empty when
    /// it fits into one piece of <paramref name="maxWindows"/>.
    /// </summary>
    public static List<int> Cuts(IReadOnlyList<float> levels, int maxWindows, int searchWindows)
    {
        var cuts = new List<int>();
        if (maxWindows < 2) return cuts;
        searchWindows = Math.Clamp(searchWindows, 1, maxWindows - 1);
        int start = 0, half = PauseWindows / 2;
        while (levels.Count - start > maxWindows)
        {
            // A recording just over the limit is cut a little earlier, so the rest is still worth sending.
            int earliest = start + maxWindows - searchWindows, latest = Math.Max(earliest, Math.Min(start + maxWindows, levels.Count - MinTailWindows));
            int best = latest;
            double quietest = double.MaxValue;
            for (int c = latest; c >= earliest; c--)   // of equally quiet moments the latest
            {
                double sum = 0;
                for (int i = Math.Max(start, c - half); i < Math.Min(levels.Count, c - half + PauseWindows); i++) sum += levels[i];
                if (sum < quietest) { quietest = sum; best = c; }
            }
            cuts.Add(best);
            start = best;
        }
        return cuts;
    }

    /// <summary>
    /// The pieces of a 16 kHz mono 16-bit WAV, each a WAV of its own; null when it is short enough to be sent whole (or is not
    /// such a WAV).
    /// </summary>
    public static List<byte[]>? Split(byte[] wav16kMono, int maxSeconds = MaxSeconds, int searchSeconds = SearchSeconds)
    {
        const int windowBytes = (int)(16000 * SilenceTrim.Window) * 2;
        if (Data(wav16kMono) is not var (offset, length) || length <= (long)maxSeconds * 32000) return null;
        var levels = PhantomText.WindowsOf(new MemoryStream(wav16kMono, false));
        var cuts = Cuts(levels, (int)(maxSeconds / SilenceTrim.Window), (int)(searchSeconds / SilenceTrim.Window));
        var pieces = new List<byte[]>();
        int from = 0;
        foreach (var to in cuts.Select(c => c * windowBytes).Append(length))
        {
            pieces.Add(Wav(wav16kMono.AsSpan(offset + from, to - from)));
            from = to;
        }
        return pieces;
    }

    /// <summary>The same WAV with that much silence before and after it; unchanged when it is not a 16 kHz mono 16-bit WAV.</summary>
    public static byte[] Pad(byte[] wav16kMono, double seconds)
    {
        if (Data(wav16kMono) is not var (offset, length)) return wav16kMono;
        var silence = (int)(16000 * seconds) * 2;
        var padded = new byte[silence + length + silence];
        wav16kMono.AsSpan(offset, length).CopyTo(padded.AsSpan(silence));
        return Wav(padded);
    }

    /// <summary>Where the samples of a WAV start and how many bytes they are; null when there is no such chunk.</summary>
    static (int Offset, int Length)? Data(byte[] wav)
    {
        if (wav.Length < 12 || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wav.AsSpan(8, 4).SequenceEqual("WAVE"u8)) return null;
        for (long pos = 12; pos + 8 <= wav.Length;)
        {
            long size = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan((int)pos + 4));
            if (wav.AsSpan((int)pos, 4).SequenceEqual("data"u8))
            {
                var length = (int)Math.Min(size, wav.Length - pos - 8);   // a streamed WAV may not know its length
                return ((int)pos + 8, length - length % 2);
            }
            pos += 8 + size + (size & 1);   // chunks are padded to even sizes
        }
        return null;
    }

    static byte[] Wav(ReadOnlySpan<byte> samples)
    {
        var wav = new byte[44 + samples.Length];
        var s = wav.AsSpan();
        "RIFF"u8.CopyTo(s); BinaryPrimitives.WriteInt32LittleEndian(s[4..], 36 + samples.Length); "WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1);       // PCM
        BinaryPrimitives.WriteInt16LittleEndian(s[22..], 1);       // mono
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], 16000);
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], 32000);   // bytes per second
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], 2);       // bytes per sample
        BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);
        "data"u8.CopyTo(s[36..]); BinaryPrimitives.WriteInt32LittleEndian(s[40..], samples.Length);
        samples.CopyTo(s[44..]);
        return wav;
    }
}

/// <summary>
/// Sends a long recording to an online service in pieces (<see cref="LongAudio"/>) and joins what comes back. A recording that
/// fits into one upload goes through unchanged. If one piece fails, the whole recording fails: no transcript with a gap.
/// </summary>
public sealed class LongAudioTranscriber(ITranscriber inner, int maxSeconds = LongAudio.MaxSeconds, int searchSeconds = LongAudio.SearchSeconds) : ITranscriber
{
    public async Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default)
    {
        var bytes = await ApiTranscriber.ReadAllAsync(wav16kMono, ct);
        var pieces = LongAudio.Split(bytes, maxSeconds, searchSeconds);
        if (pieces == null) return await inner.TranscribeAsync(new MemoryStream(bytes), ct);
        Log.Info($"Long recording: sent in {pieces.Count} pieces");
        var texts = new List<string>();
        foreach (var piece in pieces)
        {
            ct.ThrowIfCancellationRequested();
            // A piece without speech comes back empty or as a note such as "[silence]": that is no part of the text.
            var text = Annotations.Strip(await inner.TranscribeAsync(new MemoryStream(piece), ct)).Trim();
            if (text.Length > 0) texts.Add(text);
        }
        return string.Join(" ", texts);
    }
}
