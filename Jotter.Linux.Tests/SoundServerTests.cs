using System.Diagnostics;
using Jotter.Core;

namespace Jotter.Linux.Tests;

/// <summary>A sound server of its own, without a sound card: what its loudspeaker plays, its microphone hears.</summary>
public sealed class SoundServer : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-sound-").FullName;
    readonly Process server;
    public string Address => "unix:" + Path.Combine(dir, "s");

    public SoundServer()
    {
        server = Start("pulseaudio", "-n", "--daemonize=no", "--exit-idle-time=-1", "--disable-shm", "--use-pid-file=no", "--log-level=error",
            "-L", $"module-native-protocol-unix socket={dir}/s auth-anonymous=1",
            "-L", "module-null-sink sink_name=speaker channels=2 rate=44100 norewinds=1",
            "-L", "module-remap-source master=speaker.monitor source_name=mic channels=1 channel_map=mono master_channel_map=mono source_properties=device.description=Testmikrofon");
        Pulse.Server = Address;
        for (var clock = Stopwatch.StartNew(); ; Thread.Sleep(50))
            try { using var c = new PulseConnection(); if (c.Sources().All.Count >= 2) break; }
            catch (IOException) when (clock.Elapsed.TotalSeconds < 10 && !server.HasExited) { }
        Run("set-default-source", "mic");
    }

    Process Start(string program, params string[] args)
    {
        var start = new ProcessStartInfo(program);
        foreach (var a in args) start.ArgumentList.Add(a);
        start.Environment["HOME"] = dir; start.Environment["XDG_RUNTIME_DIR"] = dir; start.Environment["PULSE_SERVER"] = Address;
        start.Environment.Remove("DBUS_SESSION_BUS_ADDRESS");
        return Process.Start(start)!;
    }

    public void Run(params string[] args) { using var p = Start("pactl", args); p.WaitForExit(); Assert.Equal(0, p.ExitCode); }

    public void Dispose()
    {
        Pulse.Server = null;
        if (!server.HasExited) server.Kill();
        server.WaitForExit();
        Directory.Delete(dir, recursive: true);
    }
}

public sealed class SoundServerTests(SoundServer server) : InFolder, IClassFixture<SoundServer>
{
    string Tones()
    {
        // Each second has a tone of its own, so what is heard says the place.
        var sound = new float[Sounds.Rate * 6];
        for (var i = 0; i < sound.Length; i++) sound[i] = 0.4f * (float)Math.Sin(2 * Math.PI * (400 + 200 * (i / Sounds.Rate)) * i / Sounds.Rate);
        Sounds.Save(At("tones.wav"), sound);
        return At("tones.wav");
    }

