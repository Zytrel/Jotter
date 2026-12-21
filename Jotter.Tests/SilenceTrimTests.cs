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

    /// <summary>Speech that trails off: a quiet last word (about a third of the speech level) after the normal speech.</summary>
    static List<float> WithQuietEnding(float scale)
    {
        var w = Recording(2, 3, 0);
        for (int i = 0; i < 30; i++) w.Add(i % 9 < 7 ? Speech * 0.35f : Quiet);   // 0.6 s, quiet but well above the noise
        w.AddRange(Enumerable.Repeat(Quiet, 150));
        return w.Select(v => v * scale).ToList();
    }

    [Fact] public void Keeps_a_quiet_last_word_however_quiet_the_recording_is()
    {
        // A whispered recording (a twentieth of the usual level) used to lose its ending to a fixed floor, and only
        // when it was trimmed before it was normalized.
        foreach (var scale in new[] { 1f, 0.3f, 0.05f, 10f })
        {
            var keep = SilenceTrim.Range(WithQuietEnding(scale));
            Assert.NotNull(keep);
            Assert.InRange(keep!.Value.Start, 1.5, 1.8);
            Assert.InRange(keep.Value.End, 5.8, 6.1);   // the quiet word ends at 5.6 s
        }
    }

    [Fact] public void The_part_to_keep_does_not_depend_on_the_volume()
    {
        var w = Recording(2, 3, 2);
        for (int i = 20; i < 22; i++) w[i] = Bang;
        var loud = SilenceTrim.Range(w);
        var quiet = SilenceTrim.Range(w.Select(v => v * 0.02f).ToList());
        Assert.NotNull(loud);
        Assert.Equal(loud, quiet);
    }

    [Fact] public void Mostly_silent_recording_with_halting_speech_does_not_take_the_noise_for_speech()
    {
        // Short remarks with long pauses, then a long silence: more than 80 % of the recording is silence.
        var w = new List<float>();
        for (int remark = 0; remark < 5; remark++) { w.AddRange(Enumerable.Repeat(Speech, 40)); w.AddRange(Enumerable.Repeat(Quiet, 260)); }   // 0.8 s speech, 5.2 s pause
        w.AddRange(Enumerable.Repeat(Quiet, 750));   // 15 s of silence at the end
        var keep = SilenceTrim.Range(w);
        Assert.NotNull(keep);
        Assert.Equal(0, keep!.Value.Start);
        Assert.InRange(keep.Value.End, 24.8, 25.3);   // the last remark ends at 24.8 s
    }


    /// <summary>"Yes." (0.3 s), a pause, a longer sentence, a pause, "Okay." (0.3 s), each between two seconds of silence.</summary>
    static List<float> WithShortWords()
    {
        var w = new List<float>();
        w.AddRange(Enumerable.Repeat(Quiet, 100));
        w.AddRange(Enumerable.Repeat(Speech, 15));                            // 2.0 to 2.3 s
        w.AddRange(Enumerable.Repeat(Quiet, 75));
        for (int i = 0; i < 150; i++) w.Add(i % 9 < 7 ? Speech : Quiet);      // 3.8 to 6.8 s
        w.AddRange(Enumerable.Repeat(Quiet, 75));
        w.AddRange(Enumerable.Repeat(Speech, 15));                            // 8.3 to 8.6 s
        w.AddRange(Enumerable.Repeat(Quiet, 100));
        return w;
    }

    [Fact] public void Keeps_a_short_word_before_and_after_a_pause()
    {
        // Speech used to need four loud 100-ms blocks within a second: a lone "Yes." has three and was cut off.
        var keep = SilenceTrim.Range(WithShortWords());
        Assert.NotNull(keep);
        Assert.InRange(keep!.Value.Start, 1.5, 1.8);
        Assert.InRange(keep.Value.End, 8.8, 9.1);
    }

    [Fact] public void The_press_of_the_record_button_is_not_a_short_word()
    {
        // As measured in real recordings: a bang that rings on for 0.18 s above the level of quiet speech.
        float[] thump = [0.25f, 0.2f, 0.06f, 0.07f, 0.045f, 0.035f, 0.025f, 0.015f, 0.009f];
        var w = Recording(2, 3, 2);
        for (int i = 0; i < thump.Length; i++) { w[3 + i] = thump[i]; w[w.Count - 40 + i] = thump[i]; }
        var keep = SilenceTrim.Range(w);
        Assert.NotNull(keep);
        Assert.InRange(keep!.Value.Start, 1.5, 1.8);
        Assert.InRange(keep.Value.End, 5.1, 5.5);
    }

    [Fact] public void Leaves_a_recording_alone_when_almost_nothing_would_stay() =>
        Assert.Null(SilenceTrim.Range(Recording(20, 0.5, 20)));
}
