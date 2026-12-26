using Jotter.Core;

namespace Jotter.Tests;

public class OldRecordingsTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-old").FullName;
    readonly Stars stars;
    static readonly DateTime Now = new(2026, 12, 25, 12, 0, 0);

    public OldRecordingsTests() => stars = new Stars(Path.Combine(dir, "stars", "stars.json"));
    public void Dispose() { try { Directory.Delete(dir, true); } catch (IOException) { } }

    string Note(string name, bool audio = true, bool text = true, DateTime? fileTime = null)
    {
        if (audio) File.WriteAllText(Path.Combine(dir, name + ".m4a"), "a");
        if (text) File.WriteAllText(Path.Combine(dir, name + ".txt"), "t");
        if (fileTime is { } t) foreach (var f in Directory.GetFiles(dir, name + ".*")) File.SetLastWriteTime(f, t);
        return name;
    }

    [Theory]
    [InlineData(1, "days", true)] [InlineData(1095, "days", true)] [InlineData(1096, "days", false)]
    [InlineData(156, "weeks", true)] [InlineData(157, "weeks", false)]
    [InlineData(36, "months", true)] [InlineData(37, "months", false)]
    [InlineData(3, "years", true)] [InlineData(4, "years", false)]
    [InlineData(0, "days", false)] [InlineData(-1, "years", false)] [InlineData(1, "centuries", false)]
    public void The_period_is_one_day_to_three_years(int value, string unit, bool valid)
    {
        Assert.Equal(valid, OldRecordings.IsValid(value, unit));
        Assert.Equal(valid, OldRecordings.Cutoff(value, unit, Now) != null);
    }

    [Fact] public void The_cutoff_counts_back_from_now()
    {
        Assert.Equal(Now.AddDays(-1), OldRecordings.Cutoff(1, "days", Now));
        Assert.Equal(Now.AddDays(-14), OldRecordings.Cutoff(2, "weeks", Now));
        Assert.Equal(new DateTime(2026, 9, 25, 12, 0, 0), OldRecordings.Cutoff(3, "months", Now));
        Assert.Equal(new DateTime(2023, 12, 25, 12, 0, 0), OldRecordings.Cutoff(3, "years", Now));
        Assert.Equal(1095, OldRecordings.Clamp(5000, "days"));
        Assert.Equal(3, OldRecordings.Clamp(9, "years"));
    }

    [Fact] public void A_shorter_period_deletes_more()
    {
        Assert.True(OldRecordings.IsShorter(6, "months", 1, "years", Now));
        Assert.False(OldRecordings.IsShorter(1, "years", 6, "months", Now));
        Assert.False(OldRecordings.IsShorter(12, "months", 1, "years", Now));
    }

    [Fact] public void The_age_is_the_time_in_the_name_not_the_time_of_the_file()
    {
        var old = Note("2025-01-10 0900 - Old", fileTime: Now);                          // synced today, recorded long ago
        Note("2026-12-20 0900 - New", fileTime: new DateTime(2020, 1, 1));               // an odd file time does not make it old
        var found = OldRecordings.Find(dir, OldRecordings.Cutoff(1, "years", Now)!.Value, stars.IsStarred);
        Assert.Equal([old], found.Old);
    }

    [Fact] public void The_date_fixed_on_Drive_counts_before_name_and_file()
    {
        var old = Note("Interview", fileTime: Now);                                      // downloaded today, recorded long ago
        Note("Memo", fileTime: new DateTime(2020, 1, 1));                                // the other way round
        Note("2026-12-20 0900 - Corrected", fileTime: Now);                              // the name shows a recent date: it stays
        var dates = new Dictionary<string, DateTime> { [old] = new(2025, 1, 10), ["Memo"] = new(2026, 12, 20), ["2026-12-20 0900 - Corrected"] = new(2020, 1, 1) };
        DateTime? Stored(string n) => dates.TryGetValue(n, out var d) ? d : null;
        var cutoff = OldRecordings.Cutoff(1, "years", Now)!.Value;
        Assert.Equal([old], OldRecordings.Find(dir, cutoff, stars.IsStarred, stored: Stored).Old);
        Assert.True(OldRecordings.IsOld(Path.Combine(dir, "Interview.m4a"), cutoff, stars.IsStarred, Stored));
        Assert.False(OldRecordings.IsOld(Path.Combine(dir, "Memo.m4a"), cutoff, stars.IsStarred, Stored));
    }

    [Fact] public void A_date_in_the_title_does_not_make_a_note_old()
    {
        var name = Note("2026-12-20 0900 - Trip 2019-05-01 10-30");
        Assert.Equal(new DateTime(2026, 12, 20, 9, 0, 0), OldRecordings.RecordedAt(name, Now));
        Assert.Empty(OldRecordings.Find(dir, OldRecordings.Cutoff(1, "years", Now)!.Value, stars.IsStarred).Old);
        // A recorder's own name still gives its time, and a name without one gives none.
        Assert.Equal(new DateTime(2025, 1, 10, 15, 52, 0), NoteNaming.RecordedAt("Recording 2025-01-10 15-52"));
        Assert.Null(NoteNaming.RecordedAt("Shopping list"));
    }

    [Fact] public void With_Drive_a_note_that_is_not_there_as_it_is_here_stays()
    {
        var up = Note("2025-01-10 0900 - Up");
        Note("2025-01-11 0900 - Only here");
        var changed = Note("2025-01-12 0900 - Text changed since");
        var onlyText = Note("2025-01-13 0900 - Transcript only", audio: false);
        var two = Note("2025-01-14 0900 - Extra audio");
        File.WriteAllText(Path.Combine(dir, two + ".wav"), "not uploaded");
        var onDrive = new[] { up + ".m4a", up + ".txt", changed + ".m4a", onlyText + ".txt", two + ".m4a", two + ".txt" };
        var found = OldRecordings.Find(dir, OldRecordings.Cutoff(1, "years", Now)!.Value, stars.IsStarred,
            synced: path => onDrive.Contains(Path.GetFileName(path)));
        Assert.Equal([up, onlyText], found.Old.Order());
    }

    [Fact] public void Without_a_time_in_the_name_the_time_of_the_file_counts()
    {
        var old = Note("Shopping list", audio: false, fileTime: new DateTime(2024, 5, 1));
        Note("Ideas", audio: false, fileTime: Now.AddDays(-3));
        var found = OldRecordings.Find(dir, OldRecordings.Cutoff(1, "years", Now)!.Value, stars.IsStarred);
        Assert.Equal([old], found.Old);
    }

    [Fact] public void Starred_notes_stay_and_are_counted()
    {
        var kept = Note("2025-01-10 0900 - Keep me"); stars.Set(kept, true);
        var gone = Note("2025-01-11 0900 - Old");
        var found = OldRecordings.Find(dir, OldRecordings.Cutoff(1, "years", Now)!.Value, stars.IsStarred);
        Assert.Equal([gone], found.Old);
        Assert.Equal(1, found.Starred);
    }

    [Fact] public void Recordings_without_transcript_or_title_go_too_and_a_note_in_work_stays()
    {
        string[] gone =
        [
            Note("2025-01-10 0900 - No transcript yet", text: false),
            Note("2025-01-10 0915", text: false),                      // untitled, from the phone
            Note("Recording 2025-01-10 09-30", text: false),
            Note("Voice 007", text: false, fileTime: new DateTime(2025, 1, 10)),   // no date in the name: the file's time
            Note("2025-01-11 0900 - Old"),
        ];
        Note("Voice 008", text: false, fileTime: Now.AddDays(-3));
        Note("2026-12-24 0915", text: false);
        var open = Note("2025-01-12 0900 - Open");
        var found = OldRecordings.Find(dir, OldRecordings.Cutoff(1, "years", Now)!.Value, stars.IsStarred, n => n == open);
        Assert.Equal(gone.Order(), found.Old.Order());
    }

    [Fact] public void A_run_leaves_what_the_clean_up_takes_next()
    {
        var cutoff = OldRecordings.Cutoff(1, "years", Now)!.Value;
        string File_(string name) => Path.Combine(dir, name + ".m4a");
        var old = File_(Note("2025-01-10 0915", text: false));
        var oldNamed = File_(Note("2025-01-10 0900 - No transcript yet", text: false));
        var starred = File_(Note("2025-01-10 0930", text: false)); stars.Set("2025-01-10 0930", true);
        var young = File_(Note("2026-12-24 0915", text: false));
        Assert.True(OldRecordings.IsOld(old, cutoff, stars.IsStarred));
        Assert.False(OldRecordings.IsOld(starred, cutoff, stars.IsStarred));
        Assert.False(OldRecordings.IsOld(young, cutoff, stars.IsStarred));
        Assert.False(OldRecordings.IsOld(File_("2025-01-10 1000"), cutoff, stars.IsStarred));          // no such file
        Assert.False(OldRecordings.IsOld(old, cutoff, _ => throw new IOException("stars unreadable")));   // unknown: handled as usual

        var plan = ScanPlan.Build(NoteProcessor.ListFiles(dir), new(), leave: f => OldRecordings.IsOld(f, cutoff, stars.IsStarred));
        Assert.Equal(new[] { starred, young }.Order(), plan.Todo.Order());
        Assert.Equal(2, plan.Left);
        Assert.DoesNotContain(oldNamed, plan.TranscribeOnly);
        Assert.Equal(0, ScanPlan.Build(NoteProcessor.ListFiles(dir), new()).Left);
    }

    [Fact] public void Removing_takes_recording_and_transcript_and_leaves_a_note_that_got_its_star_meanwhile()
    {
        var gone = Note("2025-01-11 0900 - Old");
        var kept = Note("2025-01-10 0900 - Starred a moment ago");
        var found = OldRecordings.Find(dir, OldRecordings.Cutoff(1, "years", Now)!.Value, stars.IsStarred);
        stars.Set(kept, true);
        Assert.Equal([gone], OldRecordings.Remove(dir, found.Old, stars));
        Assert.Empty(Directory.GetFiles(dir, gone + ".*"));
        Assert.Equal(2, Directory.GetFiles(dir, kept + ".*").Length);
    }

    [Fact] public void Stars_that_cannot_be_read_stop_everything()
    {
        Note("2025-01-11 0900 - Old");
        Assert.Throws<IOException>(() => OldRecordings.Find(dir, Now, _ => throw new IOException("locked")));
    }

    // ---- The shared rule ----

    [Fact] public void A_rule_survives_encoding_and_anything_else_is_no_rule()
    {
        var rule = new OldRule(true, 6, "months", 1798200000000);
        Assert.Equal("1|6|months|1798200000000", rule.Encode());
        Assert.Equal(rule, OldRule.Decode(rule.Encode()));
        foreach (var bad in new[] { null, "", "1", "1|6|months", "2|6|months|5", "1|0|months|5", "1|99|years|5", "1|6|moons|5", "1|6|months|0", "1|6|months|x", "1|6|months|5|v2" })
            Assert.Null(OldRule.Decode(bad));
    }

    [Fact] public void The_newer_change_wins_and_an_untouched_device_never_writes()
    {
        var fresh = new OldRule(false, 1, "years", 0);
        var mine = new OldRule(true, 1, "years", 200);
        Assert.Equal(OldRule.Step.None, OldRule.Decide(fresh, null));
        Assert.Equal(OldRule.Step.Adopt, OldRule.Decide(fresh, mine));
        Assert.Equal(OldRule.Step.Push, OldRule.Decide(mine, null));
        Assert.Equal(OldRule.Step.Push, OldRule.Decide(mine, mine with { At = 100 }));
        Assert.Equal(OldRule.Step.Adopt, OldRule.Decide(mine, new OldRule(false, 1, "years", 300)));   // switching off travels too
        Assert.Equal(OldRule.Step.None, OldRule.Decide(mine, mine));
    }

    sealed class Folder : IDriveApi
    {
        public string? Value; public int Sets;
        public Task<string?> GetPropertyAsync(string fileId, string key, CancellationToken ct = default) => Task.FromResult(key == OldRule.Property ? Value : null);
        public Task SetPropertyAsync(string fileId, string key, string value, CancellationToken ct = default) { Value = value; Sets++; return Task.CompletedTask; }
        public Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, string? recorded = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DriveFile> UpdateContentAsync(string fileId, string localPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DriveFile> RenameAsync(string fileId, string newName, CancellationToken ct = default) => throw new NotSupportedException();
        public Task TrashAsync(string fileId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetNoteIdAsync(string fileId, string noteId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task KeepOriginalAsync(string fileId, string revisionId, string originSha256, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DownloadRevisionAsync(string fileId, string revisionId, string destPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task MarkReadAsync(string fileId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact] public async Task An_unreadable_rule_still_blocks_cleanup_on_the_next_cached_pass()
    {
        var cache = new OldRule.Cache();
        var mine = new OldRule(true, 6, "months", 500);
        var drive = new Folder { Value = mine.Encode() };
        Assert.Equal(mine, await cache.CheckAsync(drive, "f", mine, true));
        drive.Value = "1|6|months|900|future";
        Assert.Null(await cache.CheckAsync(drive, "f", mine, true));
        Assert.Null(await cache.CheckAsync(drive, "f", mine, false));
        Assert.Equal(0, drive.Sets);
        drive.Value = mine.Encode();
        Assert.Equal(mine, await cache.CheckAsync(drive, "f", mine, true));
        var off = mine with { On = false, At = 1000 };
        drive.Value = off.Encode();
        Assert.Equal(mine, await cache.CheckAsync(drive, "f", mine, false));
        Assert.Equal(off, await cache.CheckAsync(drive, "other", mine, false));
    }

    [Fact] public async Task The_rule_is_shared_through_the_Drive_folder()
    {
        var drive = new Folder();
        var fresh = new OldRule(false, 1, "years", 0);
        Assert.Equal(fresh, await OldRule.SyncAsync(drive, "f", fresh));
        Assert.Equal(0, drive.Sets);                                             // a new installation writes nothing

        var mine = new OldRule(true, 6, "months", 500);
        Assert.Equal(mine, await OldRule.SyncAsync(drive, "f", mine));
        Assert.Equal(mine.Encode(), drive.Value);

        Assert.Equal(mine, await OldRule.SyncAsync(drive, "f", fresh));          // the other device takes it over
        Assert.Equal(1, drive.Sets);

        drive.Value = "1|2|months|900|future";
        Assert.Null(await OldRule.SyncAsync(drive, "f", mine with { At = 1000 }));   // unreadable: left alone, nothing deleted
        Assert.Equal("1|2|months|900|future", drive.Value);
    }
}
