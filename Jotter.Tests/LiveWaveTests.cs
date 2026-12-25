using Jotter.Core;

namespace Jotter.Tests;

public class LiveWaveTests
{
    const double Frame = 1 / 60.0;

    [Fact] public void The_bars_run_evenly_although_the_levels_come_in_jerks()
    {
        var wave = new LiveWave();
        var levels = new List<float>();
        var random = new Random(1);
        double next = 0, last = 0;
        for (var i = 0; i < 1200; i++)
        {
            // A level every tenth of a second, up to 40 ms early or late.
            if (i * Frame >= next) { levels.Add(0.3f); next = levels.Count * 0.1 + random.NextDouble() * 0.08 - 0.04; }
            Assert.True(wave.Advance(levels.Count, levels, 80, Frame));
            if (i > 120) Assert.InRange((wave.Position - last) / Frame, 7.5, 12.5);   // bars per second
            Assert.InRange(wave.Position, 0, levels.Count);
            last = wave.Position;
        }
    }

    [Fact] public void In_a_pause_the_bars_run_out_and_stand_still()
    {
        var wave = new LiveWave();
        var levels = Enumerable.Repeat(0.4f, 5).ToArray();
        var frames = 0;
        while (wave.Advance(5, levels, 80, Frame)) Assert.True(++frames < 180);
        Assert.Equal(5, wave.Position);
        Assert.Equal(0.4, wave.Scale, 5);
    }

    [Fact] public void After_a_time_out_of_sight_the_bars_do_not_race()
    {
        var wave = new LiveWave();
        wave.Jump(10, [0.2f], 80);
        Assert.True(wave.Advance(500, [0.2f], 80, Frame));
        Assert.Equal(498.5, wave.Position);
        wave.Advance(1, [0.2f], 80, Frame);   // a new recording
        Assert.Equal(0, wave.Position);
    }

    [Fact] public void Quiet_speech_fills_the_height_and_a_quiet_room_does_not()
    {
        var wave = new LiveWave();
        wave.Jump(3, [0.02f, 0.12f, 0.05f], 80);
        Assert.Equal(1, wave.Height(0.12), 3);
        Assert.InRange(wave.Height(0.05), 0.6, 0.7);
        wave.Jump(2, [0.001f, 0.002f], 80);
        Assert.InRange(wave.Height(0.002), LiveWave.Lowest, 0.15);
        Assert.Equal(LiveWave.Lowest, wave.Height(0));
    }

    [Fact] public void The_scale_follows_softly_and_only_what_is_in_sight()
    {
        var wave = new LiveWave();
        wave.Jump(2, [0.1f, 0.1f], 80);
        wave.Advance(3, [0.1f, 0.1f, 1f], 80, Frame);
        Assert.InRange(wave.Scale, 0.1, 0.2);
        wave.Jump(3, [1f, 0.2f, 0.2f], 2);
        Assert.Equal(0.2, wave.Scale, 5);
    }

    [Fact] public void Both_ends_are_soft()
    {
        Assert.Equal(0, LiveWave.AtEnd(-1));
        Assert.Equal(0.5, LiveWave.AtEnd(LiveWave.EndPlaces / 2), 5);
        Assert.Equal(1, LiveWave.AtEnd(10));
    }
}
