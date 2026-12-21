using Jotter.Core;
using Xunit;

public class WaveMotionTests
{
    [Fact] public void Without_movement_the_bars_keep_their_height()
    {
        foreach (var level in new[] { 0.06, 0.12, 0.5, 1.0 })
            for (int i = 0; i < 40; i++) Assert.Equal(level, WaveMotion.Level(level, i, 0.3, 0), 12);
    }

    [Fact] public void The_wave_moves_flat_and_loud_bars_alike_and_stays_inside()
    {
        foreach (var level in new[] { 0.06, 0.12, 0.5, 1.0 })
        {
            double low = 2, high = -1;
            for (int step = 0; step < 100; step++)
            {
                var h = WaveMotion.Level(level, 7, step / 100.0, 1);
                low = Math.Min(low, h); high = Math.Max(high, h);
            }
            Assert.InRange(low, level * 0.69, level);
            Assert.True(high - low > 0.09, $"level {level}: {low} … {high}");   // visible even on the flat placeholder
            Assert.True(high <= 1);
        }
    }

    [Fact] public void The_crest_travels_to_the_right_and_repeats_after_one_period()
    {
        // A crest sits where index / wavelength - phase = 1/4: a quarter of a period later it is a quarter of a wavelength further.
        Assert.Equal(WaveMotion.Level(0.5, 0, 0.75, 1), WaveMotion.Level(0.5, 11, 0.25, 1), 9);
        Assert.Equal(WaveMotion.Level(0.5, 5, 0.2, 1), WaveMotion.Level(0.5, 5, 1.2, 1), 9);
        Assert.Equal(WaveMotion.Level(0.5, 5, 0.2, 1), WaveMotion.Level(0.5, 27, 0.2, 1), 9);
    }
}
