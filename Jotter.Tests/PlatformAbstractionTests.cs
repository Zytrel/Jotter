using Jotter.Core;

namespace Jotter.Tests;

public class LoudnessTests
{
    [Fact] public void Silence_is_left_alone() => Assert.Equal(1, Loudness.ComputeGain(0, 0, 1000));
    [Fact] public void Empty_is_left_alone() => Assert.Equal(1, Loudness.ComputeGain(0, 0, 0));
    [Fact] public void Quiet_audio_is_raised_to_minus_20_dBFS() => Assert.Equal(10, Loudness.ComputeGain(1000 * 0.01 * 0.01, 0.05f, 1000), 3); // rms 0.01 -> x10 (cap)
    [Fact] public void Peaks_limit_the_gain() => Assert.Equal(0.89 / 0.5, Loudness.ComputeGain(1000 * 0.05 * 0.05, 0.5f, 1000), 3);

    /// <summary>50 windows a second of 100 samples each: silence, speech at the given level, silence.</summary>
    static (double[] Squares, int[] Samples, float[] Peaks) Measured(int silentWindows, int speechWindows, float level)
    {
        int n = silentWindows * 2 + speechWindows;
        var squares = new double[n]; var samples = new int[n]; var peaks = new float[n];
        for (int i = 0; i < n; i++)
        {
            var v = i >= silentWindows && i < silentWindows + speechWindows ? level : 0.0005f;
            squares[i] = 100.0 * v * v; samples[i] = 100; peaks[i] = v * 1.5f;
        }
        return (squares, samples, peaks);
    }

    [Fact] public void The_loudness_is_that_of_the_spoken_part_so_trimming_before_or_after_gives_the_same_volume()
    {
        var (squares, samples, peaks) = Measured(100, 150, 0.02f);   // 2 s silence, 3 s speech, 2 s silence
        var keep = (Start: 1.65, End: 5.35);
        var untrimmed = Loudness.SpeechGain(squares, samples, peaks, keep, trimmed: false);
        // The same recording after the trim: only the windows of the part that was kept, and nothing left to cut.
        int from = (int)(keep.Start / SilenceTrim.Window), to = (int)Math.Ceiling(keep.End / SilenceTrim.Window);
        var trimmedFirst = Loudness.SpeechGain(squares[from..to], samples[from..to], peaks[from..to], null, trimmed: false);
        Assert.Equal(trimmedFirst, untrimmed, 9);
        Assert.Equal(untrimmed, Loudness.SpeechGain(squares, samples, peaks, keep, trimmed: true), 9);
        // Measured over everything, the four seconds of silence would have made it louder.
        Assert.True(untrimmed < Loudness.ComputeGain(squares.Sum(), peaks.Max(), samples.Sum()) - 0.5);
    }

    [Fact] public void A_bang_in_the_silence_limits_the_gain_only_while_it_stays_in_the_recording()
    {
        var (squares, samples, peaks) = Measured(100, 150, 0.02f);
        peaks[10] = 0.8f;
        var keep = (Start: 1.65, End: 5.35);
        Assert.Equal(0.89 / 0.8, Loudness.SpeechGain(squares, samples, peaks, keep, trimmed: false), 3);   // peaks stay below -1 dBFS
        Assert.True(Loudness.SpeechGain(squares, samples, peaks, keep, trimmed: true) > 3);                // the bang is cut off
    }
    [Fact] public void Nearly_right_audio_is_not_touched() => Assert.Equal(1, Loudness.ComputeGain(1000 * 0.1 * 0.1, 0.4f, 1000));
    [Theory] [InlineData("a.m4a", true)] [InlineData("a.WAV", true)] [InlineData("a.mp3", false)] [InlineData("a.flac", false)]
    public void Only_m4a_and_wav_are_normalized(string name, bool expected) => Assert.Equal(expected, Loudness.CanNormalize(name));
}

[Collection(SecretStoreCollection.Name)]
public class SecretStoreTests
{
    sealed class Reverse : ISecretStore
    {
        public string Protect(string plain) => plain.Length == 0 ? "" : new string(plain.Reverse().ToArray());
        public string Unprotect(string value) => value.Length == 0 ? "" : new string(value.Reverse().ToArray());
    }

    [Fact]
    public void Default_store_never_keeps_a_key()
    {
        var c = new ProviderConfig { Key = "secret" };
        Assert.Equal("", c.KeyProtected);
        Assert.Equal("", c.Key);
    }

    [Fact]
    public void Provider_config_uses_the_registered_store()
    {
        var old = SecretStores.Current;
        try
        {
            SecretStores.Current = new Reverse();
            var c = new ProviderConfig { Key = "abc" };
            Assert.Equal("cba", c.KeyProtected);
            Assert.Equal("abc", c.Key);
            Assert.DoesNotContain("abc", System.Text.Json.JsonSerializer.Serialize(c));
        }
        finally { SecretStores.Current = old; }
    }
}

public class FfmpegAudioToolsTests
{
    static readonly bool Have = FfmpegAudioTools.IsAvailable();

