namespace Jotter.Core;

/// <summary>Pure helpers for the audio position display and the seek bar.</summary>
public static class AudioTime
{
    /// <summary>"0:09", "12:03" or "1:02:03".</summary>
    public static string Format(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var secs = (long)Math.Floor(t.TotalSeconds);
        var h = secs / 3600; var m = secs % 3600 / 60; var s = secs % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    /// <summary>Position as 0..1 of the total; 0 if the length is unknown.</summary>
    public static double Fraction(TimeSpan position, TimeSpan total)
        => total <= TimeSpan.Zero ? 0 : Math.Clamp(position.TotalSeconds / total.TotalSeconds, 0, 1);

    /// <summary>Time that belongs to a click at x of width (both in pixels); clamped to the bar.</summary>
    public static TimeSpan FromBar(double x, double width, TimeSpan total)
        => width <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Clamp(x / width, 0, 1) * total.TotalSeconds);
}
