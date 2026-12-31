using System.Collections.Concurrent;
using System.IO;
using Jotter.Core;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Jotter.App;

public class AudioTools : IAudioTools
{
    public static AudioEditHistory History { get; internal set; } = new(Path.Combine(   // set by the window tests only
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "audio-edits"));
    static AudioTools() => MediaFoundationApi.Startup();

    public Stream DecodeTo16kWav(string path)
    {
        using var reader = new MediaFoundationReader(path);
        ISampleProvider sp = reader.ToSampleProvider();
        if (sp.WaveFormat.Channels > 1) sp = new MonoMix(sp);
        sp = new WdlResamplingSampleProvider(sp, 16000);
        // 16 kHz mono 16-bit is 32000 bytes per second: sized up front, the stream does not grow by doubling (up to twice the memory).
        var ms = new MemoryStream((int)Math.Min(int.MaxValue / 2, 4096 + reader.TotalTime.TotalSeconds * 32000));
        WaveFileWriter.WriteWavFileToStream(ms, new SampleToWaveProvider16(sp));
        ms.Position = 0;
        return ms;
    }

    /// <summary>All channels mixed into one: a voice is heard wherever it stands.</summary>
    sealed class MonoMix(ISampleProvider source) : ISampleProvider
    {
        readonly int channels = source.WaveFormat.Channels;
        float[] all = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
        public int Read(float[] buffer, int offset, int count)
        {
            if (all.Length < count * channels) all = new float[count * channels];
            var frames = source.Read(all, 0, count * channels) / channels;
            for (var i = 0; i < frames; i++) buffer[offset + i] = Mixed(all, i * channels, channels);
            return frames;
        }
    }

    static float Mixed(float[] samples, int frame, int channels)
    {
        if (channels == 1) return samples[frame];
        float sum = 0;
        for (var c = 0; c < channels; c++) sum += samples[frame + c];
        return sum / channels;
    }

    /// <summary>Normalizes to about -20 dBFS RMS while keeping peaks below -1 dBFS.</summary>
    public void NormalizeInPlace(string path) => EditInPlace(path, normalize: true, trim: false);

    /// <summary>Turn down short thumps (record button, knocks) before normalizing and trimming (setting "Filter clicks").</summary>
    public bool Declick { get; init; }

    /// <summary>Turn down steady background noise first (setting "Remove noise", or the click on it in the note).</summary>
    public bool Denoise { get; init; }

    static NoiseProfile FindNoise(string path)
    {
        using var reader = RecordingReader.Open(path);
        var sp = reader.ToSampleProvider();
        return NoiseProfile.Measure(sp.Read, sp.WaveFormat.SampleRate, sp.WaveFormat.Channels)!;
    }

    /// <summary>The recording without its steady noise, while the samples stream through.</summary>
    sealed class NoiseFilter(ISampleProvider source, NoiseProfile noise) : ISampleProvider
    {
        readonly NoiseReducer reducer = new(source.Read, source.WaveFormat.Channels, noise);
        public WaveFormat WaveFormat => source.WaveFormat;
        public int Read(float[] buffer, int offset, int count) => reducer.Read(buffer, offset, count);
    }

    /// <summary>Gain per <see cref="ClickFilter.Window"/> for the thumps of a recording; null when it has none.</summary>
    sealed record ThumpGains(float[] Gains, int WindowFrames, int Count);

    static ThumpGains? FindThumps(string path, Func<bool> cancelled)
    {
        using var reader = RecordingReader.Open(path);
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
                var v = Mixed(buf, i, channels);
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
    static readonly ConcurrentDictionary<string, AudioAnalysis> Measured = new();

    /// <summary>
    /// The same memory on disk, so it outlasts the app and its updates: without it every note was decoded again after each start.
    /// Whoever changes what <see cref="Analyze(string, int, Func{bool}, bool, bool, bool)"/> finds raises <see cref="AnalysisStore.Measuring"/>.
    /// An edit never relies on it: <see cref="EditInPlace"/> measures the file itself.
    /// </summary>
    public static AnalysisStore Store { get; internal set; } = new(AnalysisStore.DefaultDir, AnalysisStore.Measuring);   // set by the window tests only

    /// <summary>
    /// Decodes the whole file (call off the UI thread). <paramref name="slices"/> sets the waveform resolution; returns null
    /// when <paramref name="cancelled"/> says so. <paramref name="findThumps"/> also counts the thumps (<see cref="AudioAnalysis.Thumps"/>);
    /// with <paramref name="declick"/> the gain and the part to keep are measured as they will be after the thumps are
    /// turned down. The waveform always shows the file as it is. With <paramref name="aside"/> a copy is decoded instead of the
    /// recording (see <see cref="CopyAside"/>): for reading while a run may rename or replace the recording.
    /// </summary>
    public static AudioAnalysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false, bool aside = false)
    {
        var file = new FileInfo(path);
        if (Known(file, slices, declick, findThumps) is { } known) return known;
        var key = KeyOf(file, slices, declick, findThumps);
        string stamp = AnalysisStore.Stamp(file), question = AnalysisStore.Question(slices, declick, findThumps);
        ThumpGains? thumps = null;
        AudioAnalysis? a;
        var source = aside ? CopyAside(path) : path;
        try
        {
            if (declick || findThumps)
            {
                thumps = FindThumps(source, cancelled);
                if (cancelled()) return null;
            }
            a = Analyze(source, slices, cancelled, declick ? thumps : null);
        }
        finally { if (aside) try { File.Delete(source); } catch { /* a leftover in the temp folder harms nothing */ } }
        if (a == null) return null;
        a = a with { Thumps = thumps?.Count ?? 0 };
        if (Measured.Count > 200) Measured.Clear();
        file.Refresh();
        if (file.Exists && key.StartsWith($"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|", StringComparison.Ordinal))   // not while the file is being written
        {
            Measured[key] = a;
            Store.Write(stamp, question, new AnalysisStore.Entry(a.Peaks, a.Gain, a.GainTrimmed, a.Keep, a.Thumps, a.Pauses));
        }
        return a;
    }

