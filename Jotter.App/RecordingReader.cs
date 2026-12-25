using System.IO;
using Jotter.Core;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace Jotter.App;

/// <summary>
/// Reads a recording for the open note (length, waveform) through a file handle of our own, which <see cref="Stream.Dispose()"/>
/// closes. Given only the path, Media Foundation opens the file itself and closes it when it likes: a reader that is stopped in
/// the middle, because a run begins, could hold a new recording for seconds, and its processed version could not take its place.
/// </summary>
sealed class RecordingReader(FileStream file) : StreamMediaFoundationReader(file)
{
    /// <summary>The kinds Jotter edits are read this way. The others are never replaced, and some need their file name to be recognized.</summary>
    public static MediaFoundationReader Open(string path)
    {
        if (!Loudness.CanNormalize(path)) return new MediaFoundationReader(path);
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        try { return new RecordingReader(file); }
        catch (Exception ex)
        {
            file.Dispose();
            Log.Info($"Reading {path} by its name instead: {ex.Message}");
            return new MediaFoundationReader(path);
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
