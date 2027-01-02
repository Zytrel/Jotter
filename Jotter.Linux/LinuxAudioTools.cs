using System.Collections.Concurrent;
using Jotter.Core;

namespace Jotter.Linux;

/// <summary>
/// The edits and measurements of a recording on Linux. The rules are the shared ones of Jotter.Core (<see cref="ClickFilter"/>,
/// <see cref="NoiseReducer"/>, <see cref="SilenceTrim"/>, <see cref="Loudness"/> ...) and the steps are the same, in the same
/// order, as in AudioTools.cs of the Windows app: whoever changes one changes the other. Only decoding and encoding differ.
/// </summary>
public sealed class LinuxAudioTools : IAudioTools
{
    public static AudioEditHistory History { get; internal set; } = new(Path.Combine(   // set by the tests only
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "audio-edits"));

    /// <summary>The measurements on disk, so a note is not decoded again after every start (see <see cref="AnalysisStore.Measuring"/>).</summary>
    public static AnalysisStore Store { get; internal set; } = new(AnalysisStore.DefaultDir, AnalysisStore.Measuring);   // set by the tests only

    /// <summary>Turn down short thumps (record button, knocks) before normalizing and trimming (setting "Filter clicks").</summary>
    public bool Declick { get; init; }

    /// <summary>Turn down steady background noise first (setting "Remove noise", or the click on it in the note).</summary>
    public bool Denoise { get; init; }

    public Stream DecodeTo16kWav(string path) => new FfmpegAudioTools().DecodeTo16kWav(path);

    /// <summary>Normalizes to about -20 dBFS RMS while keeping peaks below -1 dBFS.</summary>
    public void NormalizeInPlace(string path) => EditInPlace(path, normalize: true, trim: false);

    static float Mixed(float[] samples, int frame, int channels)
    {
        if (channels == 1) return samples[frame];
        float sum = 0;
        for (var c = 0; c < channels; c++) sum += samples[frame + c];
        return sum / channels;
    }

    static NoiseProfile FindNoise(string path)
    {
        using var sound = new DecodedSound(path);
        return NoiseProfile.Measure(sound.Read, sound.SampleRate, sound.Channels)!;
    }

    /// <summary>Gain per <see cref="ClickFilter.Window"/> for the thumps of a recording; null when it has none.</summary>
    sealed record ThumpGains(float[] Gains, int WindowFrames, int Count);

    static ThumpGains? FindThumps(string path, Func<bool> cancelled)
    {
        using var sound = new DecodedSound(path);
        int channels = sound.Channels, rate = sound.SampleRate;
        int windowFrames = Math.Max(1, (int)(rate * ClickFilter.Window));
        List<float> rms = new(), steps = new();
        double sum = 0, step = 0; float previous = 0; int inWindow = 0;
        var buf = new float[16384 * channels];
        for (int n; (n = sound.Read(buf, 0, buf.Length)) > 0;)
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
    static SampleReader WithoutThumps(SampleReader read, int channels, ThumpGains thumps)
    {
        long frame = 0;
        return (buffer, offset, count) =>
        {
            int n = read(buffer, offset, count);
            for (int i = 0; i + channels <= n; i += channels, frame++)
            {
                var g = ClickFilter.GainAt(thumps.Gains, frame, thumps.WindowFrames);
                if (g < 1) for (int c = 0; c < channels; c++) buffer[offset + i + c] *= g;
            }
            return n;
        };
    }

    /// <summary>Only the part between the two times.</summary>
    static SampleReader Part(SampleReader read, int rate, int channels, double start, double end)
    {
        long skip = (long)(start * rate) * channels, left = (long)((end - start) * rate) * channels;
        return (buffer, offset, count) =>
        {
            while (skip > 0)
            {
                var n = read(buffer, offset, (int)Math.Min(count, skip));
                if (n == 0) return 0;
                skip -= n;
            }
            var got = read(buffer, offset, (int)Math.Min(count, left));
            left -= got;
            return got;
        };
    }

    static SampleReader Louder(SampleReader read, float gain) => (buffer, offset, count) =>
    {
        var n = read(buffer, offset, count);
        for (var i = 0; i < n; i++) buffer[offset + i] *= gain;
        return n;
    };

    // What the note view measured, by recording (AnalysisStore.Identify) and question. An edit changes the file, so it is measured anew.
    static readonly ConcurrentDictionary<string, AudioAnalysis> Measured = new();

    /// <summary>See <see cref="IAudioLab.Analyze"/>.</summary>
    public static AudioAnalysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false, bool aside = false)
    {
        // A file that is renamed or replaced while it is read stays readable on Linux: nothing has to be copied aside for that.
        _ = aside;
        var file = new FileInfo(path);
        var question = AnalysisStore.Question(slices, declick, findThumps);
        var recording = file.Exists ? AnalysisStore.Identify(file) : null;
        if (recording != null && Known(recording, question) is { } known) return known;
        ThumpGains? thumps = null;
        if (declick || findThumps)
        {
            thumps = FindThumps(path, cancelled);
            if (cancelled()) return null;
        }
        if (Measure(path, slices, cancelled, declick ? thumps : null) is not { } a) return null;
        a = a with { Thumps = thumps?.Count ?? 0 };
        if (Measured.Count > 200) Measured.Clear();
        file.Refresh();
        if (recording != null && file.Exists && AnalysisStore.Identify(file) == recording)   // not while the file is being written
        {
            Measured[recording + "." + question] = a;
            Store.Write(recording, question, new AnalysisStore.Entry(a.Peaks, a.Gain, a.GainTrimmed, a.Keep, a.Thumps, a.Pauses, a.Skips));
        }
        return a;
    }

