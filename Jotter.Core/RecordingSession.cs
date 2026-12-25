using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Jotter.Core;

/// <summary>A microphone of this computer.</summary>
public sealed record Microphone(string Id, string Name);

/// <summary>An open microphone. Its sound comes as 16-bit mono samples on a thread of its own.</summary>
public interface IMicrophoneCapture : IDisposable
{
    /// <summary>A piece of sound. The memory is only valid during the call.</summary>
    event Action<ReadOnlyMemory<byte>>? Data;
    /// <summary>The microphone ended by itself: unplugged, switched off, taken by the system.</summary>
    event Action<Exception?>? Ended;
    void Start();
}

/// <summary>Recording on this computer. All members block for a moment: call them off the UI thread.</summary>
public interface IAudioRecorder
{
    /// <summary>The name of the microphone the system uses by default (null: there is none), and all that are connected.</summary>
    (string? Default, IReadOnlyList<Microphone> All) Microphones();
    /// <summary>Opens a microphone; "" = the system's default. Throws when there is none or the system does not allow it.</summary>
    IMicrophoneCapture Open(string microphoneId, int sampleRate);
    /// <summary>Encodes a raw recording (see <see cref="RawWav"/>) as .m4a. Throws when the result is not complete.</summary>
    void EncodeM4a(string wav, string target, int bitRate);
    /// <summary>Keeps the computer from going to sleep by itself while a recording runs.</summary>
    void KeepAwake(bool on);
}

/// <summary>
/// The file a recording goes into while it runs: 16-bit mono PCM behind a 44-byte WAV header. How long the file really is counts,
/// not what the header says, so a file that was cut off by a crash is as good as one that was closed.
/// </summary>
public static class RawWav
{
    public const int HeaderSize = 44;

    public static byte[] Header(int sampleRate, long dataBytes)
    {
        var size = (uint)Math.Min(dataBytes, uint.MaxValue - HeaderSize);
        var h = new byte[HeaderSize];
        "RIFF"u8.CopyTo(h); "WAVEfmt "u8.CopyTo(h.AsSpan(8)); "data"u8.CopyTo(h.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), size + HeaderSize - 8);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(24), (uint)sampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(28), (uint)sampleRate * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(32), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(34), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(40), size);
        return h;
    }

    /// <summary>Opens the sound of a raw recording: the stream stands at the first sample.</summary>
    public static (FileStream Sound, int SampleRate) Open(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        try
        {
            var h = new byte[HeaderSize];
            file.ReadExactly(h);
            var rate = BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(24));
            if (!h.AsSpan(0, 4).SequenceEqual("RIFF"u8) || rate is < 8_000 or > 192_000) throw new InvalidDataException("Not a raw recording: " + path);
            return (file, rate);
        }
        catch { file.Dispose(); throw; }
    }

    /// <summary>How long the sound in the file is, by the size of the file.</summary>
    public static TimeSpan Length(string path)
    {
        var (sound, rate) = Open(path);
        using (sound) return TimeSpan.FromSeconds((sound.Length - HeaderSize) / 2 / (double)rate);
    }
}

/// <summary>
/// A running recording: writes what the microphone hears straight into a file (see <see cref="RawWav"/>), so that at most the last
/// second is lost when Jotter or the computer ends. Writing happens on a thread of its own; a slow disk never makes the microphone wait.
/// When the microphone goes away or the disk is full, the recording ends by itself and keeps everything up to then.
/// </summary>
public sealed class RecordingSession : IDisposable
{
    /// <summary>The recording ends itself before the disk is full: saving it needs room as well.</summary>
    public const long SpareBytes = 100_000_000;
    /// <summary>Sound for this long is one bar of the level display.</summary>
    public const int LevelMs = 100;
    const int LevelsKept = 400;

    readonly IMicrophoneCapture microphone;
    readonly FileStream file;
    readonly int sampleRate;
    readonly Func<long> freeBytes;
    readonly BlockingCollection<byte[]> queue = new();
    readonly Thread writer;
    readonly object gate = new();
    readonly List<float> levels = new();
    long written, queued;   // bytes of sound
    int peak, peakSamples, silentLevels;
    volatile bool paused, closing;
    int ended;

    /// <summary>It ended by itself, or was closed.</summary>
    public bool HasEnded => Volatile.Read(ref ended) != 0;

    public string Path { get; }
    public DateTime StartedAt { get; }

