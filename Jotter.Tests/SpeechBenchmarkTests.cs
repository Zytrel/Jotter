using Jotter.Core;
using Jotter.Desktop;
using Jotter.Local;

namespace Jotter.Tests;

/// <summary>The benchmark of the speech models, with helpers in this process and model files that are only as long as real ones.</summary>
public class SpeechBenchmarkTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-benchmark").FullName;
    public void Dispose() => Directory.Delete(dir, true);

    static readonly GpuInfo Card = new("NVIDIA GeForce GTX 970", 4096);
    static readonly WhisperModelInfo Tiny = WhisperModels.Get("tiny"), Base = WhisperModels.Get("base"), Large = WhisperModels.Get("large-v3");

    void Has(params WhisperModelInfo[] models)
    {
        foreach (var m in models)
            using (var f = File.Create(Path.Combine(dir, WhisperTranscriber.FileName(m.Type)))) f.SetLength(WhisperTranscriber.MinBytes(m.Type));
    }

    sealed class Backend(bool room = true) : IGpuBackend
    {
        public string Name => "test";
        public string? FindProblem() => null;
        public bool IsLoadedRuntime(string loadedLibrary) => true;
        public bool PreferCpu(GpuInfo? gpu) => false;
        public bool HasRoom(long neededMb) => room;
        public void PrepareTextModel() { }
    }

    static HostMessage Heard(HostMessage r, bool onCard) => new() { Op = "result", Text = "Der Amazonas ist breit.", Model = r.Model, UsingGpu = onCard };

    async Task<List<(string Id, WhisperDevice Device, BenchmarkState State)>> Run(HostLauncher launch, IReadOnlyList<WhisperDevice> devices, bool room = true, GpuInfo? card = null, double patience = 30, CancellationToken ct = default)
    {
        var steps = new List<(string, WhisperDevice, BenchmarkState)>();
        await new SpeechBenchmark(launch, new Backend(room), card ?? Card, dir, TimeSpan.FromSeconds(patience)).RunAsync(WhisperModels.All, devices, (m, d, r) => steps.Add((m.Id, d, r.State)), ct);
        return steps;
    }

    [Fact] public void The_sample_is_speech_of_just_under_30_seconds() => Assert.InRange(SpeechBenchmark.SampleSeconds, 25, 29.9);

    [Fact] public async Task Only_downloaded_models_are_measured_each_in_its_own_helper()
    {
        Has(Tiny, Base);
        var asked = new List<(string?, WhisperDevice, int)>();
        var hosts = new List<HostedModelTests.FakeHost>();
        var steps = await Run(_ =>
        {
            var h = new HostedModelTests.FakeHost((r, data, _) => { asked.Add((r.Model, r.Device, data.Length)); return Task.FromResult(Heard(r, r.Device == WhisperDevice.Gpu)); });
            hosts.Add(h);
            return h;
        }, [WhisperDevice.Gpu, WhisperDevice.Cpu]);

        Assert.Equal([("tiny", WhisperDevice.Gpu), ("base", WhisperDevice.Gpu), ("tiny", WhisperDevice.Cpu), ("base", WhisperDevice.Cpu)],
            steps.Where(s => s.State == BenchmarkState.Done).Select(s => (s.Id, s.Device)));
        // On the card the first run is a warm-up; "Gpu" and "Cpu" mean that neither falls back to the other.
        Assert.Equal(["Tiny", "Tiny", "Base", "Base", "Tiny", "Base"], asked.Select(a => a.Item1));
        Assert.All(asked, a => Assert.True(a.Item3 > 800_000));
        Assert.Equal(4, hosts.Count);
        Assert.All(hosts, h => Assert.True(h.Killed));
    }

    [Fact] public async Task A_helper_that_dies_is_a_failed_model_and_the_next_one_is_measured()
    {
        Has(Tiny, Base);
        var steps = await Run(_ => new HostedModelTests.FakeHost((r, _, die) =>
        {
            if (r.Model == "Tiny") { die(); return new TaskCompletionSource<HostMessage>().Task; }
            return Task.FromResult(Heard(r, true));
        }), [WhisperDevice.Gpu]);
        Assert.Equal([("tiny", BenchmarkState.Failed), ("base", BenchmarkState.Done)], steps.Where(s => s.State is BenchmarkState.Failed or BenchmarkState.Done).Select(s => (s.Id, s.State)));
    }

    [Fact] public async Task A_run_on_the_CPU_is_no_result_for_the_card()
    {
        Has(Tiny);
        var steps = await Run(_ => new HostedModelTests.FakeHost((r, _, _) => Task.FromResult(Heard(r, onCard: false))), [WhisperDevice.Gpu]);
        Assert.Equal(BenchmarkState.Failed, steps[^1].State);
    }

    [Fact] public async Task A_card_that_is_too_small_or_too_full_is_left_alone()
    {
        Has(Tiny);
        HostLauncher none = _ => throw new Xunit.Sdk.XunitException("No helper may start.");
        Assert.Equal([("tiny", WhisperDevice.Gpu, BenchmarkState.TooBig)], await Run(none, [WhisperDevice.Gpu], card: new("Old card", 1024)));
        Assert.Equal([("tiny", WhisperDevice.Gpu, BenchmarkState.NoRoom)], await Run(none, [WhisperDevice.Gpu], room: false));
    }

    [Fact] public async Task A_model_that_takes_too_long_is_stopped()
    {
        Has(Tiny, Base);
        var steps = await Run(_ => new HostedModelTests.FakeHost((r, _, _) => r.Model == "Tiny" ? new TaskCompletionSource<HostMessage>().Task : Task.FromResult(Heard(r, false))), [WhisperDevice.Cpu], patience: 0.3);
        Assert.Contains(("tiny", WhisperDevice.Cpu, BenchmarkState.Slow), steps);
        Assert.Contains(("base", WhisperDevice.Cpu, BenchmarkState.Done), steps);
    }

    [Fact] public async Task Cancel_ends_it_and_the_helper()
    {
        Has(Tiny, Base);
        using var cancel = new CancellationTokenSource(300);
        var hosts = new List<HostedModelTests.FakeHost>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Run(_ =>
        {
            var h = new HostedModelTests.FakeHost((_, _, _) => new TaskCompletionSource<HostMessage>().Task);
            hosts.Add(h);
            return h;
        }, [WhisperDevice.Cpu], ct: cancel.Token));
        Assert.True(Assert.Single(hosts).Killed);
    }

    [Fact] public void Large_v3_fits_cards_from_6_GB_and_is_only_taken_by_choice()
    {
        Assert.False(WhisperModels.Fits(SpeechModel.LargeV3, 4096));
        Assert.True(WhisperModels.Fits(SpeechModel.LargeV3, 6144));
        Assert.True(WhisperModels.Fits(SpeechModel.LargeV3Turbo, 4096));
        Assert.True(WhisperModels.Fits(SpeechModel.LargeV3, null));
        // With the title model next to it, it needs an 8 GB card.
        Assert.False(WhisperModels.FitsWithTextModel("large-v3", 6144));
        Assert.True(WhisperModels.FitsWithTextModel("large-v3", 8192));
        Assert.True(WhisperModels.FitsWithTextModel("large-v3-turbo", 6144));
        Assert.True(WhisperModels.FitsWithTextModel("large-v3", null));
        foreach (var mb in new long?[] { null, 4096, 8192, 24576 }) Assert.NotEqual("large-v3", WhisperModels.Recommend("NVIDIA GeForce RTX 4090", mb));
        Assert.Contains(SettingsForm.SpeechModels, m => m.Code == "large-v3");
    }

    // ---- The window without its controls ----

    BenchmarkForm Form(RunBenchmark run, string device = "auto", GpuInfo? card = null) => new(dir, card, device, run);
    static readonly RunBenchmark Never = (_, _, _, _) => throw new Xunit.Sdk.XunitException("Nothing may run.");

    [Fact] public void The_device_of_the_settings_decides_what_is_measured()
    {
        Assert.Equal([WhisperDevice.Gpu, WhisperDevice.Cpu], Form(Never, "auto", Card).Devices);
        Assert.Equal([WhisperDevice.Cpu], Form(Never, "auto").Devices);
        Assert.Equal([WhisperDevice.Gpu], Form(Never, "gpu", Card).Devices);
        Assert.Equal([WhisperDevice.Cpu], Form(Never, "cpu", Card).Devices);
    }

    [Fact] public void Before_a_run_the_cells_say_what_is_missing_or_too_big()
    {
        Has(Tiny);
        var f = Form(Never, "auto", Card);
        Assert.Equal("–", f.Cell(Tiny, WhisperDevice.Gpu).Text);
        Assert.Equal(Strings.Get("BenchmarkMissing"), f.Cell(Base, WhisperDevice.Gpu).Text);
        Assert.Equal(Strings.Get("BenchmarkTooBig"), f.Cell(Large, WhisperDevice.Gpu).Text);
        Assert.Equal(Strings.Get("BenchmarkMissing"), f.Cell(Large, WhisperDevice.Cpu).Text);
        Assert.False(f.Offered(Tiny));
        Assert.True(f.Offered(Base));
        Assert.True(f.Offered(Large));                              // the CPU can take it
        Assert.False(Form(Never, "gpu", Card).Offered(Large));      // here nothing can
        Assert.Equal(("Large v3", "3.1 GB", "75 MB"), (BenchmarkForm.NameOf(Large), BenchmarkForm.SizeOf(Large), BenchmarkForm.SizeOf(Tiny)));
    }

    [Fact] public async Task The_time_is_shown_for_a_minute_of_speech()
    {
        Has(Tiny, Base);
        var shown = new List<string>();
        var f = Form((models, devices, report, _) =>
        {
            Assert.Equal([Tiny, Base], models);
            report(Tiny, WhisperDevice.Gpu, new(BenchmarkState.Running));
            report(Tiny, WhisperDevice.Gpu, new(BenchmarkState.Done, SpeechBenchmark.SampleSeconds / 10, 12.4, 2150));
            report(Tiny, WhisperDevice.Cpu, new(BenchmarkState.Slow));
            report(Base, WhisperDevice.Gpu, new(BenchmarkState.Loading));   // cancelled here
            return Task.FromResult(true);
        }, card: Card);
        Assert.Null(await f.RunAsync(() => shown.Add(f.Cell(Tiny, WhisperDevice.Gpu).Text), default));
        Assert.Equal([Strings.Get("BenchmarkWaiting"), Strings.Get("BenchmarkRunning"), "6.0 s"], shown.Distinct());
        Assert.Equal(new BenchmarkCell("6.0 s", "loading 12 s · 2.1 GB video memory", true), f.Cell(Tiny, WhisperDevice.Gpu));
        Assert.Equal("over 2 min", f.Cell(Tiny, WhisperDevice.Cpu).Text);
        Assert.Equal("–", f.Cell(Base, WhisperDevice.Gpu).Text);
    }

    [Fact] public async Task Without_models_or_during_a_run_it_says_why_nothing_happens()
    {
        Assert.Equal(Strings.Get("BenchmarkNothing"), await Form(Never).RunAsync(() => { }, default));
        Has(Tiny);
        Assert.Equal(Strings.Get("BenchmarkBusy"), await Form((_, _, _, _) => Task.FromResult(false)).RunAsync(() => { }, default));
    }
}