    [Fact] public async Task Plays_to_the_end_and_the_position_goes_along()
    {
        using var p = new PulsePlayer().Open(Tones());
        Assert.Equal(6, p.Duration.TotalSeconds, 0.05);
        var stopped = 0;
        p.Stopped += () => Interlocked.Increment(ref stopped);
        Assert.Equal(TimeSpan.Zero, p.Position);
        p.Position = TimeSpan.FromSeconds(4);
        Assert.Equal(4, p.Position.TotalSeconds, 0.01);
        var clock = Stopwatch.StartNew();
        p.Play();
        await Sounds.Until(() => p.Position.TotalSeconds > 4.5, "half a second is played");
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.4, 1.5);
        await Sounds.Until(() => stopped > 0, "the end");
        Assert.InRange(clock.Elapsed.TotalSeconds, 1.8, 3.5);
        Assert.InRange(p.Position.TotalSeconds, 5.7, 6.01);
        await Task.Delay(100);
        Assert.Equal(1, stopped);
    }

    [Fact] public async Task Jumping_back_while_it_plays_and_stopping()
    {
        using var p = new PulsePlayer().Open(Tones());
        var stopped = 0;
        p.Stopped += () => Interlocked.Increment(ref stopped);
        p.Play();
        await Sounds.Until(() => p.Position.TotalSeconds > 0.3, "it plays");
        p.Position = TimeSpan.FromSeconds(3);
        Assert.InRange(p.Position.TotalSeconds, 2.95, 3.2);
        p.Position = TimeSpan.FromSeconds(1);
        await Sounds.Until(() => p.Position.TotalSeconds > 1.3, "it goes on from there");
        Assert.InRange(p.Position.TotalSeconds, 1.3, 2);
        p.Stop();
        await Sounds.Until(() => stopped == 1, "it stopped");
    }

    [Fact] public async Task Silence_is_left_out_and_double_speed_takes_half_the_time()
    {
        using var p = new PulsePlayer().Open(Tones(), 2);
        p.Skips = [new Pause(1000, 5000)];   // milliseconds
        var clock = Stopwatch.StartNew();
        var end = new TaskCompletionSource();
        p.Stopped += () => end.TrySetResult();
        p.Play();
        await end.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.8, 1.9);   // two seconds of sound are left, heard in one
        Assert.InRange(p.Position.TotalSeconds, 5.6, 6.01);
    }

    [Fact] public async Task Closing_from_the_end_does_not_hang()
    {
        var p = new PulsePlayer().Open(Tones());
        p.Position = TimeSpan.FromSeconds(5.8);
        var closed = new TaskCompletionSource();
        p.Stopped += () => { p.Dispose(); closed.TrySetResult(); };
        p.Play();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        p.Dispose();
        new PulsePlayer().Open(Tones()).Dispose();   // never played
    }

    [Fact] public void Only_real_microphones_are_listed()
    {
        var r = new PulseRecorder();
        var (standard, all) = r.Microphones();
        Assert.Equal("Testmikrofon", standard);
        Assert.Equal(new Microphone("mic", "Testmikrofon"), Assert.Single(all));
        Assert.True(r.HasMicrophone());
        Assert.Throws<IOException>(() => r.Open("another one", 44100));
    }

    [Fact] public async Task Records_what_is_played_and_saves_it_as_m4a()
    {
        var r = new PulseRecorder();
        using var p = new PulsePlayer().Open(Tones());
        p.Play();
        await Sounds.Until(() => p.Position.TotalSeconds > 0.2, "it plays");
        var raw = At("raw.wav");
        using (var session = new RecordingSession(r.Open("", 48000), raw, 48000, DateTime.Now, () => long.MaxValue))
        {
            await Sounds.Until(() => session.Elapsed.TotalSeconds > 2.5, "two and a half seconds are recorded");
            Assert.Contains(session.Levels, l => l > 0.3);
            Assert.False(session.HasEnded);
        }
        r.EncodeM4a(raw, At("done.m4a"), 128_000);
        var i = Ffmpeg.Read(At("done.m4a"));
        Assert.Equal((48000, 1, "AAC"), (i.SampleRate, i.Channels, i.Codec));
        Assert.Equal(RawWav.Length(raw).TotalSeconds, i.Length.TotalSeconds, 0.1);
        var sound = Sounds.Load(At("done.m4a"));
        Assert.True(Sounds.Tone(sound, 600, 48000) > 0.05, "the tone of the second second is in it");
    }

    [Fact] public async Task A_microphone_that_goes_away_ends_the_recording()
    {
        server.Run("load-module", "module-remap-source", "master=speaker.monitor", "source_name=usb", "source_properties=device.description=USB");
        var r = new PulseRecorder();
        var changes = 0;
        using var watch = r.WatchMicrophones(() => Interlocked.Increment(ref changes));
        Assert.Equal(2, r.Microphones().All.Count);
        using var mic = r.Open("usb", 44100);
        Assert.Equal(2, mic.Channels);
        int heard = 0; var ended = new TaskCompletionSource<Exception?>();
        mic.Data += d => heard += d.Length;
        mic.Ended += ex => ended.TrySetResult(ex);
        mic.Start();
        await Sounds.Until(() => heard > 0, "sound comes");
        server.Run("unload-module", "module-remap-source");   // both of them
        Assert.NotNull(await ended.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        await Sounds.Until(() => changes > 0, "the change was told");
        Assert.False(r.HasMicrophone());
        server.Run("load-module", "module-remap-source", "master=speaker.monitor", "source_name=mic", "channels=1", "channel_map=mono", "master_channel_map=mono", "source_properties=device.description=Testmikrofon");
        server.Run("set-default-source", "mic");
    }

    [Fact] public void Without_a_sound_server_there_is_no_microphone()
    {
        Pulse.Server = "unix:" + At("nobody");
        try
        {
            Assert.False(new PulseRecorder().HasMicrophone());
            Assert.Throws<IOException>(() => new PulsePlayer().Open(Tones()));
        }
        finally { Pulse.Server = server.Address; }
    }
}
