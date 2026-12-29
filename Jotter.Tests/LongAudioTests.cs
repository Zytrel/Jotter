using Jotter.Core;

public class LongAudioTests
{
    const int Rate = 16000;

    /// <summary>A 16 kHz mono WAV: a tone, silent in the given stretches (seconds).</summary>
    internal static byte[] Wav(double seconds, params (double From, double To)[] pauses)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int n = (int)(seconds * Rate);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            w.Write(pauses.Any(p => t >= p.From && t < p.To) ? (short)0 : (short)(8000 * Math.Sin(i * 0.2)));
        }
        return ms.ToArray();
    }

    static byte[] Samples(byte[] wav) => wav[44..];

    sealed class Recorder(Func<byte[], string>? answer = null) : ITranscriber
    {
        public List<byte[]> Sent = [];
        public async Task<string> TranscribeAsync(Stream wav, CancellationToken ct = default)
        {
            var ms = new MemoryStream();
            await wav.CopyToAsync(ms, ct);
            Sent.Add(ms.ToArray());
            return answer?.Invoke(ms.ToArray()) ?? "part" + Sent.Count;
        }
    }

    [Fact] public void ShortRecordingIsNotSplit() => Assert.Null(LongAudio.Split(Wav(20), maxSeconds: 20, searchSeconds: 5));

    [Fact] public void NotAWavIsNotSplit() => Assert.Null(LongAudio.Split(new byte[100000], maxSeconds: 1, searchSeconds: 1));

    [Fact] public void CutsInThePauseAndKeepsEverySample()
    {
        var wav = Wav(50, (17, 18), (33.5, 34.5));
        var pieces = LongAudio.Split(wav, maxSeconds: 20, searchSeconds: 5)!;
        Assert.Equal(3, pieces.Count);
        // Nothing lost and nothing twice: the pieces together are the recording.
        Assert.Equal(Samples(wav), pieces.SelectMany(Samples).ToArray());
        // The cuts lie inside the pauses.
        double first = Samples(pieces[0]).Length / 2.0 / Rate, second = first + Samples(pieces[1]).Length / 2.0 / Rate;
        Assert.InRange(first, 17.1, 17.9);
        Assert.InRange(second, 33.6, 34.4);
        foreach (var p in pieces) Assert.True(Samples(p).Length <= 20 * Rate * 2);
        // Each piece is a WAV of its own.
        Assert.Equal(Samples(pieces[1]).Length, BitConverter.ToInt32(pieces[1], 40));
        Assert.Equal(Rate, BitConverter.ToInt32(pieces[1], 24));
    }

    [Fact] public void WithoutAPauseItCutsAtTheLimit()
    {
        var levels = Enumerable.Repeat(0.5f, 2500).ToList();
        Assert.Equal([1000, 2000], LongAudio.Cuts(levels, 1000, 250));
    }

    [Fact] public void ARecordingJustOverTheLimitKeepsALastPieceWorthSending()
    {
        // 0.1 s over: a cut at the limit would leave a scrap that a service refuses or answers with an invented phrase.
        Assert.Equal([955], LongAudio.Cuts(Enumerable.Repeat(0.5f, 1005).ToList(), 1000, 250));
        // Also when the end of the recording is its quietest moment.
        var levels = Enumerable.Repeat(0.5f, 1010).ToArray();
        for (int i = 990; i < 1010; i++) levels[i] = 0f;
        var cut = Assert.Single(LongAudio.Cuts(levels, 1000, 250));
        Assert.InRange(cut, 750, 960);
    }

    [Fact] public void TakesTheQuietestMomentInReach()
    {
        var levels = Enumerable.Repeat(0.5f, 1500).ToArray();
        for (int i = 600; i < 640; i++) levels[i] = 0.001f;   // too early: out of reach
        for (int i = 800; i < 840; i++) levels[i] = 0.1f;     // a quiet word
        for (int i = 900; i < 940; i++) levels[i] = 0.001f;   // the pause
        var cut = Assert.Single(LongAudio.Cuts(levels, 1000, 250));
        Assert.InRange(cut, 907, 933);
    }

    [Fact] public async Task ShortRecordingGoesThroughUnchanged()
    {
        var wav = Wav(5);
        var inner = new Recorder();
        Assert.Equal("part1", await new LongAudioTranscriber(inner, 20, 5).TranscribeAsync(new MemoryStream(wav)));
        Assert.Equal(wav, Assert.Single(inner.Sent));
    }

    [Fact] public async Task LongRecordingIsSentInPiecesAndJoined()
    {
        var inner = new Recorder();
        var text = await new LongAudioTranscriber(inner, 20, 5).TranscribeAsync(new MemoryStream(Wav(50, (17, 18), (33.5, 34.5))));
        Assert.Equal("part1 part2 part3", text);
        Assert.Equal(3, inner.Sent.Count);
    }

    [Fact] public async Task PieceWithoutSpeechAddsNothing()
    {
        int n = 0;
        var inner = new Recorder(_ => ++n == 2 ? " [silence] " : "Text" + n + ".");
        Assert.Equal("Text1. Text3.", await new LongAudioTranscriber(inner, 20, 5).TranscribeAsync(new MemoryStream(Wav(50))));
    }

    [Fact] public async Task FailingPieceFailsTheWholeRecording()
    {
        int n = 0;
        var inner = new Recorder(_ => ++n == 2 ? throw new HttpRequestException("413") : "x");
        await Assert.ThrowsAsync<HttpRequestException>(() => new LongAudioTranscriber(inner, 20, 5).TranscribeAsync(new MemoryStream(Wav(50))));
    }

    [Fact] public async Task GroqGetsEveryPieceBelowTheUploadLimit()
    {
        // 25 minutes of 16 kHz WAV are 48 MB; Groq and OpenAI take 25 MB at most.
        var wav = new byte[44 + 25 * 60 * Rate * 2];
        Wav(0).CopyTo(wav, 0);
        BitConverter.TryWriteBytes(wav.AsSpan(40), wav.Length - 44);
        var pieces = LongAudio.Split(wav)!;
        Assert.Equal(3, pieces.Count);
        Assert.All(pieces, p => Assert.True(p.Length < 20 * 1024 * 1024));
        Assert.Equal(wav.Length - 44, pieces.Sum(p => p.Length - 44));
    }
}
