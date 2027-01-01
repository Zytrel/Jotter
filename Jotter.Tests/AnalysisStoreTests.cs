using Jotter.Core;

namespace Jotter.Tests;

public sealed class AnalysisStoreTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "jotter-analysis-" + Guid.NewGuid().ToString("N"));
    readonly string store, audio;

    public AnalysisStoreTests()
    {
        store = Path.Combine(root, "analysis"); audio = Path.Combine(root, "audio");
        Directory.CreateDirectory(audio);
    }

    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    static AnalysisStore.Entry Sample(double gain = 1.8) =>
        new(Enumerable.Range(0, 400).Select(i => i / 400f).ToArray(), gain, 2.1, (0.4, 12.25), 3, [new(3000, 5200), new(9000, 11_000)], [new(3350, 4950)]);

    string Recording(string name, string content = "audio")
    {
        var path = Path.Combine(audio, name);
        File.WriteAllText(path, content);
        return path;
    }

    static void Same(AnalysisStore.Entry expected, AnalysisStore.Entry? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Peaks, actual.Peaks);
        Assert.Equal(expected.Pauses, actual.Pauses);
        Assert.Equal(expected.Skips, actual.Skips);
        Assert.Equal((expected.Gain, expected.GainTrimmed, expected.Keep, expected.Thumps), (actual.Gain, actual.GainTrimmed, actual.Keep, actual.Thumps));
    }

    [Fact] public void An_entry_is_read_back_after_a_restart()
    {
        var stamp = AnalysisStore.Identify(new FileInfo(Recording("a.m4a")))!;
        var question = AnalysisStore.Question(400, declick: true, findThumps: true);
        new AnalysisStore(store, "build 1").Write(stamp, question, Sample());
        Same(Sample(), new AnalysisStore(store, "build 1").Read(stamp, question));
        // Nothing to trim is remembered as such.
        new AnalysisStore(store, "build 1").Write(stamp, question, Sample() with { Keep = null });
        Assert.Null(new AnalysisStore(store, "build 1").Read(stamp, question)!.Keep);
    }

    [Fact] public void The_click_filter_setting_and_the_resolution_have_entries_of_their_own()
    {
        var stamp = AnalysisStore.Identify(new FileInfo(Recording("a.m4a")))!;
        var s = new AnalysisStore(store);
        s.Write(stamp, AnalysisStore.Question(400, true, true), Sample(1.5));
        s.Write(stamp, AnalysisStore.Question(400, false, true), Sample(2.5));
        Assert.Equal(1.5, s.Read(stamp, AnalysisStore.Question(400, true, true))!.Gain);
        Assert.Equal(2.5, s.Read(stamp, AnalysisStore.Question(400, false, true))!.Gain);
        Assert.Null(s.Read(stamp, AnalysisStore.Question(400, false, false)));
        Assert.Null(s.Read(stamp, AnalysisStore.Question(200, true, true)));
    }

    [Fact] public void A_renamed_recording_keeps_its_entry_and_a_changed_one_is_measured_again()
    {
        var path = Recording("2026-12-21 0503.m4a");
        var s = new AnalysisStore(store);
        var question = AnalysisStore.Question(400, false, true);
        s.Write(AnalysisStore.Identify(new FileInfo(path))!, question, Sample());

        var renamed = Path.Combine(audio, "2026-12-21 0503 - Idee.m4a");
        File.Move(path, renamed);
        Same(Sample(), s.Read(AnalysisStore.Identify(new FileInfo(renamed))!, question));

        File.WriteAllText(renamed, "edited audio");                      // another size
        Assert.Null(s.Read(AnalysisStore.Identify(new FileInfo(renamed))!, question));
        File.WriteAllText(renamed, "audio");                             // the old size again, but written later
        File.SetLastWriteTimeUtc(renamed, DateTime.UtcNow.AddMinutes(5));
        Assert.Null(s.Read(AnalysisStore.Identify(new FileInfo(renamed))!, question));
    }

    [Fact] public void Recordings_of_the_same_size_and_time_have_entries_of_their_own()
    {
        var time = new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        var big = new byte[3_000_000];
        for (int i = 0; i < big.Length; i++) big[i] = (byte)(i * 7);
        string Same(string name, byte change)
        {
            var path = Path.Combine(audio, name);
            for (int i = 0; i < big.Length; i += 1000) big[i] = change;   // as two recordings differ: everywhere
            File.WriteAllBytes(path, big);
            File.SetLastWriteTimeUtc(path, time);
            return path;
        }
        string first = Same("first.m4a", 1), second = Same("second.m4a", 2);
        string IdOf(string path) => AnalysisStore.Identify(new FileInfo(path))!;
        Assert.NotEqual(IdOf(first), IdOf(second));

        var question = AnalysisStore.Question(400, true, true);
        var s = new AnalysisStore(store);
        s.Write(IdOf(first), question, Sample(1.5));
        Assert.Null(s.Read(IdOf(second), question));
        s.Write(IdOf(second), question, Sample(2.5));
        Assert.Equal((1.5, 2.5), (s.Read(IdOf(first), question)!.Gain, s.Read(IdOf(second), question)!.Gain));
        Assert.Equal(0, s.Prune(audio));

        // One gets its title: it keeps its entry. The other is deleted: its entry does not stay for the sake of the first.
        var renamed = Path.Combine(audio, "first - Title.m4a");
        File.Move(first, renamed);
        Assert.Equal(1.5, s.Read(IdOf(renamed), question)!.Gain);
        Assert.Equal(0, s.Prune(audio));
        var gone = IdOf(second);
        File.Delete(second);
        s.Prune(audio);
        Assert.Null(s.Read(gone, question));
        s.Write(IdOf(renamed), question, Sample(1.5));   // measured again, and now it stays
        Assert.Equal(0, s.Prune(audio));
    }

    [Fact] public void A_recording_that_cannot_be_read_is_not_told_from_others()
        => Assert.Null(AnalysisStore.Identify(new FileInfo(AppContext.BaseDirectory)));

    [Fact] public void Another_way_of_measuring_measures_again()
    {
        var stamp = AnalysisStore.Identify(new FileInfo(Recording("a.m4a")))!;
        var question = AnalysisStore.Question(400, false, true);
        new AnalysisStore(store, "build 1").Write(stamp, question, Sample());
        Assert.Null(new AnalysisStore(store, "build 2").Read(stamp, question));
        new AnalysisStore(store, "build 2").Write(stamp, question, Sample(3));
        Assert.Equal(3, new AnalysisStore(store, "build 2").Read(stamp, question)!.Gain);
        Assert.Single(Directory.GetFiles(store));   // replaced, not kept next to the old one
    }

    [Fact] public void A_broken_entry_is_measured_again()
    {
        var stamp = AnalysisStore.Identify(new FileInfo(Recording("a.m4a")))!;
        var question = AnalysisStore.Question(400, false, true);
        var s = new AnalysisStore(store);
        s.Write(stamp, question, Sample());
        var file = Directory.GetFiles(store).Single();
        File.WriteAllBytes(file, File.ReadAllBytes(file)[..40]);   // cut off
        Assert.Null(s.Read(stamp, question));
        File.WriteAllText(file, "something else entirely");
        Assert.Null(s.Read(stamp, question));
    }

    [Fact] public void Entries_of_recordings_that_are_gone_are_dropped()
    {
        string kept = Recording("kept.m4a", "one"), gone = Recording("gone.m4a", "three"), edited = Recording("edited.wav", "before");
        var s = new AnalysisStore(store);
        var question = AnalysisStore.Question(400, false, true);
        string keptStamp = AnalysisStore.Identify(new FileInfo(kept))!, goneStamp = AnalysisStore.Identify(new FileInfo(gone))!, editedStamp = AnalysisStore.Identify(new FileInfo(edited))!;
        foreach (var stamp in new[] { keptStamp, goneStamp, editedStamp }) s.Write(stamp, question, Sample());
        s.Write(keptStamp, AnalysisStore.Question(400, true, true), Sample());

        File.Delete(gone);
        File.WriteAllText(edited, "after the edit");
        Assert.Equal(2, s.Prune(audio));
        Assert.NotNull(s.Read(keptStamp, question));
        Assert.NotNull(s.Read(keptStamp, AnalysisStore.Question(400, true, true)));
        Assert.Null(s.Read(goneStamp, question));
        Assert.Null(s.Read(editedStamp, question));
    }

    [Fact] public void A_folder_that_is_away_or_unreadable_drops_nothing_and_an_empty_one_everything()
    {
        var path = Recording("a.m4a");
        var s = new AnalysisStore(store);
        var (stamp, question) = (AnalysisStore.Identify(new FileInfo(path))!, AnalysisStore.Question(400, false, true));
        s.Write(stamp, question, Sample());
        Assert.Equal(0, s.Prune(Path.Combine(root, "not there")));
        Assert.Equal(0, s.Prune(path));   // no folder at all: listing it fails
        Assert.NotNull(s.Read(stamp, question));
        File.Delete(path);
        File.WriteAllText(Path.Combine(audio, "a.txt"), "only a transcript");
        Assert.Equal(1, s.Prune(audio));   // the last recording was deleted
        Assert.Empty(Directory.GetFiles(store));
    }

    [Fact] public void Another_folder_drops_the_entries_of_the_old_one()
    {
        var old = AnalysisStore.Identify(new FileInfo(Recording("a.m4a")))!;
        var question = AnalysisStore.Question(400, false, true);
        var s = new AnalysisStore(store);
        s.Write(old, question, Sample());
        var other = Path.Combine(root, "other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "b.m4a"), "another one");
        Assert.Equal(1, s.Prune(other));
        Assert.Null(s.Read(old, question));
    }

    [Fact] public void Entries_measured_another_way_and_half_written_ones_are_dropped()
    {
        var stamp = AnalysisStore.Identify(new FileInfo(Recording("a.m4a")))!;
        string with = AnalysisStore.Question(400, true, true), without = AnalysisStore.Question(400, false, true);
        new AnalysisStore(store, "old build").Write(stamp, without, Sample());
        var s = new AnalysisStore(store, AnalysisStore.Measuring);
        s.Write(stamp, with, Sample());
        File.WriteAllText(Path.Combine(store, "m4a-1-1.400t.analysis"), "broken");
        File.WriteAllText(Path.Combine(store, "m4a-1-1.400t.analysis.tmp"), "half");
        Assert.Equal(2, s.Prune(audio));
        Assert.Single(Directory.GetFiles(store));
        Same(Sample(), s.Read(stamp, with));
    }

    /// <summary>
    /// What is measured about a made-up recording: speech, a pause, a thump. When this fails, the measuring changed: put the new
    /// text here AND raise <see cref="AnalysisStore.Measuring"/>, or notes keep showing what the old way found.
    /// </summary>
    [Fact] public void Measuring_has_not_changed_without_a_new_number()
    {
        // Windows of 20 ms: 1 s silence, 4 s speech, 3 s pause, 4 s speech, 2 s silence; a knock in the pause.
        var windows = Enumerable.Range(0, 700).Select(i =>
            i is >= 50 and < 250 or >= 400 and < 600 ? 0.03f + 0.01f * (i % 7) : i is >= 320 and < 323 ? 0.4f : 0.0005f).ToList();
        var steps = windows.Select((w, i) => i is >= 320 and < 323 ? w * 0.02f : w * 0.3f).ToList();
        var squares = windows.Select(w => (double)w * w * 320).ToList();
        var counts = windows.Select(_ => 320).ToList();
        var peaks = windows.Select(w => w * 2).ToList();
        var keep = SilenceTrim.Range(windows);
        var gains = ClickFilter.Gains(windows, steps, 16000);
        var text = FormattableString.Invariant($"{keep?.Start:0.00}-{keep?.End:0.00} ") +
            FormattableString.Invariant($"{Loudness.SpeechGain(squares, counts, peaks, keep, trimmed: false):0.000} {Loudness.SpeechGain(squares, counts, peaks, keep, trimmed: true):0.000} ") +
            FormattableString.Invariant($"{gains?.Count(g => g < 1)} {string.Join(",", Pauses.Find(windows).Select(p => $"{p.Start}-{p.End}"))} {string.Join(",", SilenceSkip.Find(windows).Select(p => $"{p.Start}-{p.End}"))}");
        Assert.Equal(("2", "0.65-12.35 1.112 1.112 3 5000-8000 12350-13750"), (AnalysisStore.Measuring, text));
    }

    [Fact] public void The_store_stays_small_and_drops_what_was_used_longest_ago()
    {
        var s = new AnalysisStore(store, max: 3);
        var question = AnalysisStore.Question(400, false, true);
        for (int i = 0; i < 5; i++)
        {
            s.Write("m4a-" + i + "-1", question, Sample());
            File.SetLastWriteTimeUtc(Directory.GetFiles(store, "m4a-" + i + "-1.*").Single(), new DateTime(2026, 12, 1 + i, 0, 0, 0, DateTimeKind.Utc));
        }
        Assert.NotNull(s.Read("m4a-0-1", question));   // used now: the newest
        new AnalysisStore(store, max: 3).Write("m4a-9-1", question, Sample());   // the first write of a session tidies up
        var names = Directory.GetFiles(store).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(3, names.Count);
        Assert.Contains(names, n => n!.StartsWith("m4a-0-1."));
        Assert.Contains(names, n => n!.StartsWith("m4a-9-1."));
        Assert.Contains(names, n => n!.StartsWith("m4a-4-1."));
    }
}
