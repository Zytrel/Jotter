using System.Buffers.Binary;
using System.Text.Json;

using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// One message between Jotter and a model helper process. Jotter sends "transcribe", "ask", "cancel" and "answer"; the
/// helper sends "progress", "text", "log", "repair", "gpufailed" and finally "result" or "error".
/// </summary>
public sealed record HostMessage
{
    public string Op { get; init; } = "";
    public string? Text { get; init; }          // result, the next piece of a transcript, log line, error or warning text, user prompt
    public string? System { get; init; }        // system prompt
    public string? ModelDir { get; init; }
    public string? Language { get; init; }
    public string? Model { get; init; }         // Whisper model wanted; in "progress" and "result" the one in use
    public string? CpuModel { get; init; }
    public string? Path { get; init; }          // model file a repair question is about
    public string? Kind { get; init; }          // log level, progress kind or error kind
    public WhisperDevice Device { get; init; }
    public int Number { get; init; }            // percent, or the most tokens of an answer
    public bool Flag { get; init; }             // use the card, the first piece, hung, yes, or "the model could not be loaded"
    public bool UsingGpu { get; init; }
    public IReadOnlyList<TimedWord>? Words { get; init; }   // the words of a transcript with their times
}

/// <summary>Frames on a pipe: length, JSON, length, data (the audio; empty otherwise).</summary>
public static class HostFrames
{
    public static void Write(Stream to, HostMessage message, byte[]? data = null)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message);
        Span<byte> length = stackalloc byte[4];
        lock (to)
        {
            BinaryPrimitives.WriteInt32LittleEndian(length, json.Length); to.Write(length); to.Write(json);
            BinaryPrimitives.WriteInt32LittleEndian(length, data?.Length ?? 0); to.Write(length);
            if (data != null) to.Write(data);
            to.Flush();
        }
    }

    /// <summary>Null when the other side is gone, also in the middle of a frame.</summary>
    public static (HostMessage Message, byte[] Data)? Read(Stream from)
    {
        try
        {
            var message = JsonSerializer.Deserialize<HostMessage>(ReadBlock(from))!;
            return (message, ReadBlock(from));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or JsonException) { return null; }
    }

    static byte[] ReadBlock(Stream from)
    {
        Span<byte> length = stackalloc byte[4];
        from.ReadExactly(length);
        var block = new byte[BinaryPrimitives.ReadInt32LittleEndian(length)];
        from.ReadExactly(block);
        return block;
    }
}
