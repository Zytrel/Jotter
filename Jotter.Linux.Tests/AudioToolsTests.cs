using Jotter.Core;

namespace Jotter.Linux.Tests;

public sealed class AudioToolsTests : InFolder
{
    readonly string backup;

    public AudioToolsTests()
    {
        LinuxAudioTools.History = new AudioEditHistory(At("edits"));
        LinuxAudioTools.Store = new AnalysisStore(At("analysis"), "test");
        backup = Directory.CreateDirectory(At("backup")).FullName;
    }

    string Recording(string name, float[] sound, int channels = 1)
    {
        var path = At(name);
        Sounds.Save(path, sound, channels);
        return path;
    }

    string Copy(string path) { var to = Path.Combine(backup, Path.GetFileName(path)); File.Copy(path, to); return to; }

    [Theory, InlineData("a.wav", "PCM"), InlineData("b.m4a", "AAC"), InlineData("Ümläut, 100 % & 'quotes' - it's.m4a", "AAC")]
    public void The_properties_of_a_recording(string name, string codec)
    {
        var path = Recording(name, Sounds.Speech(3, 0, 3, 0.3f, channels: 2), channels: 2);
        var p = new LinuxAudioLab().ReadProperties(path);
        Assert.Equal((codec, 44100, 2), (p.Codec, p.SampleRate, p.Channels));
        Assert.InRange(p.BitsPerSecond!.Value, 20_000, 1_500_000);
        Assert.InRange(new PulsePlayer().Duration(path).TotalSeconds, 2.95, 3.06);
    }

    [Fact] public void Reading_goes_on_at_any_place()
    {
        var sound = new float[Sounds.Rate * 8];
        for (var i = 0; i < sound.Length; i++) sound[i] = i / (float)sound.Length * 0.9f;   // the value says the place
        var path = Recording("ramp.wav", sound);
        using var s = new DecodedSound(path);
        var one = new float[1];
        foreach (var at in new[] { 1.0, 1.5, 7.0, 0.25, 6.0, 2.0 })
        {
            s.Seek(at);
            Assert.Equal(1, s.Read(one, 0, 1));
            Assert.Equal(at / 8 * 0.9, one[0], 0.001);
        }
    }

    [Fact] public void A_file_without_sound_says_so()
    {
        File.WriteAllText(At("broken.m4a"), "no recording");
        Assert.Throws<InvalidDataException>(() => new PulsePlayer().Duration(At("broken.m4a")));
        Assert.Throws<InvalidDataException>(() => new LinuxAudioLab().Analyze(At("broken.m4a"), 10, () => false));
        Assert.Throws<FileNotFoundException>(() => new PulsePlayer().Duration(At("gone.m4a")));
    }

    [Fact] public void The_waveform_and_what_could_be_cut()
    {
        var path = Recording("talk.m4a", Sounds.Speech(10, 3, 7, 0.05f));
        var lab = new LinuxAudioLab();
        Assert.Null(lab.Known(path, 100));
        var a = lab.Analyze(path, 100, () => false)!;
        Assert.Equal(100, a.Peaks.Length);
        Assert.True(a.Peaks[50] > 0.9, "loud in the middle");
        Assert.True(a.Peaks[10] < 0.3, "quiet at the start");
        Assert.InRange(a.Keep!.Value.Start, 2, 3.05);
        Assert.InRange(a.Keep!.Value.End, 6.95, 8);
        Assert.True(a.Gain > 1.5, "it would be turned up");
        Assert.Same(a, lab.Known(path, 100));
        Assert.Null(new LinuxAudioLab().Analyze(path, 50, () => true));   // cancelled
    }

