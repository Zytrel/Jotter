namespace Jotter.Core;

/// <summary>
/// "Skip silence during playback": which stretches of a recording the player leaves out, and how to move in it then. The file is
/// never changed (that is <see cref="SilenceTrim"/>). Same rules as in the Android app (SilenceSkip.kt). All times in milliseconds.
/// </summary>
public static class SilenceSkip
{
    /// <summary>This much of the silence is still heard after a sound, so that no word loses its end and sentences stay apart.</summary>
    public const int AfterSoundMs = 350;
    /// <summary>And this much before the next one, for a soft beginning.</summary>
    public const int BeforeSoundMs = 250;
    /// <summary>Less than this is not worth a jump.</summary>
    public const int MinMs = 1000;

    const float Inaudible = 0.005f;   // 46 dB below the loud parts nothing is missed
    const int Gap = 2, SoundWindows = 3;   // 60 ms of sound, with gaps of up to 40 ms in it, is something to hear

    /// <summary>
    /// The stretches to leave out, from the loudness per <see cref="Pauses.WindowMs"/>; also at the start and the end. More careful
    /// than <see cref="Pauses.Find"/>, which takes anything much quieter than the speech for silence: what stands out from the
    /// noise of its pause (a whispered word, somebody further away) is heard. When in doubt the sound stays.
    /// </summary>
    public static List<Pause> Find(IReadOnlyList<float> levels)
    {
        var skips = new List<Pause>();
        var (loud, threshold) = Pauses.Limits(levels);
        foreach (var (from, to) in Pauses.Quiet(levels, threshold))
        {
            if ((to - from) * Pauses.WindowMs < MinMs) continue;
            var sorted = new float[to - from];
            for (var i = from; i < to; i++) sorted[i - from] = levels[i];
            Array.Sort(sorted);
            var limit = Math.Min(threshold, Math.Max(loud * Inaudible, sorted[sorted.Length / 5] * 2));
            void Add(int start, int end)
            {
                var first = start == 0 ? 0 : start * Pauses.WindowMs + AfterSoundMs;
                var last = end * Pauses.WindowMs - BeforeSoundMs;
                if (last - first >= MinMs) skips.Add(new(first, last));
            }
            var silentFrom = from;
            for (var i = from; i < to;)
            {
                if (levels[i] <= limit) { i++; continue; }
                int sound = 0, end = i;   // the sound that begins here
                for (var k = i; k < to && k - end <= Gap; k++) if (levels[k] > limit) { sound++; end = k + 1; }
                if (sound >= SoundWindows) { Add(silentFrom, i); silentFrom = end; }
                i = end;
            }
            Add(silentFrom, to);
        }
        return skips;
    }

    // The ranges are disjoint and ordered. Do not walk from the start of the recording for every decoder buffer.
    internal static int FirstEndingAfter(double position, IReadOnlyList<Pause> skips)
    {
        int lo = 0, hi = skips.Count;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (skips[mid].End <= position) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>Where playback goes on from this position: behind the silence when it lies in one.</summary>
    public static double From(double position, IReadOnlyList<Pause> skips)
    {
        var i = FirstEndingAfter(position, skips);
        return i < skips.Count && skips[i].Start <= position ? skips[i].End : position;
    }

    /// <summary>
    /// The position this much listening time later, or earlier when <paramref name="by"/> is negative: what is left out does not count.
    /// Going back by a fixed time would otherwise end in the silence before, and from there playback jumps ahead again. Not
    /// limited to the recording.
    /// </summary>
    public static double Move(double position, double by, IReadOnlyList<Pause> skips)
    {
        var first = FirstEndingAfter(position, skips);
        if (by >= 0)
        {
            for (var i = first; i < skips.Count; i++)
            {
                var s = skips[i];
                if (position + by < s.Start) break;
                by -= Math.Max(0, s.Start - position);
                position = s.End;
            }
            return position + by;
        }
        for (var i = Math.Min(first, skips.Count - 1); i >= 0; i--)
        {
            var s = skips[i];
            if (s.Start >= position) continue;
            if (position + by >= s.End) break;
            by += Math.Max(0, position - s.End);
            position = s.Start;
        }
        return position + by;
    }
}

/// <summary>
/// Leaves the silent stretches out of the sound of a player, to the sample: it sits between the decoder and the output and jumps
/// ahead in the decoder. It also knows which place of the recording is heard after so much sound, which the sound card cannot tell.
/// </summary>
public sealed class SkippingSource(int sampleRate, int channels, TimeStretcher.Source read, Action<double> seek)
{
    readonly int fade = Math.Max(1, sampleRate / 200);   // 5 ms: a cut in a noisy room would click
    readonly object gate = new();
    readonly List<(double Heard, double Place)> places = [(0, 0)];   // from "Heard" ms of sound on, "Place" is played
    IReadOnlyList<Pause> skips = [];
    double origin;      // where the decoder was sent last
    long decoded;       // frames read since then
    long delivered;     // frames given out since Reset
    bool jumped;

    /// <summary>What to leave out from now on, in order; may be set while playing.</summary>
    public IReadOnlyList<Pause> Skips { get { lock (gate) return skips; } set { lock (gate) skips = value; } }

    /// <summary>The decoder was sent to this place from outside. Not while <see cref="Read"/> runs.</summary>
    public void Reset(double place)
    {
        lock (gate)
        {
            origin = place; decoded = delivered = 0; jumped = false;
            places.Clear(); places.Add((0, place));
        }
    }

    /// <summary>The place in the recording that is heard after this many milliseconds of sound since <see cref="Reset"/>.</summary>
    public double PlaceAt(double heard)
    {
        lock (gate)
        {
            var i = places.Count - 1;
            while (i > 0 && places[i].Heard > heard) i--;
            return places[i].Place + heard - places[i].Heard;
        }
    }

    /// <summary>Like the decoder: interleaved samples, fewer than asked for only at the end.</summary>
    public int Read(float[] buffer, int offset, int count)
    {
        var done = 0;
        while (done < count)
        {
            var place = origin + decoded * 1000.0 / sampleRate;
            var ranges = Skips;
            var index = SilenceSkip.FirstEndingAfter(place + 0.001, ranges);
            Pause? next = index < ranges.Count ? ranges[index] : null;
            var left = next is { } n ? (long)Math.Ceiling((n.Start - place) * sampleRate / 1000) : long.MaxValue;
            if (left <= 0)
            {
                place = next!.Value.End;
                seek(place);
                lock (gate)
                {
                    origin = place; decoded = 0; jumped = true;
                    places.Add((delivered * 1000.0 / sampleRate, place));
                }
                continue;
            }
            var got = read(buffer, offset + done, (int)Math.Min(count - done, Math.Min(left, int.MaxValue / channels) * channels));
            if (got <= 0) break;
            var frames = got / channels;
            void Turn(long frame, float gain) { for (var c = 0; c < channels; c++) buffer[offset + done + (int)frame * channels + c] *= gain; }
            if (jumped) for (var i = 0; i < frames && decoded + i < fade; i++) Turn(i, (decoded + i) / (float)fade);
            for (var i = Math.Max(0, left - fade); i < frames; i++) Turn(i, (left - i) / (float)fade);
            decoded += frames;
            lock (gate) delivered += frames;
            done += got;
        }
        return done;
    }
}
