using System.IO.Pipes;
using Jotter.Core;
using Jotter.Local;
using Whisper.net.Ggml;
using Xunit;

namespace Jotter.Tests;

/// <summary>The models run in a helper process: when it dies, Jotter goes on. No graphics card or model is needed here.</summary>
public class HostedModelTests
{
    /// <summary>A "helper" on real pipes in this process; dying closes its ends, which is what Jotter sees of a dead process.</summary>
    sealed class FakeHost : IHostLink
    {
        readonly AnonymousPipeServerStream to = new(PipeDirection.Out), from = new(PipeDirection.In);
        readonly AnonymousPipeClientStream input, output;
        public bool Killed;
        public Stream ToHost => to;
        public Stream FromHost => from;

        public FakeHost(Func<HostMessage, byte[], Action, Task<HostMessage>> run, Func<HostCallbacks, Task>? before = null)
        {
            input = new(PipeDirection.In, to.GetClientHandleAsString());
            output = new(PipeDirection.Out, from.GetClientHandleAsString());
            new Thread(() => ModelHost.Serve(input, output, _ => new Engine(run, Kill, before))) { IsBackground = true }.Start();
        }

        public void Kill() { Killed = true; output.Dispose(); input.Dispose(); }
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

    static HostMessage Heard(string text) => new() { Op = "result", Text = text, Model = nameof(GgmlType.Small) };
    static Task<HostMessage> Never => new TaskCompletionSource<HostMessage>().Task;
    static MemoryStream Audio => new([1, 2, 3]);

    static HostedTranscriber Transcriber(HostLauncher launch, WhisperDevice device = WhisperDevice.Auto, List<string>? warnings = null)
        => new(launch, "models", "de", GgmlType.LargeV3Turbo, device: device, onGpuFailed: (w, _) => warnings?.Add(w), cpuModel: GgmlType.Small);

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

    [Fact] public async Task The_helper_leaves_downloads_to_Jotter()
    {
        var fetched = new List<string>();
        var missing = Path.Combine(Path.GetTempPath(), "jotter-missing-" + Guid.NewGuid());
        await using var t = new HostedTranscriber(_ => new FakeHost((_, _, _) => Task.FromResult(Heard("x")),
                calls => calls.Download("https://example.test/m.bin", missing, ProgressKind.DownloadingWhisper, default)),
            "models", "de", GgmlType.Small, download: (url, path, _, _) => { fetched.Add(url + " " + path); return Task.CompletedTask; });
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
}