    [Theory, InlineData("talk.m4a"), InlineData("talk.wav")]
    public void Louder_and_trimmed_in_one_go(string name)
    {
        var path = Recording(name, Sounds.Speech(10, 3, 7, 0.05f));
        var before = Sounds.Load(path);
        new LinuxAudioTools().EditInPlace(path, normalize: true, trim: true, Copy(path));
        var after = Sounds.Load(path);
        Assert.InRange(after.Length / (double)Sounds.Rate, 3.9, 6);
        Assert.True(Sounds.Rms(after) > Sounds.Rms(before) * 2);
        var done = LinuxAudioTools.History.Read(path)!;
        Assert.True(done is { Normalized: true, Trimmed: true, Declicked: false, Denoised: false });
        Assert.Empty(Directory.GetFiles(Dir, "*.tmp*"));
        Assert.Equal(name.EndsWith("wav") ? "PCM" : "AAC", new LinuxAudioLab().ReadProperties(path).Codec);

        // Done is done: a second time leaves the file alone.
        var bytes = File.ReadAllBytes(path);
        new LinuxAudioTools().EditInPlace(path, normalize: true, trim: true);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact] public void A_thump_is_turned_down()
    {
        var sound = Sounds.Speech(6, 2, 5, 0.1f);
        for (var i = 0; i < Sounds.Rate / 50; i++) sound[Sounds.Rate / 2 + i] += 0.9f * (float)(Math.Sin(2 * Math.PI * 80 * i / Sounds.Rate) * Math.Exp(-i / 400.0));
        var path = Recording("thump.wav", sound);
        var lab = new LinuxAudioLab();
        Assert.Equal(1, lab.Analyze(path, 10, () => false, findThumps: true)!.Thumps);
        new LinuxAudioTools { Declick = true }.EditInPlace(path, normalize: false, trim: false, Copy(path));
        var after = Sounds.Load(path);
        Assert.True(after.Skip(Sounds.Rate / 2).Take(Sounds.Rate / 50).Max(Math.Abs) < 0.2);
        Assert.Equal(Sounds.Rms(sound.Skip(3 * Sounds.Rate)), Sounds.Rms(after.Skip(3 * Sounds.Rate)), 0.001);   // the rest stays
        Assert.True(LinuxAudioTools.History.Read(path)!.Declicked);
    }

    [Fact] public void Steady_noise_is_turned_down_and_a_later_edit_starts_from_the_original()
    {
        var path = Recording("noise.m4a", Sounds.Speech(8, 2, 6, 0.3f, noise: 0.02f));
        var original = Copy(path);
        new LinuxAudioTools { Denoise = true }.EditInPlace(path, normalize: false, trim: false, original);
        var after = Sounds.Load(path);
        var quiet = Sounds.Rms(after.Take(Sounds.Rate));
        Assert.True(quiet < Sounds.Rms(Sounds.Load(original).Take(Sounds.Rate)) / 3, "the noise before the speech is down");

        new LinuxAudioTools().EditInPlace(path, normalize: false, trim: true);
        var done = LinuxAudioTools.History.Read(path)!;
        Assert.True(done is { Denoised: true, Trimmed: true, Normalized: false });
        Assert.InRange(new PulsePlayer().Duration(path).TotalSeconds, 3.9, 6);
    }

    [Fact] public void Missing_edits_are_added_with_a_backup_only()
    {
        var path = Recording("late.m4a", Sounds.Speech(6, 1, 5, 0.05f));
        var tools = new LinuxAudioTools();
        Assert.False(tools.AddMissingEdits(path, normalize: true, trim: false, () => null));
        Assert.True(tools.AddMissingEdits(path, normalize: true, trim: false, () => Copy(path)));
        Assert.False(tools.AddMissingEdits(path, normalize: true, trim: false, () => throw new InvalidOperationException("nothing is missing")));
    }

    [Fact] public void Other_formats_stay_as_they_are()
    {
        File.WriteAllText(At("song.mp3"), "left alone");
        new LinuxAudioTools().EditInPlace(At("song.mp3"), normalize: true, trim: true);
        Assert.Equal("left alone", File.ReadAllText(At("song.mp3")));
    }

    [Fact] public void Sixteen_kilohertz_for_the_speech_models()
    {
        var path = Recording("stereo.m4a", Sounds.Speech(2, 0, 2, 0.3f, channels: 2), channels: 2);
        using var wav = new LinuxAudioTools().DecodeTo16kWav(path);
        Assert.InRange(wav.Length, 62_000, 68_000);
    }
}
