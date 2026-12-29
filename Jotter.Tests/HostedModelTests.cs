using Jotter.Core;
using Jotter.Local;

namespace Jotter.Tests;

/// <summary>The models run in a helper process: when it dies, Jotter goes on. No graphics card or model is needed here.</summary>
public class HostedModelTests
{
    /// <summary>A "helper" in this process; dying closes its ends, which is what Jotter sees of a dead process.</summary>
    internal sealed class FakeHost : IHostLink
    {
        readonly MemoryPipe to = new(), from = new();
        public bool Killed;
        public Stream ToHost => to;
        public Stream FromHost => from;

        public FakeHost(Func<HostMessage, byte[], Action, Task<HostMessage>> run, Func<HostCallbacks, Task>? before = null)
            => new Thread(() => ModelHost.Serve(to, from, _ => new Engine(run, Kill, before))) { IsBackground = true }.Start();

        public void Kill() { Killed = true; from.Close(); to.Close(); }
        public void Dispose() => Kill();

        sealed class Engine(Func<HostMessage, byte[], Action, Task<HostMessage>> run, Action die, Func<HostCallbacks, Task>? before) : IModelEngine
        {
            public async Task<HostMessage> RunAsync(HostMessage r, byte[] data, HostCallbacks calls, CancellationToken ct)
            {
                calls.Report(new ProgressInfo(ProgressKind.Transcribing));
                if (before != null) await before(calls);
                return await run(r, data, die).WaitAsync(ct);
            }
            public void Dispose() { }
        }
    }

    static HostMessage Heard(string text) => new() { Op = "result", Text = text, Model = nameof(SpeechModel.Small) };
    static Task<HostMessage> Never => new TaskCompletionSource<HostMessage>().Task;
    static MemoryStream Audio => new([1, 2, 3]);

    static HostedTranscriber Transcriber(HostLauncher launch, WhisperDevice device = WhisperDevice.Auto, List<string>? warnings = null)
        => new(launch, "models", "de", SpeechModel.LargeV3Turbo, device: device, onGpuFailed: (w, _) => warnings?.Add(w), cpuModel: SpeechModel.Small);

    [Fact] public async Task A_helper_that_dies_mid_run_is_replaced_by_one_on_the_CPU()
    {
        var starts = new List<bool>();
        var warnings = new List<string>();
        await using var t = Transcriber(cpuOnly =>
        {
            starts.Add(cpuOnly);
            return new FakeHost((r, data, die) =>
            {
                if (r.Device != WhisperDevice.Cpu) { die(); return Never; }
                return Task.FromResult(Heard($"{data.Length} bytes on the CPU"));
            });
        }, warnings: warnings);

        Assert.Equal("3 bytes on the CPU", await t.TranscribeAsync(Audio));
        Assert.Equal([false, true], starts);
        Assert.Single(warnings);
        // The next recording tries the card again: nothing is remembered.
        Assert.Equal("3 bytes on the CPU", await t.TranscribeAsync(Audio));
        Assert.Equal([false, true, false, true], starts);
    }

