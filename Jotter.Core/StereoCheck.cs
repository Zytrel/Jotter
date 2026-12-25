namespace Jotter.Core;

/// <summary>What a two-channel recording really holds: two channels, or one that should be saved as mono.</summary>
public enum StereoSound { Stereo, Left, Right }

/// <summary>
/// Many microphones report two channels but fill only one, or both with the same sound. Such a recording is saved as mono from
/// the channel that has the sound, so it is never heard on one ear only. Same rule as the Android app (StereoCheck.kt).
/// </summary>
public sealed class StereoCheck
{
    /// <summary>A channel this much weaker (power, 30 dB) than the other over the whole recording is a dead one with some noise.</summary>
    const double Dead = 1e-3;
    /// <summary>Two channels whose difference is this weak (power, 40 dB) are the same sound twice.</summary>
    const double Same = 1e-4;

    double left, right, difference, sum;

    /// <summary>Samples of both channels, interleaved, in whole frames.</summary>
    public void Add(ReadOnlySpan<short> samples)
    {
        for (var i = 0; i + 1 < samples.Length; i += 2)
        {
            double l = samples[i], r = samples[i + 1];
            left += l * l; right += r * r; difference += (l - r) * (l - r); sum += (l + r) * (l + r);
        }
    }

    public StereoSound Result
    {
        get
        {
            var all = left + right;
            if (right <= left * Dead) return StereoSound.Left;   // silence on both as well
            if (left <= right * Dead) return StereoSound.Right;
            // The same sound twice; or with one side upside down, which would cancel out wherever the two are mixed.
            return difference <= all * Same || sum <= all * Same ? StereoSound.Left : StereoSound.Stereo;
        }
    }

    /// <summary>The verdict with its reason for the log: how far the weaker channel and the difference lie below the sound.</summary>
    public string Report
    {
        get
        {
            if (left + right == 0) return "both channels are silent, saved as mono";
            var verdict = Result == StereoSound.Stereo ? "saved in stereo"
                : Math.Min(left, right) <= Math.Max(left, right) * Dead ? $"only the {(Result == StereoSound.Left ? "left" : "right")} channel has sound, saved as mono"
                : "both channels carry the same sound, saved as mono";
            return FormattableString.Invariant($"{verdict} (right against left {Db(right, left)}, difference {Db(difference, left + right)}, sum {Db(sum, left + right)})");
        }
    }

    static string Db(double part, double whole) =>
        part == 0 ? "silent" : whole == 0 ? "only" : FormattableString.Invariant($"{10 * Math.Log10(part / whole):0.0} dB");

    /// <summary>
    /// Brings the sound of a device with any number of channels to two: one goes to both sides, more are mixed alternately to
    /// the left and the right (microphone arrays have no fixed sides).
    /// </summary>
    public static short[] ToStereo(ReadOnlySpan<short> samples, int channels)
    {
        var stereo = new short[samples.Length / channels * 2];
        for (int frame = 0, i = 0; frame < stereo.Length / 2; frame++, i += channels)
        {
            if (channels == 1) { stereo[frame * 2] = stereo[frame * 2 + 1] = samples[i]; continue; }
            int l = 0, r = 0;
            for (var c = 0; c < channels; c++) if (c % 2 == 0) l += samples[i + c]; else r += samples[i + c];
            stereo[frame * 2] = (short)(l / ((channels + 1) / 2));
            stereo[frame * 2 + 1] = (short)(r / (channels / 2));
        }
        return stereo;
    }
}
