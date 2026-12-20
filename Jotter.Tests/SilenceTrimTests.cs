using Jotter.Core;
using Xunit;

public class SilenceTrimTests
{
    static float[] Windows(int silentStart, int sound, int silentEnd) =>
        Enumerable.Repeat(0.0005f, silentStart).Concat(Enumerable.Repeat(0.2f, sound)).Concat(Enumerable.Repeat(0.0005f, silentEnd)).ToArray();

    [Fact] public void Cuts_silence_at_both_ends_and_keeps_a_margin()
    {
        // 2 s silence, 3 s sound, 1 s silence (50 windows per second).
        var keep = SilenceTrim.Range(Windows(100, 150, 50));
        Assert.NotNull(keep);
        Assert.Equal(1.75, keep!.Value.Start, 3);
        Assert.Equal(5.25, keep.Value.End, 3);
    }

    [Fact] public void Leaves_short_pauses_alone() => Assert.Null(SilenceTrim.Range(Windows(15, 150, 10)));

    [Fact] public void Leaves_silent_recordings_alone() => Assert.Null(SilenceTrim.Range(Windows(100, 0, 0)));
}