    [Theory]
    [InlineData(WhisperDevice.Auto)]
    [InlineData(WhisperDevice.Gpu)]
    [InlineData(WhisperDevice.Cpu)]
    public async Task Without_any_result_it_is_an_error_and_never_no_speech(WhisperDevice device)
    {
        await using var t = Transcriber(_ => new FakeHost((_, _, die) => { die(); return Never; }), device);
        var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => t.TranscribeAsync(Audio));
        Assert.IsNotType<NoSpeechException>(ex);
    }

    [Fact] public async Task After_a_hang_the_card_is_left_alone_for_the_rest_of_the_session()
    {
        var starts = new List<bool>();
        var devices = new List<WhisperDevice>();
        var hosts = new List<FakeHost>();
        var hung = 0;
        await using var t = new HostedTranscriber(cpuOnly =>
        {
            starts.Add(cpuOnly);
            var h = new FakeHost((r, _, _) => { devices.Add(r.Device); return Task.FromResult(Heard("x")); },
                // The helper itself finished the first recording on the CPU and says that the card hung.
                calls => { if (!cpuOnly) calls.GpuFailed("hung", true); return Task.CompletedTask; });
            hosts.Add(h);
            return h;
        }, "models", "de", SpeechModel.LargeV3Turbo, onGpuFailed: (_, h) => { if (h) hung++; }, cpuModel: SpeechModel.Small);

        await t.TranscribeAsync(Audio);
        Assert.True(hosts[0].Killed);   // the hung context goes with its process
        await t.TranscribeAsync(Audio);
        await t.TranscribeAsync(Audio);
        // One helper with the card, then one without it for all that follows: the card is not tried (and waited for) again.
        Assert.Equal([false, true], starts);
        Assert.Equal([WhisperDevice.Auto, WhisperDevice.Cpu, WhisperDevice.Cpu], devices);
        Assert.Equal(1, hung);
    }

    [Theory]
    [InlineData(WhisperDevice.Cpu, true)]
    [InlineData(WhisperDevice.Auto, false)]
    [InlineData(WhisperDevice.Gpu, false)]
    public async Task CPU_only_never_starts_a_helper_that_loads_the_card_runtime(WhisperDevice device, bool cpuOnly)
    {
        var starts = new List<bool>();
        await using var t = Transcriber(c => { starts.Add(c); return new FakeHost((_, _, _) => Task.FromResult(Heard("x"))); }, device);
        await t.TranscribeAsync(Audio);
        Assert.Equal([cpuOnly], starts);
    }

    [Fact] public async Task A_run_that_did_not_finish_in_time_ends_its_helper()
    {
        var hosts = new List<FakeHost>();
        var calls = 0;
        await using var t = Transcriber(_ =>
        {
            var h = new FakeHost((_, _, _) => calls++ == 0 ? Task.FromException<HostMessage>(new TimeoutException("No result after 60 seconds.")) : Task.FromResult(Heard("again")));
            hosts.Add(h);
            return h;
        }, WhisperDevice.Gpu);
        var ex = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => t.TranscribeAsync(Audio));
        Assert.Contains("60 seconds", ex.Message);
        Assert.True(hosts[0].Killed);   // native code may still run in it
        Assert.Equal("again", await t.TranscribeAsync(Audio));
        Assert.Equal(2, hosts.Count);
    }

    [Fact] public async Task A_talk_that_breaks_off_in_the_middle_never_leaves_its_helper_for_the_next_recording()
    {
        var hosts = new List<FakeHost>();
        var asked = 0;
        await using var t = new HostedTranscriber(_ =>
        {
            var h = new FakeHost((_, _, _) => Task.FromResult(Heard("x")),
                async calls => { if (asked++ == 0) await calls.AskRepair("ggml-Small.bin", "damaged"); });
            hosts.Add(h);
            return h;
        }, "models", "de", SpeechModel.Small, askRepair: (_, _) => throw new InvalidOperationException("The window is gone."), device: WhisperDevice.Cpu);

        await Assert.ThrowsAsync<InvalidOperationException>(() => t.TranscribeAsync(Audio));
        Assert.True(hosts[0].Killed);   // it still waits for the answer
        Assert.Equal("x", await t.TranscribeAsync(Audio));
        Assert.Equal(2, hosts.Count);
    }

    [Fact] public async Task After_Jotter_released_the_model_no_helper_is_started_for_a_run_that_was_still_going()
    {
        var starts = 0;
        var t = Transcriber(_ => { starts++; return new FakeHost((_, _, _) => Never); });
        var run = t.TranscribeAsync(Audio);
        await Task.Delay(100);
        await t.DisposeAsync();
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => run);
        Assert.Equal(1, starts);   // no second helper "on the CPU": the first one did not crash
        await Assert.ThrowsAsync<ObjectDisposedException>(() => t.TranscribeAsync(Audio));
    }

    [Fact] public void The_CPU_gets_time_for_the_big_models_too()
    {
        // Measured on a 4-core CPU: medium and turbo take 5 to 11 times the length of the recording, small 1 to 1.5 times.
        var hour = 3600.0;
        Assert.True(WhisperTranscriber.Limit(gpu: false, hour, SpeechModel.Medium) > TimeSpan.FromHours(22));
        Assert.True(WhisperTranscriber.Limit(gpu: false, hour, SpeechModel.LargeV3Turbo) > TimeSpan.FromHours(22));
        Assert.Equal(TimeSpan.FromSeconds(300 + 10 * hour), WhisperTranscriber.Limit(gpu: false, hour, SpeechModel.Small));
        Assert.Equal(TimeSpan.FromSeconds(60 + 2 * hour), WhisperTranscriber.Limit(gpu: true, hour, SpeechModel.LargeV3Turbo));
    }

    [Fact] public async Task Cancelling_ends_the_run_and_keeps_the_helper()
    {
        var hosts = new List<FakeHost>();
        var calls = 0;
        using var cancel = new CancellationTokenSource(200);
        await using var t = Transcriber(_ =>
        {
            var h = new FakeHost((_, _, _) => calls++ == 0 ? Never : Task.FromResult(Heard("again")));
            hosts.Add(h);
            return h;
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t.TranscribeAsync(Audio, cancel.Token));
        Assert.Equal("again", await t.TranscribeAsync(Audio));
        Assert.False(Assert.Single(hosts).Killed);
    }

    [Fact] public async Task Cancelling_a_download_is_a_cancel_and_the_next_run_asks_for_it_again()
    {
        var hosts = 0;
        var downloads = 0;
        var missing = Path.Combine(Path.GetTempPath(), "jotter-missing-" + Guid.NewGuid());
        using var cancel = new CancellationTokenSource();
        await using var t = new HostedTranscriber(_ => { hosts++; return new FakeHost((_, _, _) => Task.FromResult(Heard("x")),
                calls => calls.Download("https://example.test/m.bin", missing, ProgressKind.DownloadingWhisper, default)); },
            "models", "de", SpeechModel.Small, download: async (_, _, _, ct) => { if (downloads++ == 0) { cancel.Cancel(); await Task.Delay(Timeout.Infinite, ct); } });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t.TranscribeAsync(Audio, cancel.Token));
        Assert.False(t.Failed);
        Assert.Equal("x", await t.TranscribeAsync(Audio));
        Assert.Equal((2, 1), (downloads, hosts));
    }

    [Fact] public async Task The_helper_leaves_downloads_to_Jotter()
    {
        var fetched = new List<string>();
        var missing = Path.Combine(Path.GetTempPath(), "jotter-missing-" + Guid.NewGuid());
        await using var t = new HostedTranscriber(_ => new FakeHost((_, _, _) => Task.FromResult(Heard("x")),
                calls => calls.Download("https://example.test/m.bin", missing, ProgressKind.DownloadingWhisper, default)),
            "models", "de", SpeechModel.Small, download: (url, path, _, _) => { fetched.Add(url + " " + path); return Task.CompletedTask; });
        Assert.Equal("x", await t.TranscribeAsync(Audio));
        Assert.Equal(["https://example.test/m.bin " + missing], fetched);
    }

    [Fact] public async Task Releasing_the_model_ends_the_helper()
    {
        FakeHost? host = null;
        var t = Transcriber(_ => host = new FakeHost((_, _, _) => Task.FromResult(Heard("x"))));
        await t.TranscribeAsync(Audio);
        Assert.True(t.Loaded);
        await t.DisposeAsync();
        Assert.True(host!.Killed);
        Assert.False(t.Loaded);
    }

    [Fact] public async Task The_title_model_dying_twice_gives_the_simple_title()
    {
        var starts = 0;
        using var llm = new HostedLlm(_ => { starts++; return new FakeHost((_, _, die) => { die(); return Never; }); }, "models");
        const string text = "Morgen den Zahnarzt anrufen und den Termin verschieben.";
        Assert.Equal(new HeuristicTitleGenerator().Generate(text), await llm.GenerateAsync(text));
        Assert.Equal(2, starts);
    }

    [Fact] public async Task The_title_model_reports_where_it_really_runs()
    {
        // Asked for the card, but the helper says it loaded on the CPU (the card was too full).
        using var llm = new HostedLlm(_ => new FakeHost((_, _, _) => Task.FromResult(new HostMessage { Op = "result", Text = "Zahnarzt anrufen", UsingGpu = false })), "models");
        Assert.True(llm.OnGpu);
        await llm.GenerateAsync("Morgen den Zahnarzt anrufen und den Termin verschieben.");
        Assert.False(llm.OnGpu);

        using var onCard = new HostedLlm(_ => new FakeHost((_, _, _) => Task.FromResult(new HostMessage { Op = "result", Text = "Zahnarzt anrufen", UsingGpu = true })), "models");
        await onCard.GenerateAsync("Morgen den Zahnarzt anrufen und den Termin verschieben.");
        Assert.True(onCard.OnGpu);

        using var cpu = new HostedLlm(_ => new FakeHost((_, _, _) => Task.FromResult(new HostMessage { Op = "result", Text = "x" })), "models", useGpu: false);
        Assert.False(cpu.OnGpu);
    }

    const string Note = "Morgen den Zahnarzt anrufen und den Termin verschieben.";
    static HostMessage Titled => new() { Op = "result", Text = "Zahnarzt anrufen", UsingGpu = true };

    [Fact] public async Task On_a_small_card_each_model_leaves_before_the_other_one_is_loaded()
    {
        var log = new List<string>();
        FakeHost? speechHost = null, textHost = null;
        HostedTranscriber? speech = null; HostedLlm? text = null;
        speech = new HostedTranscriber(_ => { Assert.NotEqual(false, textHost?.Killed); log.Add("speech starts"); return speechHost = new FakeHost((_, _, _) => Task.FromResult(Heard("x") with { UsingGpu = true })); },
            "models", "de", SpeechModel.LargeV3Turbo, device: WhisperDevice.Gpu, makeRoom: () => text!.UnloadAsync());
        text = new HostedLlm(_ => { Assert.NotEqual(false, speechHost?.Killed); log.Add("text starts"); return textHost = new FakeHost((_, _, _) => Task.FromResult(Titled)); },
            "models", makeRoom: () => speech.UnloadAsync());

        await speech.TranscribeAsync(Audio);
        await speech.TranscribeAsync(Audio);   // still loaded: nothing is moved
        Assert.Equal("Zahnarzt anrufen", await text.GenerateAsync(Note));
        Assert.False(speech.Loaded);
        await text.GenerateAsync(Note);        // still loaded
        await speech.TranscribeAsync(Audio);
        Assert.True(speech.Loaded && speech.UsingGpu);
        await text.GenerateAsync(Note);
        Assert.Equal(["speech starts", "text starts", "speech starts", "text starts"], log);
        await speech.DisposeAsync(); text.Dispose();
    }

    [Fact] public async Task Models_that_do_not_use_the_card_ask_nobody_to_leave_it()
    {
        var asked = 0;
        await using var speech = new HostedTranscriber(_ => new FakeHost((_, _, _) => Task.FromResult(Heard("x"))), "models", "de", SpeechModel.Small,
            device: WhisperDevice.Cpu, makeRoom: () => { asked++; return Task.CompletedTask; });
        using var text = new HostedLlm(_ => new FakeHost((_, _, _) => Task.FromResult(new HostMessage { Op = "result", Text = "x" })), "models", useGpu: false,
            makeRoom: () => { asked++; return Task.CompletedTask; });
        await speech.TranscribeAsync(Audio);
        await text.GenerateAsync(Note);
        Assert.Equal(0, asked);
    }

    [Fact] public async Task Unloading_waits_for_the_run_that_is_going_on()
    {
        var second = new TaskCompletionSource<HostMessage>();
        var runs = 0;
        FakeHost? host = null;
        await using var speech = Transcriber(_ => host = new FakeHost((_, _, _) => ++runs == 1 ? Task.FromResult(Heard("one")) : second.Task));
        await speech.TranscribeAsync(Audio);
        var running = speech.TranscribeAsync(Audio);
        while (runs < 2) await Task.Delay(10);
        var unload = speech.UnloadAsync();
        await Task.Delay(200);
        Assert.False(unload.IsCompleted);
        Assert.False(host!.Killed);
        second.SetResult(Heard("two"));
        Assert.Equal("two", await running);
        await unload;
        Assert.True(host.Killed);
        Assert.False(speech.Loaded);
    }

    [Fact] public async Task Graphics_card_only_never_starts_the_title_model_on_the_CPU()
    {
        var starts = new List<bool>(); var why = new List<string>();
        using var text = new HostedLlm(cpuOnly => { starts.Add(cpuOnly); return new FakeHost((_, _, die) => { die(); return Never; }); }, "models",
            gpuOnly: true, onNoCard: why.Add);
        Assert.Equal(new HeuristicTitleGenerator().Generate(Note), await text.GenerateAsync(Note));
        Assert.Equal([false], starts);   // no second helper without the card
        Assert.Single(why);
        Assert.False(text.Failed);       // the next note tries the card again
        await text.GenerateAsync(Note);
        Assert.Equal([false, false], starts);
    }

    [Fact] public async Task A_full_card_gives_the_simple_title_and_the_next_note_asks_for_room_again()
    {
        var full = true; var asked = 0; var why = new List<string>(); var devices = new List<WhisperDevice>();
        using var text = new HostedLlm(_ => new FakeHost((r, _, _) =>
        {
            lock (devices) devices.Add(r.Device);
            return Task.FromResult(full ? new HostMessage { Op = "result", Kind = HostedLlm.NoRoom } : Titled);
        }), "models", makeRoom: () => { asked++; return Task.CompletedTask; }, gpuOnly: true, onNoCard: why.Add);
        Assert.Equal(new HeuristicTitleGenerator().Generate(Note), await text.GenerateAsync(Note));
        Assert.Single(why);
        full = false;
        Assert.Equal("Zahnarzt anrufen", await text.GenerateAsync(Note));
        await text.GenerateAsync(Note);
        Assert.Equal(2, asked);          // not loaded after the full card, loaded after the second
        Assert.All(devices, d => Assert.Equal(WhisperDevice.Gpu, d));
        Assert.Single(why);
    }

    [Fact] public async Task The_title_model_reports_how_long_an_answer_took_and_whether_it_had_to_load()
    {
        var timed = new List<(bool Card, bool Loading)>();
        using var text = new HostedLlm(_ => new FakeHost((_, _, _) => Task.FromResult(Titled)), "models", onTimed: (card, loading, s) => { Assert.True(s > 0); timed.Add((card, loading)); });
        await text.GenerateAsync(Note);
        await text.GenerateAsync(Note);
        Assert.Equal([(true, true), (true, false)], timed);
    }

    [Fact] public async Task The_title_model_is_loaded_ahead_once_and_the_title_uses_that_helper()
    {
        var dir = Path.Combine(Path.GetTempPath(), "jotter-preload-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try
        {
            var ops = new List<string>();
            var starts = 0;
            var warmed = new TaskCompletionSource();
            using var text = new HostedLlm(_ =>
            {
                starts++;
                return new FakeHost((r, _, _) =>
                {
                    lock (ops) ops.Add(r.Op);
                    if (r.Op == "warm") warmed.TrySetResult();
                    return Task.FromResult(r.Op == "warm" ? new HostMessage { Op = "result" } : new HostMessage { Op = "result", Text = "Zahnarzt anrufen" });
                });
            }, dir, useGpu: false);

            text.Preload();   // the file is not there: nothing happens, the first title fetches it
            await Task.Delay(100);
            Assert.Equal(0, starts);

            File.WriteAllText(Path.Combine(dir, LocalLlm.ModelFile), "");
            text.Preload(); text.Preload();
            await warmed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("Zahnarzt anrufen", await text.GenerateAsync(Note));
            text.Preload();   // loaded: nothing to do
            await text.GenerateAsync(Note);
            Assert.Equal(["warm", "ask", "ask"], ops);
            Assert.Equal(1, starts);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact] public async Task The_speech_model_says_when_a_run_starts()
    {
        var runs = 0;
        await using var speech = new HostedTranscriber(_ => new FakeHost((_, _, _) => Task.FromResult(Heard("x"))), "models", "de", SpeechModel.Small, onRun: () => runs++);
        await speech.TranscribeAsync(Audio);
        await speech.TranscribeAsync(Audio);
        Assert.Equal(2, runs);
    }
}

/// <summary>
/// A pipe in memory: reading waits for data, and returns nothing once it is closed. Real anonymous pipes cannot be used
/// with both ends in one process: on Linux they would share and twice close the same file descriptors.
/// </summary>
sealed class MemoryPipe : Stream
{
    readonly Queue<byte> buffer = new();
    bool closed;

    public override void Write(byte[] bytes, int offset, int count)
    {
        lock (buffer)
        {
            if (closed) throw new IOException("The pipe is closed.");
            for (var i = 0; i < count; i++) buffer.Enqueue(bytes[offset + i]);
            Monitor.PulseAll(buffer);
        }
    }

    public override int Read(byte[] bytes, int offset, int count)
    {
        lock (buffer)
        {
            while (buffer.Count == 0 && !closed) Monitor.Wait(buffer);
            var n = Math.Min(count, buffer.Count);
            for (var i = 0; i < n; i++) bytes[offset + i] = buffer.Dequeue();
            return n;
        }
    }

    protected override void Dispose(bool disposing) { lock (buffer) { closed = true; Monitor.PulseAll(buffer); } }
    public override void Flush() { }
    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
