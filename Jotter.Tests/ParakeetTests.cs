using Jotter.Core;
using Jotter.Desktop;
using Jotter.Local;

namespace Jotter.Tests;

public class ParakeetTests
{
    static byte[] Wav(double seconds) => LongAudio.Pad(Empty, seconds / 2);   // silence of that length

    static readonly byte[] Empty = [.. "RIFF"u8, 36, 0, 0, 0, .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, 0x80, 0x3E, 0, 0, 0, 0x7D, 0, 0, 2, 0, 16, 0, .. "data"u8, 0, 0, 0, 0];

    [Fact] public void A_short_recording_is_heard_with_silence_around_it()
        => Assert.Equal(3, WhisperTranscriber.Seconds(Assert.Single(ParakeetInput.Pieces(Wav(2))).Length), 2);

    [Fact] public void A_recording_that_fits_is_heard_as_it_is()
    {
        var wav = Wav(20);
        Assert.Same(wav, Assert.Single(ParakeetInput.Pieces(wav)));
    }

    [Fact] public void A_long_recording_is_heard_in_pieces_without_losing_anything()
    {
        var wav = Wav(100);
        var pieces = ParakeetInput.Pieces(wav);
        Assert.All(pieces, p => Assert.InRange(WhisperTranscriber.Seconds(p.Length), 1, ParakeetInput.MaxSeconds));
        Assert.Equal(wav.Length - 44, pieces.Sum(p => p.Length - 44));
    }

    [Fact] public void Padding_keeps_the_sound_and_leaves_other_files_alone()
    {
        var wav = Wav(0.01);
        for (var i = 44; i < wav.Length; i++) wav[i] = 7;
        var padded = LongAudio.Pad(wav, 0.5);
        Assert.Equal(wav.Length + 32000, padded.Length);
        Assert.Equal(wav[44..], padded[(44 + 16000)..(padded.Length - 16000)]);
        Assert.All(padded[44..(44 + 16000)], b => Assert.Equal(0, b));
        var other = new byte[100];
        Assert.Same(other, LongAudio.Pad(other, 0.5));
    }

    [Theory]
    [InlineData("auto", "Ich rufe morgen („Mama“?) an.")]
    [InlineData("de", "Ich rufe morgen („Mama“?) an.")]
    [InlineData("en", "Ich rufe morgen (“Mama”?) an.")]
    public void Words_are_put_together_and_unsure_ones_marked(string language, string expected)
        => Assert.Equal(expected, ParakeetInput.Render([("▁Ich", 1), ("▁ru", 1), ("fe", 1), ("▁morgen", 1), ("▁Ma", 0.9f), ("ma", 0.2f), ("▁an", 1), (".", 0.1f)], language));

    [Fact] public void English_text_gets_english_quotation_marks()
        => Assert.Equal("Call (“mum”?)", ParakeetInput.Render([("▁Call", 1), ("▁mum", 0.2f)], "auto"));

    [Fact] public void It_is_offered_with_a_name_but_never_taken_by_automatic()
    {
        Assert.Contains(SettingsForm.SpeechModels, m => m.Code == "parakeet-v3" && m.Label.Contains("Parakeet"));
        Assert.Equal(SpeechModel.ParakeetV3, WhisperModels.Get("parakeet-v3").Type);
        Assert.Equal("parakeet-v3", WhisperTranscriber.Slug(SpeechModel.ParakeetV3));
        foreach (var mb in new long?[] { null, 2000, 4096, 6144, 24000 })
            Assert.NotEqual("parakeet-v3", WhisperModels.Recommend("NVIDIA GeForce RTX 3060", mb));
    }

    [Fact] public void Model_files_keep_their_names()   // a new name would download gigabytes again
        => Assert.Equal(["ggml-Tiny.bin", "ggml-Base.bin", "ggml-Small.bin", "ggml-Medium.bin", "ggml-LargeV3Turbo.bin", "ggml-LargeV3.bin", "ggml-ParakeetV3.bin"],
            WhisperModels.All.Select(m => WhisperTranscriber.FileName(m.Type)));
}