    /// <summary>The recording ended by itself (at most once, on one of its own threads: never call <see cref="Dispose"/> from here); what was recorded is in the file after <see cref="Dispose"/>.</summary>
    public event Action<Exception?>? Ended;

    /// <param name="path">A new file; it must not exist yet.</param>
    /// <param name="freeBytes">Free room on the disk of that file.</param>
    public RecordingSession(IMicrophoneCapture microphone, string path, int sampleRate, DateTime startedAt, Func<long> freeBytes)
    {
        this.microphone = microphone; this.sampleRate = sampleRate; this.freeBytes = freeBytes;
        Path = path; StartedAt = startedAt;
        file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16);
        Secure();
        writer = new Thread(Write) { IsBackground = true, Name = "Recording" };
        writer.Start();
        microphone.Data += Heard;
        microphone.Ended += End;
        try { microphone.Start(); }
        catch { Dispose(); try { File.Delete(path); } catch { /* empty: removed at the next start */ } throw; }
    }

    /// <summary>While paused, what the microphone hears is dropped.</summary>
    public bool Paused { get => paused; set => paused = value; }

    /// <summary>How much was recorded, without the pauses.</summary>
    public TimeSpan Elapsed => TimeSpan.FromSeconds(Interlocked.Read(ref queued) / 2 / (double)sampleRate);

    /// <summary>The loudest moment of each tenth of a second, 0 to 1, newest last.</summary>
    public float[] Levels { get { lock (gate) return levels.ToArray(); } }

    /// <summary>Exact silence for ten seconds: a muted or blocked microphone, not a quiet room.</summary>
    public bool Silent { get { lock (gate) return silentLevels >= 10_000 / LevelMs; } }

    /// <summary>How much longer can be recorded.</summary>
    public TimeSpan Left => TimeSpan.FromSeconds(Math.Max(0, freeBytes() - SpareBytes) / (double)(sampleRate * 2));

    void Heard(ReadOnlyMemory<byte> data)
    {
        if (paused || closing || data.Length < 2) return;
        var piece = data[..(data.Length & ~1)].ToArray();
        Measure(piece);
        try { queue.Add(piece); Interlocked.Add(ref queued, piece.Length); }
        catch (InvalidOperationException) { /* closed meanwhile */ }
    }

    void Measure(byte[] piece)
    {
        lock (gate)
            for (var i = 0; i < piece.Length; i += 2)
            {
                peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(piece.AsSpan(i))));
                if (++peakSamples < sampleRate * LevelMs / 1000) continue;
                levels.Add(Math.Min(1f, peak / 32767f));
                if (levels.Count > LevelsKept) levels.RemoveAt(0);
                silentLevels = peak == 0 ? silentLevels + 1 : 0;
                peak = peakSamples = 0;
            }
    }

    void Write()
    {
        try
        {
            long safe = 0;
            foreach (var piece in queue.GetConsumingEnumerable())
            {
                file.Write(piece);
                written += piece.Length;
                if (written - safe < sampleRate * 2) continue;   // once a second onto the disk itself, with a header that fits
                Secure();
                safe = written;
                if (freeBytes() < SpareBytes) throw new IOException("The disk is almost full.");
            }
        }
        catch (Exception ex)
        {
            closing = true;
            End(ex);
        }
    }

    void Secure()
    {
        file.Position = 0;
        file.Write(RawWav.Header(sampleRate, written));
        file.Position = RawWav.HeaderSize + written;
        file.Flush(flushToDisk: true);
    }

    void End(Exception? ex)
    {
        if (closing && ex == null) return;
        if (Interlocked.Exchange(ref ended, 1) == 0) Ended?.Invoke(ex);
    }

    bool disposed;

    /// <summary>Ends the recording and closes its file. Everything that was heard is in it then. Blocks for a moment.</summary>
    public void Dispose()
    {
        lock (queue) { if (disposed) return; disposed = true; }
        Interlocked.Exchange(ref ended, 1);   // from here on it is not "by itself" any more
        try { microphone.Dispose(); } catch (Exception ex) { Log.Error("Closing the microphone failed", ex); }
        closing = true;
        queue.CompleteAdding();
        writer.Join();
        try { Secure(); } catch (Exception ex) { Log.Error("Closing the recording failed; what is on the disk stays", ex); }
        try { file.Dispose(); } catch (Exception ex) { Log.Error("Closing the recording failed; what is on the disk stays", ex); }
    }
}
