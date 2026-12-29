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
        new(Enumerable.Range(0, 400).Select(i => i / 400f).ToArray(), gain, 2.1, (0.4, 12.25), 3, [new(3000, 5200), new(9000, 11_000)]);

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
        Assert.Equal((expected.Gain, expected.GainTrimmed, expected.Keep, expected.Thumps), (actual.Gain, actual.GainTrimmed, actual.Keep, actual.Thumps));
    }

    [Fact] public void An_entry_is_read_back_after_a_restart()
    {
        var stamp = AnalysisStore.Stamp(new FileInfo(Recording("a.m4a")));
        var question = AnalysisStore.Question(400, declick: true, findThumps: true);
        new AnalysisStore(store, "build 1").Write(stamp, question, Sample());
        Same(Sample(), new AnalysisStore(store, "build 1").Read(stamp, question));
        // Nothing to trim is remembered as such.
        new AnalysisStore(store, "build 1").Write(stamp, question, Sample() with { Keep = null });
        Assert.Null(new AnalysisStore(store, "build 1").Read(stamp, question)!.Keep);
    }

    [Fact] public void The_click_filter_setting_and_the_resolution_have_entries_of_their_own()
    {
        var stamp = AnalysisStore.Stamp(new FileInfo(Recording("a.m4a")));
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
        s.Write(AnalysisStore.Stamp(new FileInfo(path)), question, Sample());

        var renamed = Path.Combine(audio, "2026-12-21 0503 - Idee.m4a");
        File.Move(path, renamed);
        Same(Sample(), s.Read(AnalysisStore.Stamp(new FileInfo(renamed)), question));

        File.WriteAllText(renamed, "edited audio");                      // another size
        Assert.Null(s.Read(AnalysisStore.Stamp(new FileInfo(renamed)), question));
        File.WriteAllText(renamed, "audio");                             // the old size again, but written later
        File.SetLastWriteTimeUtc(renamed, DateTime.UtcNow.AddMinutes(5));
        Assert.Null(s.Read(AnalysisStore.Stamp(new FileInfo(renamed)), question));
    }

    [Fact] public void Another_build_measures_again()
    {
        var stamp = AnalysisStore.Stamp(new FileInfo(Recording("a.m4a")));
        var question = AnalysisStore.Question(400, false, true);
        new AnalysisStore(store, "build 1").Write(stamp, question, Sample());
        Assert.Null(new AnalysisStore(store, "build 2").Read(stamp, question));
        new AnalysisStore(store, "build 2").Write(stamp, question, Sample(3));
        Assert.Equal(3, new AnalysisStore(store, "build 2").Read(stamp, question)!.Gain);
        Assert.Single(Directory.GetFiles(store));   // replaced, not kept next to the old one
    }

    [Fact] public void A_broken_entry_is_measured_again()
    {
        var stamp = AnalysisStore.Stamp(new FileInfo(Recording("a.m4a")));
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
        string keptStamp = AnalysisStore.Stamp(new FileInfo(kept)), goneStamp = AnalysisStore.Stamp(new FileInfo(gone)), editedStamp = AnalysisStore.Stamp(new FileInfo(edited));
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

    [Fact] public void A_folder_that_is_away_or_empty_drops_nothing()
    {
        var path = Recording("a.m4a");
        var s = new AnalysisStore(store);
        var (stamp, question) = (AnalysisStore.Stamp(new FileInfo(path)), AnalysisStore.Question(400, false, true));
        s.Write(stamp, question, Sample());
        Assert.Equal(0, s.Prune(Path.Combine(root, "not there")));
        File.Delete(path);
        File.WriteAllText(Path.Combine(audio, "a.txt"), "only a transcript");
        Assert.Equal(0, s.Prune(audio));
        Assert.NotNull(s.Read(stamp, question));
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
