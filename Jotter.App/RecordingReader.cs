using System.IO;
using Jotter.Core;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace Jotter.App;

/// <summary>
/// Reads a recording for the open note (length, waveform) through a file handle of our own, which <see cref="Stream.Dispose()"/>
/// closes. Given only the path, Media Foundation opens the file itself and closes it when it likes: a reader that is stopped in
/// the middle, because a run begins, could hold a new recording for seconds, and its processed version could not take its place.
/// <para>
/// Read this way, Windows first takes the quiet 16 kHz mono recordings of a watch for 32 kHz stereo, and says what they are only
/// with the first samples. Everything measured with the first answer was wrong: a quarter of the length, so no silence was found
/// to trim, no thumps, and four times the length afterwards. <see cref="Open"/> therefore reads the first samples itself and
/// starts over: the format and the length are right from the beginning.
/// </para>
/// </summary>
sealed class RecordingReader(FileStream file) : StreamMediaFoundationReader(file)
{
    /// <summary>The kinds Jotter edits are read this way. The others are never replaced, and some need their file name to be recognized.</summary>
    public static MediaFoundationReader Open(string path)
    {
        if (!Loudness.CanNormalize(path)) return new MediaFoundationReader(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        RecordingReader? reader = null;
        try
        {
            reader = new RecordingReader(file);
            reader.Settle(path);
            return reader;
        }
        catch (Exception ex)
        {
            if (reader != null) reader.Dispose(); else file.Dispose();
            Log.Info($"Reading {path} by its name instead: {ex.Message}");
            return new MediaFoundationReader(path);
        }
    }

    // Bytes per second as Windows said at first, and as the first samples say: the length was counted with the first.
    long openedRate = 1, realRate = 1;

    void Settle(string path)
    {
        var opened = WaveFormat;
        var first = new byte[opened.BlockAlign * 1024];
        _ = Read(first, 0, first.Length);
        var real = WaveFormat;
        if (real.AverageBytesPerSecond != opened.AverageBytesPerSecond && real.AverageBytesPerSecond > 0 && opened.AverageBytesPerSecond > 0)
        {
            (openedRate, realRate) = (opened.AverageBytesPerSecond, real.AverageBytesPerSecond);
            Log.Info($"Windows first took this recording for {opened.SampleRate} Hz with {opened.Channels} channel(s); it has {real.SampleRate} Hz with {real.Channels}: {path}");
        }
        Position = 0;
    }

    public override long Length
    {
        get
        {
            var length = base.Length * realRate / openedRate;
            return length - length % WaveFormat.BlockAlign;
        }
    }

    // Called twice: for the format and the length, and again for the first samples.
    protected override IMFSourceReader CreateReader(MediaFoundationReaderSettings settings)
    {
        file.Position = 0;
        return base.CreateReader(settings);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) file.Dispose();
    }
}
