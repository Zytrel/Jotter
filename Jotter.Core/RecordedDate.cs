using System.Globalization;

namespace Jotter.Core;

/// <summary>
/// The recording date of a note as it is fixed on Drive: a property of its recording (of the transcript for a note without one),
/// written with the first upload and never changed afterwards. A name can be changed by hand and a file's time moves with every
/// sync; this stays. The value is the time of day where it was recorded, like the time in a name, so that every device shows
/// the same whatever its time zone. android/core RecordedDate does the same.
/// </summary>
public static class RecordedDate
{
    public const string Property = "jotterRecorded";

    /// <summary>
    /// How many notes from before this property existed get theirs in one sync (two small requests each). The next syncs go on,
    /// so a large folder is through after a while without a burst of requests.
    /// </summary>
    public const int PerSync = 20;

    const string Format = "yyyy-MM-dd'T'HH:mm";

    /// <summary>No phone or watch recorded anything before: such a time comes from a clock that was not set.</summary>
    static readonly DateTime Earliest = new(2000, 1, 1);

    public static string Encode(DateTime recorded) => recorded.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>Null for anything that is no date this version understands: the note is then treated as if it had none.</summary>
    public static DateTime? Decode(string? text) =>
        DateTime.TryParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) && t >= Earliest ? t : null;

    /// <summary>
    /// The value to fix for a file, or null when nothing reliable is known (then nothing is written). The date in the name counts.
    /// A recording without one takes <paramref name="changed"/>, the time its file had on the device that uploaded it: never before
    /// the recording, unlike the time of a downloaded file the same for every device. A transcript's own time says nothing about the
    /// recording. A date before 2000, or after <paramref name="latest"/> (the upload; a day is allowed for time zones), is not believed.
    /// </summary>
    public static string? ToFix(string file, DateTime? changed, DateTime latest)
    {
        var recorded = NoteNaming.RecordedAt(Path.GetFileNameWithoutExtension(file)) ?? (NoteIds.IsTranscript(file) ? null : changed);
        return recorded is { } t && t >= Earliest && t <= latest.AddDays(1) ? Encode(t) : null;
    }
}