    static string MakeTone(string dir, string ext, double amplitude)
    {
        var path = Path.Combine(dir, "tone" + ext);
        var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg",
            $"-v error -y -f lavfi -i sine=frequency=440:duration=1 -af volume={amplitude.ToString(System.Globalization.CultureInfo.InvariantCulture)} -ac 2 -ar 44100 \"{path}\"") { UseShellExecute = false })!;
        p.WaitForExit();
        return path;
    }

    static (double rms, float peak) Measure(string path)
    {
        using var s = new FfmpegAudioTools().DecodeTo16kWav(path);
        var b = ((MemoryStream)s).ToArray();
        double sum = 0; float peak = 0; int off = System.Text.Encoding.ASCII.GetString(b).IndexOf("data", StringComparison.Ordinal) + 8; int n = (b.Length - off) / 2;
        for (int i = 0; i < n; i++) { var v = BitConverter.ToInt16(b, off + i * 2) / 32768f; sum += v * v; peak = Math.Max(peak, Math.Abs(v)); }
        return (Math.Sqrt(sum / n), peak);
    }

    [Fact]
    public void Decodes_to_16k_mono_wav()
    {
        if (!Have) return;   // FFmpeg not installed here
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var wav = new FfmpegAudioTools().DecodeTo16kWav(MakeTone(dir, ".wav", 0.5));
            var b = ((MemoryStream)wav).ToArray();
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(b, 0, 4));
            Assert.Equal(1, BitConverter.ToInt16(b, 22));        // mono
            Assert.Equal(16000, BitConverter.ToInt32(b, 24));    // 16 kHz
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Normalizes_quiet_wav_in_place()
    {
        if (!Have) return;
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = MakeTone(dir, ".wav", 0.02);
            var before = Measure(path).rms;
            new FfmpegAudioTools().NormalizeInPlace(path);
            Assert.True(Measure(path).rms > before * 3);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp*"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Other_formats_are_left_untouched()
    {
        if (!Have) return;
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = MakeTone(dir, ".flac", 0.02);
            var bytes = File.ReadAllBytes(path);
            new FfmpegAudioTools().NormalizeInPlace(path);
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Decoding_garbage_throws()
    {
        if (!Have) return;
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var path = Path.Combine(dir, "bad.m4a"); File.WriteAllText(path, "not audio");
            Assert.Throws<InvalidOperationException>(() => new FfmpegAudioTools().DecodeTo16kWav(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class SettingsMigrationTests
{
    [Fact]
    public void Fresh_settings_have_auto_transcribe_off()
    {
        var s = new Settings();
        Assert.False(s.AutoTranscribe);
        Assert.Equal(Settings.CurrentVersion, s.Version);
        Assert.False(s.Migrate());   // nothing to migrate on a fresh file
        Assert.False(s.AutoTranscribe);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Existing_settings_keep_auto_transcribe_on(int oldVersion)
    {
        var s = new Settings { Version = oldVersion, AutoTranscribe = false };
        Assert.True(s.Migrate());
        Assert.True(s.AutoTranscribe);
        Assert.Equal(Settings.CurrentVersion, s.Version);
    }

    [Fact]
    public void Saved_auto_transcribe_choice_is_kept()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"Version\":5,\"AutoTranscribe\":false}")!;
        s.Migrate();
        Assert.False(s.AutoTranscribe);
    }

    [Theory]
    [InlineData("gpt-4o-mini", "whisper-1")]
    [InlineData("gpt-4o-mini-2024-07-18", "gpt-4o-transcribe")]
    [InlineData("GPT-4.1-mini", "gpt-4o-mini-transcribe")]
    public void Retired_openai_models_go_back_to_the_default(string text, string transcription)
    {
        var s = new Settings { Version = 5 };
        s.Api.For("openai").TextModel = text;
        s.Api.For("openai").TranscribeModel = transcription;
        Assert.True(s.Migrate());
        Assert.Equal("gpt-6-luna", s.Api.ToEndpoint("openai", false).Model);
        Assert.Equal("gpt-transcribe", s.Api.ToEndpoint("openai", true).Model);
    }

    [Fact]
    public void Other_models_and_providers_are_kept_by_the_openai_migration()
    {
        var s = new Settings { Version = 5 };
        s.Api.For("openai").TextModel = "gpt-4o";   // not retired by this notice
        s.Api.For("custom").TranscribeModel = "whisper-1";   // a local server: its own names
        s.Migrate();
        Assert.Equal("gpt-4o", s.Api.For("openai").TextModel);
        Assert.Equal("whisper-1", s.Api.For("custom").TranscribeModel);
        Assert.Equal(Settings.CurrentVersion, s.Version);
        Assert.False(s.Migrate());   // only once
    }

    [Fact]
    public void Settings_round_trip_has_no_plain_key()
    {
        var s = new Settings();
        s.Api.For("openai").Endpoint = "https://example.test";
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        Assert.DoesNotContain("\"Key\"", json);
        Assert.Contains("KeyProtected", json);
    }
}

public class CloseWhileBusySettingTests
{
    [Fact]
    public void Default_is_to_ask()
    {
        Assert.Equal("ask", new Settings().CloseWhileBusy);
        var old = System.Text.Json.JsonSerializer.Deserialize<Settings>($"{{\"Version\":{Settings.CurrentVersion},\"CloseAction\":\"tray\"}}")!;   // written before the option existed
        Assert.Equal("ask", old.CloseWhileBusy);
        Assert.True(old.ConfirmDelete);
        Assert.False(old.Migrate());
    }

    [Fact]
    public void Remembered_choice_survives_a_round_trip()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new Settings { CloseWhileBusy = "tray" });
        Assert.Equal("tray", System.Text.Json.JsonSerializer.Deserialize<Settings>(json)!.CloseWhileBusy);
    }
}
