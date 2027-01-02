using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Jotter.Core;

namespace Jotter.Linux;

/// <summary>What ffprobe says about the sound of a file.</summary>
sealed record SoundInfo(TimeSpan Length, int SampleRate, int Channels, string? Codec, long? BitsPerSecond);

/// <summary>Decoding and encoding through the FFmpeg programs (see <see cref="FfmpegAudioTools.Locate"/> for where they are looked for).</summary>
static class Ffmpeg
{
    static string Encoder => FfmpegAudioTools.Locate();

    /// <summary>ffprobe lies next to ffmpeg, wherever that is.</summary>
    static string Probe
    {
        get
        {
            var exe = Encoder;
            var dir = Path.GetDirectoryName(exe);
            return string.IsNullOrEmpty(dir) ? "ffprobe" : Path.Combine(dir, "ffprobe");
        }
    }

    // A file is asked about several times in a row (the list, the page, the player): remembered until it changes.
    static readonly ConcurrentDictionary<string, (long Size, DateTime Written, SoundInfo Info)> Known = new();

    /// <summary>Throws when the file has no sound or cannot be read.</summary>
    public static SoundInfo Read(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("The recording is gone.", path);
        if (Known.TryGetValue(path, out var k) && k.Size == file.Length && k.Written == file.LastWriteTimeUtc) return k.Info;
        var info = Ask(path);
        if (Known.Count > 2000) Known.Clear();
        Known[path] = (file.Length, file.LastWriteTimeUtc, info);
        return info;
    }

    static SoundInfo Ask(string path)
    {
        using var p = Start(Probe, ["-v", "error", "-select_streams", "a:0", "-show_entries",
            "stream=codec_name,sample_rate,channels,duration,bit_rate:format=duration,bit_rate", "-of", "json", "file:" + path], input: false);
        var errors = p.StandardError.ReadToEndAsync();
        var json = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidDataException($"{Path.GetFileName(path)} cannot be read: {errors.Result.Trim()}");
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0) throw new InvalidDataException($"{Path.GetFileName(path)} has no sound.");
        var stream = streams[0];
        var format = doc.RootElement.TryGetProperty("format", out var f) ? f : default;
        var seconds = Number(stream, "duration") ?? Number(format, "duration") ?? 0;
        return new SoundInfo(TimeSpan.FromSeconds(seconds), (int)(Number(stream, "sample_rate") ?? 0), (int)(Number(stream, "channels") ?? 0),
            CodecName(stream.TryGetProperty("codec_name", out var c) ? c.GetString() : null), (long?)(Number(stream, "bit_rate") ?? Number(format, "bit_rate")));
    }

    static double? Number(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        var text = v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
    }

    /// <summary>The names the details of a note show, the same as on Windows.</summary>
    static string? CodecName(string? codec) => codec switch
    {
        null => null,
        _ when codec.StartsWith("pcm_", StringComparison.Ordinal) => "PCM",
        "mp3" => "MP3",
        "aac" => "AAC",
        "alac" => "ALAC",
        "opus" => "Opus",
        "flac" => "FLAC",
        _ => null,
    };

    /// <summary>
    /// Encodes samples (32-bit float, interleaved) into a new file; its extension sets the format: .wav as 16-bit PCM, anything
    /// else as AAC. Throws when the encoder gives up.
    /// </summary>
    public static void Encode(SampleReader read, int sampleRate, int channels, string target, int bitRate)
    {
        var samples = new float[16384 * channels];
        Encode("f32le", sampleRate, channels, target, bitRate, buffer =>
        {
            var wanted = Math.Min(samples.Length, buffer.Length / 4);
            var n = read(samples, 0, wanted);
            MemoryMarshal.AsBytes(samples.AsSpan(0, n)).CopyTo(buffer);
            return n * 4;
        });
    }

    public delegate int ByteReader(Span<byte> buffer);

    /// <summary>The same with bytes of any raw sample format FFmpeg knows.</summary>
    public static void Encode(string sampleFormat, int sampleRate, int channels, string target, int bitRate, ByteReader read)
    {
        List<string> args = ["-v", "error", "-y", "-f", sampleFormat, "-ar", Text(sampleRate), "-ac", Text(channels), "-i", "pipe:0", "-map_metadata", "-1"];
        if (Path.GetExtension(target).Equals(".wav", StringComparison.OrdinalIgnoreCase)) args.AddRange(["-c:a", "pcm_s16le", "-bitexact"]);
        else
        {
            // The same two sample rates as on Windows, so that a recording comes out the same wherever it is edited.
            if (sampleRate is not (44100 or 48000)) args.AddRange(["-ar", 44100 % sampleRate == 0 ? "44100" : "48000"]);
            args.AddRange(["-c:a", "aac", "-b:a", Text(bitRate), "-movflags", "+faststart"]);
        }
        args.Add("file:" + target);
        using var p = Start(Encoder, args, input: true);
        var errors = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEndAsync();
        try
        {
            var buffer = new byte[1 << 16];
            try
            {
                using var to = p.StandardInput.BaseStream;
                for (int n; (n = read(buffer)) > 0;) to.Write(buffer, 0, n);
            }
            catch (IOException) when (p.WaitForExit(2000)) { /* the encoder ended early; its message says why */ }
            p.WaitForExit();
        }
        finally { Kill(p); }
        _ = output.Result;
        if (p.ExitCode != 0 || !File.Exists(target)) throw new InvalidOperationException($"FFmpeg could not write {Path.GetFileName(target)}: {errors.Result.Trim()}");
    }

    static string Text(int n) => n.ToString(CultureInfo.InvariantCulture);

    public static Process StartDecoder(string path, double from, int channels, int sampleRate)
    {
        List<string> args = ["-v", "error", "-nostdin"];
        if (from > 0) args.AddRange(["-ss", from.ToString("0.######", CultureInfo.InvariantCulture)]);
        args.AddRange(["-i", "file:" + path, "-map", "0:a:0", "-ac", Text(channels), "-ar", Text(sampleRate), "-f", "f32le", "pipe:1"]);
        return Start(Encoder, args, input: false);
    }

    static Process Start(string exe, IEnumerable<string> args, bool input)
    {
        var start = new ProcessStartInfo(exe) { RedirectStandardInput = input, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) start.ArgumentList.Add(a);
        try { return Process.Start(start) ?? throw new InvalidOperationException($"{exe} did not start"); }
        catch (System.ComponentModel.Win32Exception ex) { throw new InvalidOperationException($"{Path.GetFileName(exe)} was not found. Jotter needs FFmpeg to read recordings; install the package \"ffmpeg\".", ex); }
    }

    public static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { /* it ended by itself meanwhile */ }
    }
}

