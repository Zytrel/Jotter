namespace Jotter.Core;

/// <summary>
/// The movement and the heights of the waveform of a running recording (the Android app uses the same numbers). The bars run
/// to the left at an even pace although the levels come in small jerks, and like in the player the loudest bar in sight
/// fills the height: quiet speech shows clearly, and the scale follows softly when it gets louder or quieter.
/// </summary>
public sealed class LiveWave
{
    /// <summary>Levels that come per second.</summary>
    public const double PerSecond = 10;
    /// <summary>The picture stays this many bars behind the newest level: a level that comes late does not stop the movement.</summary>
    public const double Behind = 1.5;
    /// <summary>Further behind than this (the window was hidden) it does not catch up, but goes on from there.</summary>
    public const double TooFar = 6;
    /// <summary>A bar is never measured against less than this, so that the hiss of a quiet room stays small.</summary>
    public const double QuietScale = 0.1;
    /// <summary>The lowest bar, also where nothing was recorded yet.</summary>
    public const double Lowest = 0.06;
    /// <summary>The scale covers most of a change in this time (seconds).</summary>
    public const double ScaleTime = 0.25;
    /// <summary>The bars grow and shrink over this many places at both ends instead of being cut off.</summary>
    public const double EndPlaces = 3;

    /// <summary>How many levels have run in from the right, with the part of the one that is just coming.</summary>
    public double Position { get; private set; }
    /// <summary>The level that fills the height.</summary>
    public double Scale { get; private set; } = QuietScale;

    /// <summary>
    /// Moves on by <paramref name="seconds"/>. <paramref name="count"/> levels were measured since the start, the last of
    /// them are <paramref name="levels"/>, and <paramref name="bars"/> are in sight. False once everything stands still.
    /// </summary>
    public bool Advance(int count, IReadOnlyList<float> levels, int bars, double seconds)
    {
        if (count < Position || count - Position > TooFar) { Jump(count, levels, bars); Position = Math.Max(0, count - Behind); return true; }
        var behind = count - Position;
        // Close to the even pace, a little faster or slower to keep the distance; at the end (a pause) it runs out softly.
        var speed = PerSecond * Math.Min(1 + 0.15 * (behind - Behind), 2 * behind);
        Position = Math.Min(count, Position + Math.Max(0, speed) * seconds);
        var target = Loudest(levels, bars);
        Scale += (target - Scale) * (1 - Math.Exp(-seconds / ScaleTime));
        if (count - Position > 0.01 || Math.Abs(target - Scale) > 0.005 * target) return true;
        (Position, Scale) = (count, target);
        return false;
    }

    /// <summary>Shows the newest state at once, without a movement.</summary>
    public void Jump(int count, IReadOnlyList<float> levels, int bars) => (Position, Scale) = (count, Loudest(levels, bars));

    static double Loudest(IReadOnlyList<float> levels, int bars)
    {
        double max = QuietScale;
        for (var i = Math.Max(0, levels.Count - bars); i < levels.Count; i++) max = Math.Max(max, levels[i]);
        return Math.Min(1, max);
    }

    /// <summary>The height of a level, 0 to 1. The square root lifts the quiet parts, as in the player.</summary>
    public double Height(double level) => Math.Clamp(Math.Sqrt(Math.Max(0, level) / Scale), Lowest, 1);

    /// <summary>What is left of a bar's size this many places from an end of the waveform.</summary>
    public static double AtEnd(double places)
    {
        var t = Math.Clamp(places / EndPlaces, 0, 1);
        return t * t * (3 - 2 * t);
    }
}
