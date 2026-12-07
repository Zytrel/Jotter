using System.Diagnostics;
using System.Globalization;

namespace Jotter.Core;

/// <summary>
/// <see cref="IAudioTools"/> on top of the FFmpeg command line tool: decoding and normalization on Linux, macOS and Windows
/// without platform audio APIs. FFmpeg is looked up next to the app, then on the PATH (or set <c>JOTTER_FFMPEG</c>).
/// </summary>
public class FfmpegAudioTools(string? ffmpegPath = null) : IAudioTools
{
    readonly string exe = ffmpegPath ?? Locate();

    public static string Locate()
    {
        var env = Environment.GetEnvironmentVariable("JOTTER_FFMPEG");
        if (!string.IsNullOrEmpty(env)) return env;
        var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var local = Path.Combine(AppContext.BaseDirectory, name);
        return File.Exists(local) ? local : name;
    }

    /// <summary>True if the FFmpeg executable can be started.</summary>
    public static bool IsAvailable(string? ffmpegPath = null)
    {
        try { return Run(ffmpegPath ?? Locate(), ["-version"]).ExitCode == 0; }
        catch { return false; }
    }

    public Stream DecodeTo16kWav(string path)
    {
        var r = Run(exe, ["-v", "error", "-nostdin", "-i", path, "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", "-f", "wav", "-"]);
        if (r.ExitCode != 0 || r.Output.Length == 0) throw new InvalidOperationException($"FFmpeg could not decode {Path.GetFileName(path)}: {r.Error.Trim()}");
        return new MemoryStream(r.Output);
    }

    public void NormalizeInPlace(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!Loudness.CanNormalize(path)) { Log.Info($"Normalizing skipped for {ext} files (format kept): {path}"); return; }

        // Measure on a 16 kHz mono float decode (cheap); the gain rule is the shared one.
        var r = Run(exe, ["-v", "error", "-nostdin", "-i", path, "-vn", "-ac", "1", "-ar", "16000", "-f", "f32le", "-"]);
        if (r.ExitCode != 0) throw new InvalidOperationException($"FFmpeg could not read {Path.GetFileName(path)}: {r.Error.Trim()}");
        double sum = 0; float peak = 0; long count = r.Output.Length / 4;
        for (int i = 0; i < count; i++)
        {
            var s = BitConverter.ToSingle(r.Output, i * 4);
            sum += s * s; peak = Math.Max(peak, Math.Abs(s));
        }
        var gain = Loudness.ComputeGain(sum, peak, count);
        if (gain == 1) return;

        var tmp = path + ".tmp" + ext;
        try
        {
            var codec = ext == ".wav" ? new[] { "-c:a", "pcm_s16le" } : new[] { "-c:a", "aac", "-b:a", "96k" };
            var args = new List<string> { "-v", "error", "-nostdin", "-y", "-i", path, "-vn", "-af", "volume=" + gain.ToString("0.#####", CultureInfo.InvariantCulture) };
            args.AddRange(codec);
            args.Add(tmp);
            var w = Run(exe, args);
            if (w.ExitCode != 0 || !File.Exists(tmp)) throw new InvalidOperationException($"FFmpeg could not normalize {Path.GetFileName(path)}: {w.Error.Trim()}");
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }   // the original is only replaced by a complete file
    }

    record RunResult(int ExitCode, byte[] Output, string Error);

    static RunResult Run(string exe, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("FFmpeg did not start");
        var err = p.StandardError.ReadToEndAsync();
        using var ms = new MemoryStream();
        p.StandardOutput.BaseStream.CopyTo(ms);
        p.WaitForExit();
        return new RunResult(p.ExitCode, ms.ToArray(), err.Result);
    }
}
