using Jotter.Core;
using Xunit;

public class SilenceTrimTests
{
    const float Quiet = 0.0005f, Speech = 0.03f, Bang = 0.8f;

    /// <summary>50 windows per second: the given seconds of silence, speech with natural gaps, silence.</summary>
    static List<float> Recording(double silentStart, double speech, double silentEnd)
    {
        var w = new List<float>();
        w.AddRange(Enumerable.Repeat(Quiet, (int)(silentStart * 50)));
        for (int i = 0; i < (int)(speech * 50); i++) w.Add(i % 9 < 7 ? Speech : Quiet);   // syllables with short gaps
        w.AddRange(Enumerable.Repeat(Quiet, (int)(silentEnd * 50)));
        return w;
    }

    [Fact] public void Cuts_silence_at_both_ends_and_keeps_a_margin()
    {
        var keep = SilenceTrim.Range(Recording(2, 3, 1));
        Assert.NotNull(keep);
        Assert.InRange(keep!.Value.Start, 1.5, 1.8);
        Assert.InRange(keep.Value.End, 5.1, 5.5);
    }

    [Fact] public void Leaves_short_pauses_alone() => Assert.Null(SilenceTrim.Range(Recording(0.2, 3, 0.2)));

    [Fact] public void Leaves_silent_recordings_alone() => Assert.Null(SilenceTrim.Range(Recording(5, 0, 0)));

    [Fact] public void A_click_in_the_silence_does_not_count_as_speech_and_does_not_hide_quiet_speech()
    {
        var w = Recording(2, 3, 2);
        for (int i = 20; i < 22; i++) w[i] = Bang;                 // bang at 0.4 s
        for (int i = w.Count - 30; i < w.Count - 28; i++) w[i] = Bang;   // bang near the end
        var keep = SilenceTrim.Range(w);
        Assert.NotNull(keep);
        Assert.InRange(keep!.Value.Start, 1.5, 1.8);   // speech starts at 2 s
        Assert.InRange(keep.Value.End, 5.1, 5.5);      // speech ends at 5 s
    }

    [Fact] public void Leaves_a_recording_alone_when_almost_nothing_would_stay() =>
        Assert.Null(SilenceTrim.Range(Recording(20, 0.5, 20)));
}
