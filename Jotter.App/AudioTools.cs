using System.IO;
using Jotter.Core;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Jotter.App;

public class AudioTools : IAudioTools
{
    static AudioTools() => MediaFoundationApi.Startup();

    public Stream DecodeTo16kWav(string path)
    {
        using var reader = new MediaFoundationReader(path);
        ISampleProvider sp = reader.ToSampleProvider();
        if (sp.WaveFormat.Channels > 1) sp = new MultiplexingSampleProvider(new[] { sp }, 1); // keep the first channel only
        sp = new WdlResamplingSampleProvider(sp, 16000);
        var ms = new MemoryStream();
        WaveFileWriter.WriteWavFileToStream(ms, new SampleToWaveProvider16(sp));
        ms.Position = 0;
        return ms;
    }

    /// <summary>Normalizes to about -20 dBFS RMS while keeping peaks below -1 dBFS.</summary>
    public void NormalizeInPlace(string path)
    {
        // The AAC encoder writes an MP4 container: only an .m4a may get that. A .wav is written as WAV again. Other formats
        // (.mp3, .flac, .ogg, raw .aac) cannot be re-encoded in their own format here, so they are left as they are rather than
        // getting AAC data under the wrong extension, which many players cannot open.
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".m4a" or ".wav")) { Log.Info($"Normalizing skipped for {ext} files (format kept): {path}"); return; }
        float[] data; WaveFormat fmt;
        using (var reader = new MediaFoundationReader(path))
        {
            var sp = reader.ToSampleProvider();
            fmt = sp.WaveFormat;
            var list = new List<float>();
            var buf = new float[fmt.SampleRate * fmt.Channels];
            int n;
            while ((n = sp.Read(buf, 0, buf.Length)) > 0) list.AddRange(buf.AsSpan(0, n).ToArray());
            data = list.ToArray();
        }
        if (data.Length == 0) return;
        double sum = 0; float peak = 0;
        foreach (var s in data) { sum += s * s; peak = Math.Max(peak, Math.Abs(s)); }
        var rms = Math.Sqrt(sum / data.Length);
        if (rms < 1e-6 || peak < 1e-6) return;
        var gain = Math.Min(0.1 / rms, 0.89 / peak);          // -20 dBFS RMS target, peak max -1 dBFS
        gain = Math.Min(gain, 10);
        if (Math.Abs(gain - 1) < 0.05) return;
        for (int i = 0; i < data.Length; i++) data[i] *= (float)gain;

        var tmp = path + ".tmp" + ext;
        var wave16 = new SampleToWaveProvider16(new FloatArrayProvider(data, fmt));
        try
        {
            if (ext == ".wav") WaveFileWriter.CreateWaveFile(tmp, wave16);
            else MediaFoundationEncoder.EncodeToAac(wave16, tmp, 96000);
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }   // the original is only replaced by a complete file
    }

    sealed class FloatArrayProvider(float[] d, WaveFormat f) : ISampleProvider
    {
        int pos;
        public WaveFormat WaveFormat => f;
        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, d.Length - pos);
            Array.Copy(d, pos, buffer, offset, n); pos += n; return n;
        }
    }
}
