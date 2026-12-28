using Jotter.Core;

namespace Jotter.Tests;

/// <summary>Recording without a window and without a microphone: the file a recording runs into, how it gets into the audio folder, and what is left after a crash.</summary>
public class RecordingTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("jotter-recording").FullName;
    readonly string folder, raw;
    readonly FakeRecorder recorder = new();
    readonly RecordingStore store;
    static readonly DateTime At = new(2026, 12, 25, 16, 40, 12);
    long free = 10_000_000_000;
    int looks;   // how often the free room was looked at

    public RecordingTests()
    {
        folder = Directory.CreateDirectory(Path.Combine(root, "notes")).FullName;
        raw = Path.Combine(root, "recording");
        store = new RecordingStore(raw);
    }

    public void Dispose() => Directory.Delete(root, true);

    (RecordingSession Session, FakeMicrophone Mic) Start(int bitRate = 128_000, int channels = 1)
    {
        var path = store.New(At, bitRate);
        var mic = new FakeMicrophone("", 44_100, channels);
        return (new RecordingSession(mic, path, 44_100, At, () => { var room = free; Interlocked.Increment(ref looks); return room; }), mic);
    }

    string[] Files() => Directory.GetFiles(folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

    [Fact] public void A_recording_is_saved_as_an_untitled_note_and_leaves_nothing_behind()
    {
        var (r, mic) = Start(160_000);
        Assert.True(mic.Started);
        mic.Hear(2); mic.Hear(1);
        Assert.Equal(3, r.Elapsed.TotalSeconds, 3);
        Assert.Equal(30, r.Levels.Length);
        Assert.All(r.Levels, l => Assert.Equal(0.5, l, 2));
        r.Dispose();
        Assert.True(mic.Disposed);
        Assert.Equal(3, RawWav.Length(r.Path).TotalSeconds, 3);
        Assert.Equal("2026-12-25 1640", store.Save(r.Path, folder, recorder));
        Assert.Equal(["2026-12-25 1640.m4a"], Files());
        Assert.Equal("3.0 s at 160000", File.ReadAllText(Path.Combine(folder, "2026-12-25 1640.m4a")));
        Assert.Empty(Directory.GetFiles(raw));
        Assert.False(NoteNaming.IsAlreadyNamed("2026-12-25 1640"));   // it still gets its title
    }

    [Fact] public void What_is_heard_during_a_pause_is_left_out()
    {
        var (r, mic) = Start();
        mic.Hear(1); r.Paused = true; mic.Hear(5); r.Paused = false; mic.Hear(1);
        r.Dispose();
        Assert.Equal(2, RawWav.Length(r.Path).TotalSeconds, 3);
    }

    [Fact] public void A_name_that_is_taken_gets_the_next_counter()
    {
        File.WriteAllText(Path.Combine(folder, "2026-12-25 1640 - Named meanwhile.m4a"), "x");
        var (r, mic) = Start(); mic.Hear(1); r.Dispose();
        Assert.Equal("2026-12-25 1640 (2)", store.Save(r.Path, folder, recorder));
    }

    /// <summary>The program was killed: the header still says less than there is, and the last sample may be cut in half.</summary>
    [Fact] public void After_a_crash_everything_that_reached_the_disk_is_saved()
    {
        Directory.CreateDirectory(raw);
        var path = store.New(At, 192_000);
        using (var f = File.Create(path)) { f.Write(RawWav.Header(48_000, 1, 0)); f.Write(new byte[48_000 * 2 * 4 + 1]); }
        var restarted = new RecordingStore(raw);
        Assert.Equal([path], restarted.Leftovers());
        Assert.Equal("2026-12-25 1640", restarted.Save(path, folder, recorder));
        Assert.Equal("4.0 s at 192000", File.ReadAllText(Path.Combine(folder, "2026-12-25 1640.m4a")));
        Assert.Empty(restarted.Leftovers());
    }

    [Fact] public void While_it_runs_the_file_already_holds_what_was_heard()
    {
        var (r, mic) = Start();
        mic.Hear(3);
        Assert.True(SpinWait.SpinUntil(() => new FileInfo(r.Path).Length >= RawWav.HeaderSize + 44_100 * 2 * 3, 5000));
        r.Dispose();
    }

    [Fact] public void A_running_recording_is_not_taken_for_a_leftover_not_even_before_its_first_sound()
    {
        var (r, mic) = Start();
        Assert.Empty(store.Leftovers());
        mic.Hear(1);
        Assert.Empty(store.Leftovers());
        r.Dispose();
        Assert.NotNull(store.Save(r.Path, folder, recorder));
    }

    [Fact] public void When_the_audio_folder_is_away_the_recording_stays_and_is_saved_later()
    {
        var (r, mic) = Start(); mic.Hear(1); r.Dispose();
        Assert.ThrowsAny<IOException>(() => store.Save(r.Path, Path.Combine(root, "unplugged"), recorder));
        Assert.Equal([r.Path], store.Leftovers());
        Assert.Equal("2026-12-25 1640", store.Save(r.Path, folder, recorder));
        Assert.Equal(["2026-12-25 1640.m4a"], Files());
    }

    [Fact] public void When_the_encoder_fails_the_recording_is_saved_as_wav()
    {
        recorder.Encoding = target => { File.WriteAllText(target, "half"); throw new InvalidOperationException("no encoder"); };
        var (r, mic) = Start(); mic.Hear(1); r.Dispose();
        Assert.Equal("2026-12-25 1640", store.Save(r.Path, folder, recorder));
        Assert.Equal(["2026-12-25 1640.wav"], Files());
        Assert.Equal(1, RawWav.Length(Path.Combine(folder, "2026-12-25 1640.wav")).TotalSeconds, 3);
        Assert.Empty(Directory.GetFiles(raw));
    }

    [Fact] public void An_empty_recording_leaves_nothing()
    {
        var (r, _) = Start(); r.Dispose();
        Assert.Null(store.Save(r.Path, folder, recorder));
        Directory.CreateDirectory(raw); File.WriteAllText(Path.Combine(raw, "20261225-164012-128-9.wav"), "");   // cut off before the first byte
        Assert.Null(store.Save(store.Leftovers().Single(), folder, recorder));
        Assert.Empty(store.Leftovers()); Assert.Empty(Files());
    }

    [Fact] public void A_full_disk_ends_the_recording_and_keeps_it()
    {
        var (r, mic) = Start();
        var ended = new TaskCompletionSource<Exception?>();
        r.Ended += e => ended.TrySetResult(e);
        mic.Hear(2);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref looks) > 0, 5000));   // comes after the write to the disk, which can take a while
        free = 1000;
        mic.Hear(2);
        Assert.True(ended.Task.Wait(5000));
        Assert.IsType<IOException>(ended.Task.Result);
        Assert.Equal(TimeSpan.Zero, r.Left);
        mic.Hear(2);   // dropped
        r.Dispose();
        Assert.InRange(RawWav.Length(r.Path).TotalSeconds, 3.9, 4.1);
    }

    [Fact] public void A_microphone_that_goes_away_is_reported_once_and_stopping_is_not()
    {
        var times = 0;
        var (r, mic) = Start(); r.Ended += _ => times++;
        mic.Hear(1); mic.Unplug(); mic.Unplug();
        Assert.Equal(1, times);
        r.Dispose();
        var (second, other) = Start(); second.Ended += _ => times++;
        second.Dispose(); other.Unplug();
        Assert.Equal(1, times);
    }

    [Fact] public void Ten_seconds_of_exact_silence_count_as_no_sound()
    {
        var (r, mic) = Start();
        mic.Hear(9.5, 0); Assert.False(r.Silent);
        mic.Hear(1, 0); Assert.True(r.Silent);
        mic.Hear(0.2, 1); Assert.False(r.Silent);
        r.Dispose();
    }

    // ---- Stereo ----

    static short Tone(int i, double hz) => (short)(8000 * Math.Sin(2 * Math.PI * hz * i / 44_100));

    [Fact] public void Two_different_channels_are_recorded_and_saved_in_stereo()
    {
        var (r, mic) = Start(channels: 2);
        mic.Hear(3, (i, c) => Tone(i, c == 0 ? 440 : 660));
        Assert.Equal(3, r.Elapsed.TotalSeconds, 3);
        Assert.Equal(30, r.Levels.Length);
        r.Dispose();
        Assert.Equal(3, RawWav.Length(r.Path).TotalSeconds, 3);
        Assert.Equal((2, 44_100), (RawWav.Open(r.Path) is var o ? o.Channels : 0, o.SampleRate)); o.Sound.Dispose();
        store.Save(r.Path, folder, recorder);
        Assert.Equal("3.0 s at 128000 in stereo", File.ReadAllText(Path.Combine(folder, "2026-12-25 1640.m4a")));
    }

    [Theory]
    [InlineData(1, 0)]      // only the left one has sound
    [InlineData(0, 1)]
    [InlineData(1, 1)]      // the same twice
    [InlineData(1, -1)]     // upside down on one side: mixed together it would cancel out
    [InlineData(1, 0.01)]   // a dead channel with a little crosstalk
    public void Two_channels_that_are_really_one_are_saved_as_mono_with_the_sound(double left, double right)
    {
        recorder.Encoding = _ => throw new InvalidOperationException("no encoder");   // saved as .wav, which can be looked into
        var (r, mic) = Start(channels: 2);
        mic.Hear(2, (i, c) => (short)(Tone(i, 440) * (c == 0 ? left : right)));
        r.Dispose();
        store.Save(r.Path, folder, recorder);
        var wav = Path.Combine(folder, "2026-12-25 1640.wav");
        var (sound, _, channels) = RawWav.Open(wav);
        using (sound)
        {
            Assert.Equal(1, channels);
            Assert.Equal(2, RawWav.Length(wav).TotalSeconds, 3);
            var bytes = new byte[sound.Length - RawWav.HeaderSize]; sound.ReadExactly(bytes);
            Assert.InRange(Enumerable.Range(0, bytes.Length / 2).Max(i => (int)BitConverter.ToInt16(bytes, i * 2)), 7900, 8000);
        }
    }

    [Fact] public void A_stereo_recording_cut_off_in_the_middle_of_a_frame_is_saved_whole()
    {
        Directory.CreateDirectory(raw);
        var path = new RecordingStore(raw).New(At, 128_000);
        using (var f = File.Create(path))
        {
            f.Write(RawWav.Header(44_100, 2, 0));
            for (var i = 0; i < 44_100; i++) { f.Write(BitConverter.GetBytes(Tone(i, 440))); f.Write(BitConverter.GetBytes(Tone(i, 660))); }
            f.Write(new byte[3]);
        }
        Assert.Equal("2026-12-25 1640", store.Save(path, folder, recorder));
        Assert.Equal("1.0 s at 128000 in stereo", File.ReadAllText(Path.Combine(folder, "2026-12-25 1640.m4a")));
    }

    [Fact] public void Any_number_of_channels_becomes_two()
    {
        Assert.Equal(new short[] { 5, 5, -7, -7 }, StereoCheck.ToStereo([5, -7], 1));
        Assert.Equal(new short[] { 20, 30 }, StereoCheck.ToStereo([10, 20, 30, 40], 4));
        Assert.Equal(new short[] { 20, 20 }, StereoCheck.ToStereo([10, 20, 30], 3));
        Assert.Equal(new short[] { short.MaxValue, short.MinValue }, StereoCheck.ToStereo([short.MaxValue, short.MinValue, short.MaxValue, short.MinValue], 4));
    }

    [Fact] public void The_log_says_why_a_recording_became_mono()
    {
        static string Of(Func<int, (int L, int R)> sound)
        {
            var check = new StereoCheck();
            check.Add(Enumerable.Range(0, 4800).SelectMany(i => { var (l, r) = sound(i); return new[] { (short)l, (short)r }; }).ToArray());
            return check.Report;
        }
        static int Tone(int i, double hz) => (int)(8000 * Math.Sin(i * hz * 2 * Math.PI / 48_000));
        Assert.Equal("both channels carry the same sound, saved as mono (right against left 0.0 dB, difference silent, sum 3.0 dB)", Of(i => (Tone(i, 400), Tone(i, 400))));
        Assert.StartsWith("only the right channel has sound, saved as mono (right against left only,", Of(i => (0, Tone(i, 400))));
        Assert.StartsWith("only the left channel has sound", Of(i => (Tone(i, 400), 0)));
        Assert.StartsWith("saved in stereo", Of(i => (Tone(i, 400), Tone(i, 700))));
        Assert.Equal("both channels are silent, saved as mono", Of(_ => (0, 0)));
    }

    // ---- Levels ----

    [Fact] public void The_levels_are_the_ones_of_the_settings()
    {
        Assert.Equal("medium", RecordingFormat.LevelOf(new Settings().RecordSampleRate, new Settings().RecordBitRate));
        Assert.Equal("high", RecordingFormat.LevelOf(48_000, 160_000));
        Assert.Equal("low", RecordingFormat.LevelOf(44_100, 96_000));
        Assert.Equal("custom", RecordingFormat.LevelOf(48_000, 96_000));
        Assert.Equal(57, RecordingFormat.MegabytesPerHour(128_000));
        Assert.All(RecordingFormat.Levels, l => { Assert.Contains(l.SampleRate, RecordingFormat.SampleRates); Assert.Contains(l.BitRate, RecordingFormat.BitRates); });
    }

    [Theory]
    [InlineData(64_000L, 96_000)]     // a recording of the watch
    [InlineData(127_904L, 128_000)]
    [InlineData(160_000L, 160_000)]
    [InlineData(320_000L, 192_000)]
    [InlineData(null, 128_000)]
    public void An_edit_keeps_the_bitrate_as_far_as_the_encoder_can(long? has, int encoded) => Assert.Equal(encoded, RecordingFormat.NearestBitRate(has));
}
