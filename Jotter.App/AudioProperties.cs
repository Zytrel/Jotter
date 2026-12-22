using System.Runtime.InteropServices;
using NAudio.MediaFoundation;

namespace Jotter.App;

/// <summary>What the audio stream of a recording says about itself; null for what it does not tell.</summary>
public sealed record AudioProperties(string? Codec, long? BitsPerSecond, int? SampleRate, int? Channels)
{
    /// <summary>Reads the stream as it is stored, not as it is decoded for playback. Blocks: call off the UI thread.</summary>
    public static AudioProperties Read(string path)
    {
        MediaFoundationApi.Startup();
        MediaFoundationInterop.MFCreateSourceReaderFromURL(path, null, out var reader);
        try
        {
            reader.GetNativeMediaType(MediaFoundationInterop.MF_SOURCE_READER_FIRST_AUDIO_STREAM, 0, out var native);
            var type = new MediaType(native);
            try
            {
                var bytesPerSecond = Value(() => type.AverageBytesPerSecond);
                return new(CodecName(Value<Guid>(() => type.SubType)), bytesPerSecond * 8L, Value(() => type.SampleRate), Value(() => type.ChannelCount));
            }
            finally { Marshal.ReleaseComObject(native); }
        }
        finally { Marshal.ReleaseComObject(reader); }
    }

    static T? Value<T>(Func<T> read) where T : struct
    {
        try { return read() is var v && !v.Equals(default(T)) ? v : null; }
        catch (COMException) { return null; }   // the attribute is not set
    }

    /// <summary>The first part of an audio subtype GUID is the codec's Windows format tag.</summary>
    static string? CodecName(Guid? subType) => subType is not { } id ? null : BitConverter.ToUInt32(id.ToByteArray(), 0) switch
    {
        0x0001 or 0x0003 => "PCM",
        0x0055 => "MP3",
        0x00FF or 0x1600 or 0x1610 => "AAC",
        0x6C61 => "ALAC",
        0x704F => "Opus",
        0xF1AC => "FLAC",
        _ => null,
    };
}
