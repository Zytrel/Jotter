using Jotter.Core;

public class WaveFadeTests
{
    [Fact] public void The_middle_is_fully_visible_and_the_edges_stay_faintly_there()
    {
        Assert.Equal(1.0, WaveFade.Opacity(0.5));
        Assert.Equal(1.0, WaveFade.Opacity(0.5 - WaveFade.Hold / 2));
        Assert.Equal(1.0, WaveFade.Opacity(0.5 + WaveFade.Hold / 2));
        Assert.Equal(WaveFade.Edge, WaveFade.Opacity(0), 12);
        Assert.Equal(WaveFade.Edge, WaveFade.Opacity(1), 12);
        Assert.Equal(WaveFade.Edge, WaveFade.Opacity(-0.2), 12);   // never below the edge, also outside
    }

    [Fact] public void The_shortest_bar_keeps_its_full_color()
    {
        // The quietest bars are 3 px of the 40 px of the Windows player, around the middle.
        Assert.Equal(1.0, WaveFade.Opacity(0.5 - 1.5 / 40));
        Assert.Equal(1.0, WaveFade.Opacity(0.5 + 1.5 / 40));
    }

    [Fact] public void It_fades_evenly_to_both_sides_without_a_step()
    {
        double previous = WaveFade.Opacity(0.5);
        for (int i = 1; i <= 500; i++)
        {
            double below = WaveFade.Opacity(0.5 + i / 1000.0);
            Assert.Equal(below, WaveFade.Opacity(0.5 - i / 1000.0), 12);
            Assert.InRange(previous - below, -1e-12, 0.01);
            previous = below;
        }
    }

    [Fact] public void The_stops_run_from_top_to_bottom_along_the_curve()
    {
        var stops = WaveFade.Stops;
        Assert.Equal(WaveFade.StopCount, stops.Count);
        Assert.Equal(0.0, stops[0].Position);
        Assert.Equal(1.0, stops[^1].Position);
        Assert.Equal(1.0, stops[stops.Count / 2].Opacity);
        foreach (var (position, opacity) in stops) Assert.Equal(WaveFade.Opacity(position), opacity, 12);
    }
}
