using System.Diagnostics;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>How far the measuring of one model on one device is, or how it ended.</summary>
public enum BenchmarkState
{
    Waiting, Loading, Running, Done,
    /// <summary>Took longer than <see cref="SpeechBenchmark.Patience"/>: stopped.</summary>
    Slow,
    /// <summary>The graphics card is too small for the model.</summary>
    TooBig,
    /// <summary>The card is big enough, but other programs hold too much of its memory right now.</summary>
    NoRoom,
    Failed
}

/// <param name="Seconds">What the model took for the sample.</param>
/// <param name="LoadSeconds">What loading the model took.</param>
/// <param name="VideoMb">Video memory it held; null when that cannot be read, or on the CPU.</param>
public sealed record BenchmarkResult(BenchmarkState State, double Seconds = 0, double LoadSeconds = 0, long? VideoMb = null);

/// <summary>
/// Measures how fast the speech models are on this PC. Every model hears the same short sample in a helper process of its own, the
/// way recordings are transcribed, so a model that brings the graphics driver down ends its helper and not Jotter. Only the speed is
/// measured: a few sentences say nothing about how accurate a model is. Nothing is downloaded.
/// </summary>
/// <param name="card">The graphics card; null when none was found.</param>
/// <param name="patience">Instead of <see cref="Patience"/> (tests).</param>
public sealed class SpeechBenchmark(HostLauncher launch, IGpuBackend gpu, GpuInfo? card, string modelsDir, TimeSpan? patience = null)
{
    /// <summary>A run is stopped after this time: a model that takes more than twice the length of the speech is of no use there.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    /// <summary>German speech from Google's FLEURS, 28 s: just under the 30 s that Whisper always works on at a time.</summary>
    static readonly byte[] Sample = ReadSample();
    public static double SampleSeconds => WhisperTranscriber.Seconds(Sample.Length);

    static byte[] ReadSample()
    {
        using var from = typeof(SpeechBenchmark).Assembly.GetManifestResourceStream("benchmark-de.wav")!;
        using var to = new MemoryStream();
        from.CopyTo(to);
        return to.ToArray();
    }

    /// <summary>Measures the downloaded ones of these models, first all on one device, then all on the next.</summary>
    /// <param name="report">Called on a worker thread with every step of every model. After a cancel nothing more is reported.</param>
    public async Task RunAsync(IReadOnlyList<WhisperModelInfo> models, IReadOnlyList<WhisperDevice> devices,
        Action<WhisperModelInfo, WhisperDevice, BenchmarkResult> report, CancellationToken ct)
    {
        foreach (var device in devices)
        {
            var turboTooSlow = false;
            foreach (var model in models)
            {
                ct.ThrowIfCancellationRequested();
                if (!WhisperTranscriber.IsComplete(modelsDir, model.Type)) continue;
                BenchmarkResult result;
                if (device != WhisperDevice.Cpu && !WhisperModels.Fits(model.Type, card?.VramMb)) result = new(BenchmarkState.TooBig);
                else if (device != WhisperDevice.Cpu && !gpu.HasRoom(WhisperModels.NeededMb(model.Type))) result = new(BenchmarkState.NoRoom);
                // The same encoder as turbo with a far bigger decoder: it can only take longer.
                else if (model.Type == SpeechModel.LargeV3 && turboTooSlow) result = new(BenchmarkState.Slow);
                else result = await MeasureAsync(model, device, r => report(model, device, r), ct);
                ct.ThrowIfCancellationRequested();
                if (model.Type == SpeechModel.LargeV3Turbo) turboTooSlow = result.State == BenchmarkState.Slow;
                Log.Info($"Benchmark: {model.Id} on {device}: {result.State}, {result.Seconds:0.0} s for {SampleSeconds:0} s of speech, loaded in {result.LoadSeconds:0.0} s, video memory {result.VideoMb?.ToString() ?? "unknown"} MB");
                report(model, device, result);
            }
        }
    }

    async Task<BenchmarkResult> MeasureAsync(WhisperModelInfo model, WhisperDevice device, Action<BenchmarkResult> report, CancellationToken ct)
    {
        report(new(BenchmarkState.Loading));
        var onCard = device != WhisperDevice.Cpu;
        var before = onCard ? VideoMemory.UsedMb() : null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var clock = Stopwatch.StartNew();
        TimeSpan? loaded = null;
        var began = TimeSpan.Zero;
        void Progress(ProgressInfo p)
        {
            if (p.Kind != ProgressKind.Transcribing) return;
            began = clock.Elapsed;
            loaded ??= began;
            stop.CancelAfter(patience ?? Patience);   // loading does not count: a slow disk is no slow model
            report(new(BenchmarkState.Running));
        }
        await using var transcriber = new HostedTranscriber(launch, modelsDir, "de", model.Type, Progress, device: device,
            download: (_, _, _, _) => throw new InvalidOperationException("The benchmark downloads nothing."));
        try
        {
            // The first run on a card also prepares the card's programs, which happens once per start: the second one counts.
            for (var run = onCard ? 0 : 1; run < 2; run++)
            {
                var text = await transcriber.TranscribeAsync(new MemoryStream(Sample), stop.Token);
                if (onCard && !transcriber.UsingGpu) throw new InvalidOperationException("The model did not run on the graphics card.");
                if (Annotations.IsNoSpeech(text)) throw new InvalidOperationException("The model heard no speech in the sample.");
            }
            var seconds = (clock.Elapsed - began).TotalSeconds;
            var held = VideoMemory.UsedMb() - before;
            await transcriber.UnloadAsync();   // comes back when the card's memory is free again for the next model
            return new(BenchmarkState.Done, seconds, loaded?.TotalSeconds ?? 0, onCard && held > 0 ? held : null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(BenchmarkState.Slow, 0, loaded?.TotalSeconds ?? 0); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error($"Benchmark: {model.Id} failed on {device}", ex);
            return new(BenchmarkState.Failed);
        }
    }
}
