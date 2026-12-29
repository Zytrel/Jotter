using System.Collections.Concurrent;
using System.Globalization;

namespace Jotter.Core;

/// <summary>
/// The folder running recordings are written to, outside the audio folder, so that no scan, sync or other program touches them. A
/// recording leaves it only when it is complete in the audio folder. What a crash leaves here is saved at the next start.
/// </summary>
public sealed class RecordingStore(string dir)
{
    public static string DefaultDir { get; } = Path.Combine(Path.GetDirectoryName(Settings.LogPath)!, "recording");

    const string TimeFormat = "yyyyMMdd-HHmmss";
    /// <summary>A recording on its way into the audio folder has this ending, which nothing lists or syncs.</summary>
    internal const string Arriving = ".recording.tmp";

    /// <summary>Recordings that run now. They are nobody's leftovers, however empty their file still looks.</summary>
    readonly ConcurrentDictionary<string, bool> running = new();

    /// <summary>The path for a new recording, which counts as running until it is saved. Its name holds the start and the bitrate it will be encoded with.</summary>
    public string New(DateTime startedAt, int bitRate)
    {
        Directory.CreateDirectory(dir);
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(dir, $"{startedAt.ToString(TimeFormat, CultureInfo.InvariantCulture)}-{bitRate / 1000}-{n}.wav");
            if (!File.Exists(path) && running.TryAdd(path, true)) return path;
        }
    }

    /// <summary>Recordings that did not make it into the audio folder yet, oldest first; not the ones that still run.</summary>
    public IReadOnlyList<string> Leftovers()
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.wav").Where(f => !running.ContainsKey(f)).Order(StringComparer.Ordinal).ToList() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Looking for unsaved recordings failed", ex); return []; }
    }

    /// <summary>Free room for a running recording. A disk that does not say counts as empty: the recording goes on until writing fails.</summary>
    public long FreeBytes()
    {
        try { return new DriveInfo(Path.GetFullPath(dir)).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return 1_000_000_000_000; }
    }

    static (DateTime Start, int BitRate) Parse(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var parts = name.Split('-');
        var start = name.Length >= 15 && DateTime.TryParseExact(name[..15], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : File.GetCreationTime(path);
        var bitRate = parts.Length > 2 && int.TryParse(parts[2], out var kbps) ? RecordingFormat.ValidBitRate(kbps * 1000) : RecordingFormat.DefaultBitRate;
        return (start, bitRate);
    }

    /// <summary>
    /// Encodes a recording and puts it into the audio folder under the name of an untitled recording ("2026-12-25 1640"). The raw
    /// file is only deleted when the new one is complete there; if anything fails before that, it stays and this can be called
    /// again. When only the encoder fails, the recording is saved as .wav. Returns the note's name; null when nothing was recorded.
    /// The recording must have ended. Blocks: call off the UI thread.
    /// </summary>
    public string? Save(string wav, string audioFolder, IAudioRecorder recorder)
    {
        running.TryRemove(wav, out _);   // if saving fails, it is a leftover from here on
        if (new FileInfo(wav).Length <= RawWav.HeaderSize || RawWav.Length(wav) < TimeSpan.FromMilliseconds(100)) { File.Delete(wav); return null; }
        var (start, bitRate) = Parse(wav);
        var encoded = Path.ChangeExtension(wav, ".m4a");
        var extension = ".m4a";
        try { File.Delete(encoded); recorder.EncodeM4a(wav, encoded, bitRate); }
        catch (Exception ex) { Log.Error("Encoding the recording failed, saving it as .wav: " + wav, ex); extension = ".wav"; }
        var arriving = Path.Combine(audioFolder, Path.GetFileNameWithoutExtension(wav) + Arriving);
        try
        {
            if (extension == ".m4a") File.Copy(encoded, arriving, overwrite: true);
            else using (var sound = new RawSound(wav)) sound.SaveWav(arriving);
            using (var f = new FileStream(arriving, FileMode.Open, FileAccess.Write)) f.Flush(flushToDisk: true);
            File.SetLastWriteTime(arriving, File.GetLastWriteTime(wav));   // when it was recorded, also when it is saved a day later
            var name = MoveIn(arriving, audioFolder, start, extension);
            Log.Info($"Recording saved: {name}{extension}");
            // It is safe now. A raw file that cannot be deleted would come back as a second note at the next start.
            try { File.Delete(wav); } catch (Exception ex) { Log.Error("Deleting the raw recording failed: " + wav, ex); }
            return name;
        }
        finally
        {
            foreach (var rest in new[] { arriving, encoded }) try { File.Delete(rest); } catch (Exception ex) { Log.Error("Deleting a temporary file failed: " + rest, ex); }
        }
    }

    /// <summary>Gives a file that has arrived in the folder completely its name: time and counter, and the title when it has one. Returns the note's name.</summary>
    internal static string MoveIn(string arriving, string audioFolder, DateTime start, string extension, string? title = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            var names = Directory.GetFiles(audioFolder).Where(f => f != arriving).Select(f => Path.GetFileNameWithoutExtension(f)!).ToList();
            var counter = NoteNaming.NextCounter(start, names);
            var name = title != null ? NoteNaming.Build(start, counter, title) : NoteNaming.Prefix(start) + (counter > 1 ? $" ({counter})" : "");
            try { File.Move(arriving, Path.Combine(audioFolder, name + extension)); return name; }
            catch (IOException) when (attempt < 5 && File.Exists(Path.Combine(audioFolder, name + extension))) { /* another recording took the name just now */ }
        }
    }
}
