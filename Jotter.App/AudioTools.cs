using System.IO;
using Jotter.Core;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Jotter.App;

public class AudioTools : IAudioTools
{
    public static AudioEditHistory History { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "audio-edits"));
    static AudioTools() => MediaFoundationApi.Startup();

    public Stream DecodeTo16kWav(string path)
    {
        using var reader = new MediaFoundationReader(path);
        ISampleProvider sp = reader.ToSampleProvider();
        if (sp.WaveFormat.Channels > 1) sp = new MultiplexingSampleProvider(new[] { sp }, 1); // keep the first channel only
        sp = new WdlResamplingSampleProvider(sp, 16000);
        // 16 kHz mono 16-bit is 32000 bytes per second: sized up front, the stream does not grow by doubling (up to twice the memory).
        var ms = new MemoryStream((int)Math.Min(int.MaxValue / 2, 4096 + reader.TotalTime.TotalSeconds * 32000));
        WaveFileWriter.WriteWavFileToStream(ms, new SampleToWaveProvider16(sp));
        ms.Position = 0;
        return ms;
    }

    /// <summary>Normalizes to about -20 dBFS RMS while keeping peaks below -1 dBFS.</summary>
    public void NormalizeInPlace(string path) => EditInPlace(path, normalize: true, trim: false);

    /// <summary>Turn down short thumps (record button, knocks) before normalizing and trimming (setting "Filter clicks").</summary>
    public bool Declick { get; init; }

    /// <summary>What a recording would need: its loudness outline for the waveform, the normalizing gain (1 = already even) and the part to keep after trimming (null = nothing to cut).</summary>
    public sealed record Analysis(float[] Peaks, double Gain, (double Start, double End)? Keep, int Thumps = 0);

    /// <summary>Gain per <see cref="ClickFilter.Window"/> for the thumps of a recording; null when it has none.</summary>
    sealed record ThumpGains(float[] Gains, int WindowFrames, int Count);

    static ThumpGains? FindThumps(string path, Func<bool> cancelled)
    {
        using var reader = new MediaFoundationReader(path);
        var sp = reader.ToSampleProvider();
        int channels = Math.Max(1, sp.WaveFormat.Channels), rate = sp.WaveFormat.SampleRate;
        int windowFrames = Math.Max(1, (int)(rate * ClickFilter.Window));
        List<float> rms = new(), steps = new();
        double sum = 0, step = 0; float previous = 0; int inWindow = 0;
        var buf = new float[16384 * channels];
        for (int n; (n = sp.Read(buf, 0, buf.Length)) > 0;)
        {
            if (cancelled()) return null;
            for (int i = 0; i + channels <= n; i += channels)
            {
                var v = buf[i];
                sum += v * v; step += Math.Abs(v - previous); previous = v;
                if (++inWindow == windowFrames) { rms.Add((float)Math.Sqrt(sum / inWindow)); steps.Add((float)(step / inWindow)); sum = step = 0; inWindow = 0; }
            }
        }
        if (ClickFilter.Gains(rms, steps, rate) is not { } gains) return null;
        int count = 0;
        for (int i = 0; i < gains.Length; i++) if (gains[i] < 1 && (i == 0 || gains[i - 1] >= 1)) count++;
        return new ThumpGains(gains, windowFrames, count);
    }

    /// <summary>Applies the thump gains while the samples stream through, on all channels.</summary>
    sealed class ThumpFilter(ISampleProvider source, ThumpGains thumps) : ISampleProvider
    {
        long frame;
        public WaveFormat WaveFormat => source.WaveFormat;
        public int Read(float[] buffer, int offset, int count)
        {
            int n = source.Read(buffer, offset, count), channels = Math.Max(1, WaveFormat.Channels);
            for (int i = 0; i + channels <= n; i += channels, frame++)
            {
                var g = ClickFilter.GainAt(thumps.Gains, frame, thumps.WindowFrames);
                if (g < 1) for (int c = 0; c < channels; c++) buffer[offset + i + c] *= g;
            }
            return n;
        }
    }

    /// <summary>
    /// Decodes the whole file (call off the UI thread). <paramref name="slices"/> sets the waveform resolution; returns null
    /// when <paramref name="cancelled"/> says so. <paramref name="findThumps"/> also counts the thumps (<see cref="Analysis.Thumps"/>);
    /// with <paramref name="declick"/> the gain and the part to keep are measured as they will be after the thumps are
    /// turned down. The waveform always shows the file as it is.
    /// </summary>
    public static Analysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false)
    {
        ThumpGains? thumps = null;
        if (declick || findThumps)
        {
            thumps = FindThumps(path, cancelled);
            if (cancelled()) return null;
        }
        var a = Analyze(path, slices, cancelled, declick ? thumps : null);
        return a == null ? null : a with { Thumps = thumps?.Count ?? 0 };
    }

    static Analysis? Analyze(string path, int slices, Func<bool> cancelled, ThumpGains? thumps)
    {
        using var reader = new MediaFoundationReader(path);
        var sp = reader.ToSampleProvider();
        int channels = Math.Max(1, sp.WaveFormat.Channels);
        int windowFrames = Math.Max(1, (int)(sp.WaveFormat.SampleRate * SilenceTrim.Window));
        long totalFrames = Math.Max(1, (long)(reader.TotalTime.TotalSeconds * sp.WaveFormat.SampleRate));
        var peaks = new float[slices];
        var windows = new List<float>((int)(totalFrames / windowFrames) + 1);
        double sum = 0, windowSum = 0; float peak = 0; long count = 0, frame = 0; int inWindow = 0;
        var buf = new float[16384 * channels];
        for (int n; (n = sp.Read(buf, 0, buf.Length)) > 0;)
        {
            if (cancelled()) return null;
            count += n - n % channels;
            for (int i = 0; i + channels <= n; i += channels, frame++)
            {
                float raw = Math.Abs(buf[i]);
                int slice = (int)Math.Min(slices - 1, frame * slices / totalFrames);
                if (raw > peaks[slice]) peaks[slice] = raw;
                var g = thumps == null ? 1 : ClickFilter.GainAt(thumps.Gains, frame, thumps.WindowFrames);
                for (int c = 0; c < channels; c++) { var v = buf[i + c] * g; sum += v * v; var a = Math.Abs(v); if (a > peak) peak = a; }
                var first = buf[i] * g;
                windowSum += first * first;
                if (++inWindow == windowFrames) { windows.Add((float)Math.Sqrt(windowSum / inWindow)); windowSum = 0; inWindow = 0; }
            }
        }
        if (inWindow > 0) windows.Add((float)Math.Sqrt(windowSum / inWindow));
        float max = peaks.Length > 0 ? peaks.Max() : 0;
        if (max > 0) for (int i = 0; i < slices; i++) peaks[i] = MathF.Sqrt(peaks[i] / max);   // square root: quiet passages stay visible
        return new Analysis(peaks, Loudness.ComputeGain(sum, peak, count), SilenceTrim.Range(windows));
    }

    /// <summary>Normalizes and/or trims silence in one decode and one encode; the original is only replaced by a complete file.
    /// With <see cref="Declick"/>, thumps are turned down first, in the same encode, and the recording counts as de-clicked.
    /// Both edits off and <see cref="Declick"/> on: only the thumps are turned down.</summary>
    public void EditInPlace(string path, bool normalize, bool trim, string? backupPath = null)
    {
        // The AAC encoder writes an MP4 container: only an .m4a may get that. A .wav is written as WAV again. Other formats
        // (.mp3, .flac, .ogg, raw .aac) cannot be re-encoded in their own format here, so they are left as they are rather than
        // getting AAC data under the wrong extension, which many players cannot open.
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!Loudness.CanNormalize(path)) { Log.Info($"Normalizing/trimming skipped for {ext} files (format kept): {path}"); return; }
        // Measuring passes first (instead of holding every sample in memory, which a long recording would need GBs for).
        var thumps = Declick ? FindThumps(path, () => false) : null;
        var a = Analyze(path, 1, () => false, thumps)!;
        var gain = normalize ? a.Gain : 1;
        var keep = trim ? a.Keep : null;
        if (gain == 1 && keep == null && thumps == null) return;

        var tmp = path + ".tmp" + ext;
        try
        {
            using (var reader = new MediaFoundationReader(path))   // closed before the original is replaced
            {
                ISampleProvider sp = reader.ToSampleProvider();
                if (thumps != null) sp = new ThumpFilter(sp, thumps);   // on the original timeline, before the trim
                if (keep is { } k) sp = new OffsetSampleProvider(sp) { SkipOver = TimeSpan.FromSeconds(k.Start), Take = TimeSpan.FromSeconds(k.End - k.Start) };
                if (gain != 1) sp = new VolumeSampleProvider(sp) { Volume = (float)gain };
                var wave16 = new SampleToWaveProvider16(sp);
                if (ext == ".wav") WaveFileWriter.CreateWaveFile(tmp, wave16);
                else MediaFoundationEncoder.EncodeToAac(wave16, tmp, 96000);
            }
            History.Commit(path, tmp, gain != 1, keep != null, backupPath, declicked: Declick);
            Log.Info($"Audio edited ({(gain != 1 ? $"gain {gain:0.00}" : "no gain")}{(keep is { } kk ? $", kept {kk.Start:0.00}–{kk.End:0.00} s" : "")}{(thumps != null ? $", {thumps.Count} thump(s) turned down" : "")}): {path}");
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