    /// <summary>What was measured before about this version of the file, from memory or from disk; null when it has to be decoded.</summary>
    public static AudioAnalysis? Known(string path, int slices, bool declick, bool findThumps) =>
        new FileInfo(path) is { Exists: true } file && AnalysisStore.Identify(file) is { } recording ? Known(recording, AnalysisStore.Question(slices, declick, findThumps)) : null;

    static AudioAnalysis? Known(string recording, string question)
    {
        var key = recording + "." + question;
        if (Measured.TryGetValue(key, out var known)) return known;
        if (Store.Read(recording, question) is not { } saved) return null;
        if (Measured.Count > 200) Measured.Clear();
        return Measured[key] = new AudioAnalysis(saved.Peaks, saved.Gain, saved.Keep, saved.Thumps) { GainTrimmed = saved.GainTrimmed, Pauses = saved.Pauses ?? [], Skips = saved.Skips ?? [] };
    }

    static AudioAnalysis? Measure(string path, int slices, Func<bool> cancelled, ThumpGains? thumps, NoiseProfile? noise = null, double maxGain = Loudness.MaxGain)
    {
        using var sound = new DecodedSound(path);
        int channels = sound.Channels;
        SampleReader read = noise == null ? sound.Read : new NoiseReducer(sound.Read, channels, noise).Read;
        int windowFrames = Math.Max(1, (int)(sound.SampleRate * SilenceTrim.Window));
        long totalFrames = Math.Max(1, (long)(sound.Length.TotalSeconds * sound.SampleRate));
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
        for (int n; (n = read(buf, 0, buf.Length)) > 0;)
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
            Skips = SilenceSkip.Find(windows),
        };
    }

    /// <summary>
    /// Normalizes and/or trims silence in one decode and one encode; the recording is only replaced by a complete file. With
    /// <see cref="Declick"/> and <see cref="Denoise"/>, thumps and steady noise are turned down before. What the receipt says was
    /// done already is not done twice. While the untouched original is still here, the edit starts from it and repeats what was done
    /// before: the recording is then compressed once, not once per edit.
    /// </summary>
    public void EditInPlace(string path, bool normalize, bool trim, string? backupPath = null)
    {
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
        var a = Measure(source, 1, () => false, thumps, noise, denoise || done?.Denoised == true ? Loudness.MaxGainDenoised : Loudness.MaxGain)!;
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
            using (var sound = new DecodedSound(source))
            {
                int channels = sound.Channels;
                SampleReader read = sound.Read;
                if (noise != null) read = new NoiseReducer(read, channels, noise).Read;
                if (thumps != null) read = WithoutThumps(read, channels, thumps);   // on the original timeline, before the trim
                if (keep is { } k) read = Part(read, sound.SampleRate, channels, k.Start, k.End);
                if (gain != 1) read = Louder(read, (float)gain);
                Ffmpeg.Encode(read, sound.SampleRate, channels, tmp, bitRate);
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
        try { return Ffmpeg.Read(path).BitsPerSecond; }
        catch (Exception ex) { Log.Error("Reading the bitrate failed for " + path, ex); return null; }
    }
}

/// <summary>What the view of a note measures, on top of <see cref="LinuxAudioTools"/>.</summary>
public sealed class LinuxAudioLab : IAudioLab
{
    public AudioEditHistory History => LinuxAudioTools.History;
    public AnalysisStore Store => LinuxAudioTools.Store;
    public AudioAnalysis? Analyze(string path, int slices, Func<bool> cancelled, bool declick = false, bool findThumps = false, bool aside = false) =>
        LinuxAudioTools.Analyze(path, slices, cancelled, declick, findThumps, aside);
    public AudioAnalysis? Known(string path, int slices, bool declick = false, bool findThumps = false) => LinuxAudioTools.Known(path, slices, declick, findThumps);

    public AudioProperties ReadProperties(string path)
    {
        var i = Ffmpeg.Read(path);
        return new(i.Codec, i.BitsPerSecond, i.SampleRate > 0 ? i.SampleRate : null, i.Channels > 0 ? i.Channels : null);
    }
}
