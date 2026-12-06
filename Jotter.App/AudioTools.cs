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
        // Two passes over the file instead of holding every sample in memory: a long recording would otherwise need several GB
        // of RAM. The gain and the written samples are the same as before.
        double sum = 0; float peak = 0; long count = 0;
        using (var reader = new MediaFoundationReader(path))
        {
            var sp = reader.ToSampleProvider();
            var buf = new float[sp.WaveFormat.SampleRate * sp.WaveFormat.Channels];
            int n;
            while ((n = sp.Read(buf, 0, buf.Length)) > 0)
            {
                for (int i = 0; i < n; i++) { var s = buf[i]; sum += s * s; peak = Math.Max(peak, Math.Abs(s)); }
                count += n;
            }
        }
        if (count == 0) return;
        var rms = Math.Sqrt(sum / count);
        if (rms < 1e-6 || peak < 1e-6) return;
        var gain = Math.Min(0.1 / rms, 0.89 / peak);          // -20 dBFS RMS target, peak max -1 dBFS
        gain = Math.Min(gain, 10);
        if (Math.Abs(gain - 1) < 0.05) return;

        var tmp = path + ".tmp" + ext;
        try
        {
            using (var reader = new MediaFoundationReader(path))   // closed before the original is replaced
            {
                var wave16 = new SampleToWaveProvider16(new VolumeSampleProvider(reader.ToSampleProvider()) { Volume = (float)gain });
                if (ext == ".wav") WaveFileWriter.CreateWaveFile(tmp, wave16);
                else MediaFoundationEncoder.EncodeToAac(wave16, tmp, 96000);
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }   // the original is only replaced by a complete file
    }
}
