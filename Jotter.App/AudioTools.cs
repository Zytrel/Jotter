using System.Collections.Concurrent;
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

    /// <summary>
    /// What a recording would need: its loudness outline for the waveform, the normalizing gain (1 = already even) and the part
    /// to keep after trimming (null = nothing to cut). <see cref="GainTrimmed"/> is the gain when the silence is cut off in the
    /// same edit: then only the peaks of the part that stays limit it.
    /// </summary>
    public sealed record Analysis(float[] Peaks, double Gain, (double Start, double End)? Keep, int Thumps = 0)
    {
        public double GainTrimmed { get; init; } = Gain;
    }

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

    // What the note view measured, by file (path, size, time) and question: opening a note again, or coming back to it after a
    // sync, does not decode the whole recording once more. An edit changes the file's time, so it is measured anew.
    static readonly ConcurrentDictionary<string, Analysis> Measured = new();

    /// <summary>
    /// The same memory on disk, so it outlasts the app: without it every note was decoded again after each start. Entries are
    /// tied to this build (both assemblies that measure), so a build that measures differently never shows old numbers.
    /// An edit never relies on it: <see cref="EditInPlace"/> measures the file itself.
    /// </summary>
    public static AnalysisStore Store { get; } = new(AnalysisStore.DefaultDir,
        $"{typeof(AudioTools).Module.ModuleVersionId:N}{typeof(Loudness).Module.ModuleVersionId:N}");

    /// <summary>
    /// Decodes the whole file (call off the UI thread). <paramref name="slices"/> sets the waveform resolution; returns null
    /// when <paramref name="cancelled"/> says so. <paramref name="findThumps"/> also counts the thumps (<see cref="Analysis.Thumps"/>);
    /// with <paramref name="declick"/> the gain and the part to keep are measured as they will be after the thumps are
    /// turned down. The waveform always shows the file as it is.
    /// </summary>
    public static Analysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false)
    {
        var file = new FileInfo(path);
        var key = $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{slices}|{declick}|{findThumps}";
        if (Measured.TryGetValue(key, out var known)) return known;
        string stamp = AnalysisStore.Stamp(file), question = AnalysisStore.Question(slices, declick, findThumps);
        if (Store.Read(stamp, question) is { } saved)
        {
            if (Measured.Count > 200) Measured.Clear();
            return Measured[key] = new Analysis(saved.Peaks, saved.Gain, saved.Keep, saved.Thumps) { GainTrimmed = saved.GainTrimmed };
        }
        ThumpGains? thumps = null;
        if (declick || findThumps)
        {
            thumps = FindThumps(path, cancelled);
            if (cancelled()) return null;
        }
        var a = Analyze(path, slices, cancelled, declick ? thumps : null);
        if (a == null) return null;
        a = a with { Thumps = thumps?.Count ?? 0 };
        if (Measured.Count > 200) Measured.Clear();
        file.Refresh();
        if (file.Exists && key.StartsWith($"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|", StringComparison.Ordinal))   // not while the file is being written
        {
            Measured[key] = a;
            Store.Write(stamp, question, new AnalysisStore.Entry(a.Peaks, a.Gain, a.GainTrimmed, a.Keep, a.Thumps));
        }
        return a;
    }

    static Analysis? Analyze(string path, int slices, Func<bool> cancelled, ThumpGains? thumps)
    {
        using var reader = new MediaFoundationReader(path);
        var sp = reader.ToSampleProvider();
        int channels = Math.Max(1, sp.WaveFormat.Channels);
        int windowFrames = Math.Max(1, (int)(sp.WaveFormat.SampleRate * SilenceTrim.Window));
        long totalFrames = Math.Max(1, (long)(reader.TotalTime.TotalSeconds * sp.WaveFormat.SampleRate));
        var peaks = new float[slices];
        int capacity = (int)(totalFrames / windowFrames) + 1;
        // Per window: the loudness of the first channel (for the trim), and the squares, sample count and peak of all channels (for the gain).
        var windows = new List<float>(capacity);
        var squares = new List<double>(capacity);
        var samples = new List<int>(capacity);
        var windowPeaks = new List<float>(capacity);
        double windowSum = 0, allSum = 0; float windowPeak = 0; long frame = 0; int inWindow = 0;
        void Close()
        {
            windows.Add((float)Math.Sqrt(windowSum / inWindow)); squares.Add(allSum); samples.Add(inWindow * channels); windowPeaks.Add(windowPeak);
            windowSum = allSum = 0; windowPeak = 0; inWindow = 0;
        }
        var buf = new float[16384 * channels];
        for (int n; (n = sp.Read(buf, 0, buf.Length)) > 0;)
        {
            if (cancelled()) return null;
            for (int i = 0; i + channels <= n; i += channels, frame++)
            {
                float raw = Math.Abs(buf[i]);
                int slice = (int)Math.Min(slices - 1, frame * slices / totalFrames);
                if (raw > peaks[slice]) peaks[slice] = raw;
                var g = thumps == null ? 1 : ClickFilter.GainAt(thumps.Gains, frame, thumps.WindowFrames);
                for (int c = 0; c < channels; c++) { var v = buf[i + c] * g; allSum += v * v; var a = Math.Abs(v); if (a > windowPeak) windowPeak = a; }
                var first = buf[i] * g;
                windowSum += first * first;
                if (++inWindow == windowFrames) Close();
            }
        }
        if (inWindow > 0) Close();
        float max = peaks.Length > 0 ? peaks.Max() : 0;
        if (max > 0) for (int i = 0; i < slices; i++) peaks[i] = MathF.Sqrt(peaks[i] / max);   // square root: quiet passages stay visible
        var keep = SilenceTrim.Range(windows);
        return new Analysis(peaks, Loudness.SpeechGain(squares, samples, windowPeaks, keep, trimmed: false), keep)
        {
            GainTrimmed = Loudness.SpeechGain(squares, samples, windowPeaks, keep, trimmed: true),
        };
    }

    /// <summary>
    /// Normalizes and/or trims silence in one decode and one encode; the recording is only replaced by a complete file.
    /// With <see cref="Declick"/>, thumps are turned down first, in the same encode, and the recording counts as de-clicked.
    /// Both edits off and <see cref="Declick"/> on: only the thumps are turned down.
    /// What the receipt says was done already (here or on another device) is not done a second time. While the untouched original
    /// is still on this computer, the edit starts from it and repeats what was done before: the recording is then compressed once,
    /// not once per edit, and the result does not depend on the order of the edits.
    /// </summary>
    public void EditInPlace(string path, bool normalize, bool trim, string? backupPath = null)
    {
        // The AAC encoder writes an MP4 container: only an .m4a may get that. A .wav is written as WAV again. Other formats
        // (.mp3, .flac, .ogg, raw .aac) cannot be re-encoded in their own format here, so they are left as they are rather than
        // getting AAC data under the wrong extension, which many players cannot open.
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!Loudness.CanNormalize(path)) { Log.Info($"Normalizing/trimming skipped for {ext} files (format kept): {path}"); return; }
        var declick = Declick;
        var source = path;
        var done = History.Read(path);
        if (done != null) { normalize &= !done.Normalized; trim &= !done.Trimmed; declick &= !done.Declicked; }
        if (!normalize && !trim && !declick) return;
        if (done is { Any: true, Original: { } original }) { source = original; normalize |= done.Normalized; trim |= done.Trimmed; declick |= done.Declicked; }

        // Measuring passes first (instead of holding every sample in memory, which a long recording would need GBs for).
        var thumps = declick ? FindThumps(source, () => false) : null;
        var a = Analyze(source, 1, () => false, thumps)!;
        var keep = trim ? a.Keep : null;
        var gain = !normalize ? 1 : keep != null ? a.GainTrimmed : a.Gain;
        if (gain == 1 && keep == null && thumps == null) return;

        var tmp = path + ".tmp" + ext;
        try
        {
            using (var reader = new MediaFoundationReader(source))   // closed before the recording is replaced
            {
                ISampleProvider sp = reader.ToSampleProvider();
                if (thumps != null) sp = new ThumpFilter(sp, thumps);   // on the original timeline, before the trim
                if (keep is { } k) sp = new OffsetSampleProvider(sp) { SkipOver = TimeSpan.FromSeconds(k.Start), Take = TimeSpan.FromSeconds(k.End - k.Start) };
                if (gain != 1) sp = new VolumeSampleProvider(sp) { Volume = (float)gain };
                if (ext == ".wav") WaveFileWriter.CreateWaveFile(tmp, new SampleToWaveProvider16(sp));
                else
                {
                    // The Windows AAC encoder only takes 44.1 and 48 kHz. Recordings of a phone or watch at 16, 22.05 or 32 kHz
                    // are brought to the next of the two; they used to fail here and stayed unedited.
                    int rate = sp.WaveFormat.SampleRate;
                    if (rate != 44100 && rate != 48000) sp = new WdlResamplingSampleProvider(sp, 44100 % rate == 0 ? 44100 : 48000);
                    MediaFoundationEncoder.EncodeToAac(new SampleToWaveProvider16(sp), tmp, 96000);
                }
            }
            History.Commit(path, tmp, gain != 1, keep != null, backupPath, declicked: declick);
            Log.Info($"Audio edited ({(gain != 1 ? $"gain {gain:0.00}" : "no gain")}{(keep is { } kk ? $", kept {kk.Start:0.00}–{kk.End:0.00} s" : "")}{(thumps != null ? $", {thumps.Count} thump(s) turned down" : "")}{(source != path ? ", from the original" : "")}): {path}");
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
