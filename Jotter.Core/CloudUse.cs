namespace Jotter.Core;

/// <summary>
/// Which recordings an online service transcribes: all, none, or with "Use Cloud for long recordings (>2m) only" the long ones,
/// while the model on the device does the others. Same rule as in the Android app (CloudUse.kt); the cases are in
/// testdata/shared/cloud-use.json.
/// </summary>
public static class CloudUse
{
    /// <summary>From this length on, inclusive, a recording counts as long; the filter ">2m" uses the same limit.</summary>
    public static readonly TimeSpan Long = TimeSpan.FromMinutes(2);

    /// <summary>A recording of unknown length does not count as long: its audio stays on the device.</summary>
    public static bool IsLong(TimeSpan? length) => length >= Long;

    /// <param name="online">Transcription by the online service is chosen.</param>
    /// <param name="longOnly">Only for long recordings; decides alone when it is on, whichever way is chosen.</param>
    public static bool GoesOnline(bool online, bool longOnly, TimeSpan? length) => longOnly ? IsLong(length) : online;
}

/// <summary>Sends the long recordings to one transcriber and the others to another one.</summary>
/// <param name="chosen">Told before each recording: true when it goes to <paramref name="forLong"/>.</param>
public sealed class ByLengthTranscriber(ITranscriber forLong, ITranscriber forShort, Action<bool>? chosen = null) : ITranscriber
{
    public async Task<string> TranscribeAsync(Stream wav16kMono, CancellationToken ct = default)
    {
        if (!wav16kMono.CanSeek) wav16kMono = new MemoryStream(await ApiTranscriber.ReadAllAsync(wav16kMono, ct));
        var isLong = CloudUse.IsLong(LengthOf(wav16kMono));
        chosen?.Invoke(isLong);
        return await (isLong ? forLong : forShort).TranscribeAsync(wav16kMono, ct);
    }

    /// <summary>The length of a 16 kHz mono 16-bit WAV, from its size.</summary>
    static TimeSpan LengthOf(Stream wav) => TimeSpan.FromSeconds(Math.Max(0, wav.Length - wav.Position - 44) / 32000.0);
}