    static string KeyOf(FileInfo file, int slices, bool declick, bool findThumps) => $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{slices}|{declick}|{findThumps}";

    /// <summary>What was measured before about this version of the file, from memory or from disk; null when it has to be decoded.</summary>
    public static AudioAnalysis? Known(FileInfo file, int slices, bool declick, bool findThumps)
    {
        if (!file.Exists) return null;
        var key = KeyOf(file, slices, declick, findThumps);
        if (Measured.TryGetValue(key, out var known)) return known;
        if (Store.Read(AnalysisStore.Stamp(file), AnalysisStore.Question(slices, declick, findThumps)) is not { } saved) return null;
        if (Measured.Count > 200) Measured.Clear();
        return Measured[key] = new AudioAnalysis(saved.Peaks, saved.Gain, saved.Keep, saved.Thumps) { GainTrimmed = saved.GainTrimmed, Pauses = saved.Pauses ?? [] };
    }

    /// <summary>
    /// Copies a recording into the temp folder, so that decoding it (seconds for a long one) does not hold the recording open.
    /// The recording is open only while the bytes are copied, and shared so that a rename goes through even then.
    /// </summary>
    static string CopyAside(string path)
    {
        DropOldCopies();
        var copy = Path.Combine(Path.GetTempPath(), $"jotter-wave-{Guid.NewGuid():N}{Path.GetExtension(path)}");
        try
        {
            using var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var to = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
            from.CopyTo(to);
        }
        catch { try { File.Delete(copy); } catch { } throw; }
        return copy;
    }

    static int oldCopiesDropped;

    /// <summary>Once per start: the copies that Jotter could not remove because it was ended or crashed while it read them.</summary>
    static void DropOldCopies()
    {
        if (Interlocked.Exchange(ref oldCopiesDropped, 1) != 0) return;
        try
        {
            foreach (var f in new DirectoryInfo(Path.GetTempPath()).GetFiles("jotter-wave-*"))
                if (f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)) f.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // the next start tries again
    }

    static AudioAnalysis? Analyze(string path, int slices, Func<bool> cancelled, ThumpGains? thumps, NoiseProfile? noise = null, double maxGain = Loudness.MaxGain)
    {
        using var reader = RecordingReader.Open(path);
        var sp = reader.ToSampleProvider();
        if (noise != null) sp = new NoiseFilter(sp, noise);
        int channels = Math.Max(1, sp.WaveFormat.Channels);
        int windowFrames = Math.Max(1, (int)(sp.WaveFormat.SampleRate * SilenceTrim.Window));
        long totalFrames = Math.Max(1, (long)(reader.TotalTime.TotalSeconds * sp.WaveFormat.SampleRate));
        var peaks = new float[slices];
        int capacity = (int)(totalFrames / windowFrames) + 1;
        // Per window: the loudness of the loudest channel (for the trim), and the squares, sample count and peak of all channels (for the gain).
        var windows = new List<float>(capacity);
        var squares = new List<double>(capacity);
        var samples = new List<int>(capacity);
        var windowPeaks = new List<float>(capacity);
        double allSum = 0; var windowSums = new double[channels]; float windowPeak = 0; long frame = 0; int inWindow = 0;
        void Close()
        {
            windows.Add((float)Math.Sqrt(windowSums.Max() / inWindow)); squares.Add(allSum); samples.Add(inWindow * channels); windowPeaks.Add(windowPeak);
            Array.Clear(windowSums); allSum = 0; windowPeak = 0; inWindow = 0;
        }
        var buf = new float[16384 * channels];
        for (int n; (n = sp.Read(buf, 0, buf.Length)) > 0;)
        {
            if (cancelled()) return null;
            for (int i = 0; i + channels <= n; i += channels, frame++)
            {
                float raw = 0;
                for (int c = 0; c < channels; c++) raw = Math.Max(raw, Math.Abs(buf[i + c]));
                int slice = (int)Math.Min(slices - 1, frame * slices / totalFrames);
                if (raw > peaks[slice]) peaks[slice] = raw;
                var g = thumps == null ? 1 : ClickFilter.GainAt(thumps.Gains, frame, thumps.WindowFrames);
                for (int c = 0; c < channels; c++) { var v = buf[i + c] * g; allSum += v * v; windowSums[c] += v * v; var a = Math.Abs(v); if (a > windowPeak) windowPeak = a; }
                if (++inWindow == windowFrames) Close();
            }
        }
        if (inWindow > 0) Close();
        float max = peaks.Length > 0 ? peaks.Max() : 0;
        if (max > 0) for (int i = 0; i < slices; i++) peaks[i] = MathF.Sqrt(peaks[i] / max);   // square root: quiet passages stay visible
        var keep = SilenceTrim.Range(windows);
        return new AudioAnalysis(peaks, Loudness.SpeechGain(squares, samples, windowPeaks, keep, trimmed: false, maxGain), keep)
        {
            GainTrimmed = Loudness.SpeechGain(squares, samples, windowPeaks, keep, trimmed: true, maxGain),
            Pauses = Pauses.Find(windows),
        };
    }

