using System.Globalization;

using Jotter.Core;
using Jotter.Local;

namespace Jotter.Desktop;

/// <summary>What the benchmark window shows of one model on one device.</summary>
/// <param name="Detail">The small line below: loading time and video memory; may be empty.</param>
/// <param name="Measured">A time, not a remark such as "too big for this card".</param>
public sealed record BenchmarkCell(string Text, string Detail = "", bool Measured = false);

/// <summary>The benchmark window without its controls: the models and devices it lists, what each cell says, and the run itself.</summary>
/// <param name="device">The compute device chosen in the settings: "auto", "gpu" or "cpu". What the user rules out is not measured.</param>
public sealed class BenchmarkForm(string modelsDir, GpuInfo? card, string device, RunBenchmark run)
{
    readonly Dictionary<(SpeechModel, WhisperDevice), BenchmarkResult> results = new();

    public IReadOnlyList<WhisperModelInfo> Models => WhisperModels.All;
    public IReadOnlyList<WhisperDevice> Devices { get; } = device switch
    {
        "gpu" => [WhisperDevice.Gpu],
        "cpu" => [WhisperDevice.Cpu],
        _ => card == null ? [WhisperDevice.Cpu] : [WhisperDevice.Gpu, WhisperDevice.Cpu]
    };

    public bool Running { get; private set; }

    /// <summary>The name alone: "Large v3 Turbo" of "Large v3 Turbo (1.6 GB, very good quality)".</summary>
    public static string NameOf(WhisperModelInfo m) => Strings.Get("Model." + m.Id).Split(" (")[0];
    public static string SizeOf(WhisperModelInfo m) => m.SizeMb < 1000 ? $"{m.SizeMb} MB" : Number(m.SizeMb / 1000.0, "0.0") + " GB";

    public bool Downloaded(WhisperModelInfo m) => WhisperTranscriber.IsComplete(modelsDir, m.Type);
    /// <summary>There is a device it could run on, so downloading it for the benchmark makes sense.</summary>
    public bool Offered(WhisperModelInfo m) => !Downloaded(m) && Devices.Any(d => !TooBig(m, d));
    bool TooBig(WhisperModelInfo m, WhisperDevice d) => d == WhisperDevice.Gpu && !WhisperModels.Fits(m.Type, card?.VramMb);

    public BenchmarkCell Cell(WhisperModelInfo m, WhisperDevice d)
    {
        if (TooBig(m, d)) return new(Strings.Get("BenchmarkTooBig"));
        if (!Downloaded(m)) return new(Strings.Get("BenchmarkMissing"));
        if (!results.TryGetValue((m.Type, d), out var r)) return new(Running ? Strings.Get("BenchmarkWaiting") : "–");
        var perMinute = 60 / SpeechBenchmark.SampleSeconds;
        return r.State switch
        {
            BenchmarkState.Done => new(Strings.Get("BenchmarkSeconds", Seconds(r.Seconds * perMinute)), Detail(r), Measured: true),
            BenchmarkState.Slow => new(Strings.Get("BenchmarkSlow", (int)(SpeechBenchmark.Patience.TotalSeconds * perMinute / 60)), Detail(r), Measured: true),
            _ => new(Strings.Get("Benchmark" + r.State))
        };
    }

    static string Detail(BenchmarkResult r) => string.Join(" · ", new[]
    {
        r.LoadSeconds > 0 ? Strings.Get("BenchmarkLoad", Seconds(r.LoadSeconds)) : "",
        r.VideoMb is { } mb ? Strings.Get("BenchmarkVideo", Number(mb / 1024.0, "0.0")) : ""
    }.Where(x => x.Length > 0));

    static string Seconds(double s) => Number(s, s < 10 ? "0.0" : "0");
    static string Number(double x, string format) => x.ToString(format, CultureInfo.GetCultureInfo(Strings.Language == "de" ? "de-DE" : "en-US"));

    /// <summary>Measures all downloaded models anew. Returns what to tell the user when it could not, else null.</summary>
    /// <param name="changed">The cells have something new to say.</param>
    public async Task<string?> RunAsync(Action changed, CancellationToken ct)
    {
        if (Running) return null;
        var models = Models.Where(Downloaded).ToList();
        if (models.Count == 0) return Strings.Get("BenchmarkNothing");
        var before = results.ToDictionary();
        results.Clear();
        Running = true;
        changed();
        try
        {
            var ran = await run(models, Devices, (m, d, r) =>
            {
                if (!Running) return;   // a step that was still on its way when the run ended
                results[(m.Type, d)] = r;
                changed();
            }, ct);
            if (ran) return null;
            foreach (var (key, r) in before) results[key] = r;
            return Strings.Get("BenchmarkBusy");
        }
        finally
        {
            Running = false;
            foreach (var key in results.Where(x => x.Value.State is BenchmarkState.Waiting or BenchmarkState.Loading or BenchmarkState.Running).Select(x => x.Key).ToList()) results.Remove(key);
            changed();
        }
    }
}