/// <summary>The decoded sound of a recording as a stream of 32-bit samples, read from FFmpeg as it goes. Not for several threads at once.</summary>
sealed class DecodedSound : IDisposable
{
    /// <summary>Up to here, reading on and dropping the samples is quicker than starting the decoder anew.</summary>
    const double ReadOnSeconds = 30;

    readonly string path;
    System.Diagnostics.Process? decoder;
    Task<string>? errors;
    Stream? stream;
    double startedAt;
    long framesRead;
    volatile bool disposed;

    public TimeSpan Length { get; }
    public int SampleRate { get; }
    public int Channels { get; }

    /// <param name="maxChannels">More channels than that are mixed down.</param>
    public DecodedSound(string path, int maxChannels = int.MaxValue)
    {
        this.path = path;
        var info = Ffmpeg.Read(path);
        Length = info.Length;
        SampleRate = info.SampleRate > 0 ? info.SampleRate : 44100;
        Channels = Math.Clamp(info.Channels, 1, Math.Max(1, maxChannels));
    }

    double Place => startedAt + framesRead / (double)SampleRate;

    /// <summary>The next samples come from there on.</summary>
    public void Seek(double seconds)
    {
        seconds = Math.Max(0, seconds);
        if (decoder == null) { startedAt = seconds; framesRead = 0; return; }
        var ahead = seconds - Place;
        if (ahead >= 0 && ahead <= ReadOnSeconds)
        {
            var drop = (long)Math.Round(ahead * SampleRate) * Channels;
            var buffer = new float[16384 * Channels];
            while (drop > 0 && Read(buffer, 0, (int)Math.Min(buffer.Length, drop)) is var n and > 0) drop -= n;
            return;
        }
        End();
        startedAt = seconds; framesRead = 0;
    }

    /// <summary>Fills whole frames, fewer than asked for only at the end. Throws when the recording cannot be decoded.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        count -= count % Channels;
        if (count <= 0 || disposed) return 0;
        if (decoder == null)
        {
            decoder = Ffmpeg.StartDecoder(path, startedAt, Channels, SampleRate);
            errors = decoder.StandardError.ReadToEndAsync();
            stream = decoder.StandardOutput.BaseStream;
        }
        int have;
        try { have = stream!.ReadAtLeast(MemoryMarshal.AsBytes(buffer.AsSpan(offset, count)), count * 4, throwOnEndOfStream: false); }
        catch (Exception) when (disposed) { return 0; }
        var frames = have / (4 * Channels);
        framesRead += frames;
        if (framesRead == 0) CheckDecoder();
        return frames * Channels;
    }

    /// <summary>No sound at all: because there is none, or because the file cannot be decoded? What was decoded of a damaged file counts.</summary>
    void CheckDecoder()
    {
        if (disposed || startedAt > 0) return;
        decoder!.WaitForExit();
        if (decoder.ExitCode != 0) throw new InvalidDataException($"{Path.GetFileName(path)} cannot be decoded: {errors!.Result.Trim()}");
    }

    void End()
    {
        if (decoder is not { } d) return;
        decoder = null;
        Ffmpeg.Kill(d);
        d.Dispose();
    }

    /// <summary>Also while another thread waits in <see cref="Read"/>: it then gets 0.</summary>
    public void Dispose()
    {
        disposed = true;
        End();
    }
}