    /// <summary>
    /// Normalizes and/or trims silence in one decode and one encode; the recording is only replaced by a complete file.
    /// With <see cref="Declick"/>, thumps are turned down first, in the same encode, and the recording counts as de-clicked.
    /// Both edits off and <see cref="Declick"/> on: only the thumps are turned down. With <see cref="Denoise"/>, steady noise is
    /// turned down before all of that.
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
        var declick = Declick; var denoise = Denoise;
        var source = path;
        var done = History.Read(path);
        if (done != null) { normalize &= !done.Normalized; trim &= !done.Trimmed; declick &= !done.Declicked; denoise &= !done.Denoised; }
        if (!normalize && !trim && !declick && !denoise) return;
        var (addNormalize, addTrim, addDeclick, addDenoise) = (normalize, trim, declick, denoise);
        if (done is { Any: true, Original: { } original }) { source = original; normalize |= done.Normalized; trim |= done.Trimmed; declick |= done.Declicked; denoise |= done.Denoised; }

        // Measuring passes first (instead of holding every sample in memory, which a long recording would need GBs for).
        var thumps = declick ? FindThumps(source, () => false) : null;
        var noise = denoise ? FindNoise(source) : null;
        var a = Analyze(source, 1, () => false, thumps, noise, denoise || done?.Denoised == true ? Loudness.MaxGainDenoised : Loudness.MaxGain)!;
        var keep = trim ? a.Keep : null;
        var gain = !normalize ? 1 : keep != null ? a.GainTrimmed : a.Gain;
        // Only for something new: repeating what was done before would encode the same result once more.
        if (!(addNormalize && gain != 1 || addTrim && keep != null || addDeclick && thumps != null || addDenoise))
        {
            Log.Info($"Audio left as it is, nothing to do{(addTrim ? ", no silence to cut" : "")}: {path}");
            return;
        }

        var tmp = path + ".tmp" + ext;
        var bitRate = RecordingFormat.NearestBitRate(ext == ".wav" ? null : BitRateOf(source));   // an edit keeps the sound quality of the recording
        try
        {
            using (var reader = new MediaFoundationReader(source))   // closed before the recording is replaced
            {
                ISampleProvider sp = reader.ToSampleProvider();
                if (noise != null) sp = new NoiseFilter(sp, noise);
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
                    MediaFoundationEncoder.EncodeToAac(new SampleToWaveProvider16(sp), tmp, bitRate);
                }
            }
            History.Commit(path, tmp, gain != 1, keep != null, backupPath, declicked: declick, denoised: denoise);
            Log.Info($"Audio edited ({(gain != 1 ? $"gain {gain:0.00}" : "no gain")}{(keep is { } kk ? $", kept {kk.Start:0.00}–{kk.End:0.00} s" : trim ? ", no silence to cut" : "")}{(thumps != null ? $", {thumps.Count} thump(s) turned down" : "")}{(noise != null ? ", noise removed" : "")}{(source != path ? ", from the original" : "")}): {path}");
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public bool AddMissingEdits(string path, bool normalize, bool trim, Func<string?> backup)
    {
        if (!Loudness.CanNormalize(path)) return false;
        var done = History.Read(path);
        if ((!normalize || done?.Normalized == true) && (!trim || done?.Trimmed == true) && (!Declick || done?.Declicked == true) && (!Denoise || done?.Denoised == true)) return false;
        if (History.WasRestored(path)) { Log.Info("Audio left as it is, the original was restored: " + path); return false; }
        // The first edit keeps a copy. Later ones have the original here, or know which one another device keeps.
        var copy = done == null || done.Unsaved ? backup() : null;
        if (copy == null && (done == null || done.Unsaved || done.OriginalHash == null)) { Log.Info("Audio left as it is, there is no backup of it: " + path); return false; }
        var before = File.GetLastWriteTimeUtc(path);
        EditInPlace(path, normalize, trim, copy);
        return File.GetLastWriteTimeUtc(path) != before;
    }

    internal static long? BitRateOf(string path)
    {
        try { return WindowsAudioProperties.Read(path).BitsPerSecond; }
        catch (Exception ex) { Log.Error("Reading the bitrate failed for " + path, ex); return null; }
    }
}
