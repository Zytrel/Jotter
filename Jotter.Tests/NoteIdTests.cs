using Jotter.Core;
using Xunit;

public class NoteIdTests
{
    static readonly DateTime T0 = new(2026, 12, 21, 5, 3, 0, DateTimeKind.Utc);
    static NoteIds.Item F(string id, string name, int minute = 0, string? note = null) => new(id, name, T0.AddMinutes(minute), note);
    static Func<string> Counter() { var n = 0; return () => "new" + ++n; }

    [Fact] public void Files_without_an_id_are_paired_by_todays_names()
    {
        var changes = NoteIds.Settle([F("a", "2026-12-21 0503 - A.m4a"), F("b", "2026-12-21 0503 - A.txt"), F("c", "2026-12-21 0504.m4a")], Counter());
        Assert.Equal(3, changes.Count);
        Assert.Equal(changes["a"], changes["b"]);
        Assert.NotEqual(changes["a"], changes["c"]);
    }

    [Fact] public void A_file_without_an_id_joins_the_note_of_the_same_name()
    {
        var changes = NoteIds.Settle([F("a", "x.m4a", note: "N1"), F("b", "X.txt")], Counter());
        Assert.Equal(new Dictionary<string, string> { ["b"] = "N1" }, changes);
    }

    [Fact] public void Settled_files_give_no_changes()
    {
        Assert.Empty(NoteIds.Settle([F("a", "x.m4a", note: "N1"), F("b", "y.txt", note: "N1"), F("c", "z.txt", note: "N2")], Counter()));
    }

    [Fact] public void A_copy_becomes_a_note_of_its_own_and_takes_its_transcript_along()
    {
        var changes = NoteIds.Settle([
            F("a", "x.m4a", 0, "N1"), F("b", "x.txt", 0, "N1"),
            F("c", "Copy of x.m4a", 5, "N1"), F("d", "Copy of x.txt", 5, "N1")], Counter());
        Assert.Equal(new Dictionary<string, string> { ["c"] = "new1", ["d"] = "new1" }, changes);
    }

    [Fact] public void A_second_transcript_of_a_note_becomes_its_own_note()
    {
        var changes = NoteIds.Settle([F("a", "x.m4a", 0, "N1"), F("b", "x.txt", 1, "N1"), F("c", "old.txt", 0, "N1")], Counter());
        Assert.Equal(new Dictionary<string, string> { ["c"] = "new1" }, changes);
    }

    [Fact] public void A_lone_transcript_named_like_a_lone_recording_takes_its_id()
    {
        // Two devices gave the pair ids at the same time, each wrote one of them.
        var changes = NoteIds.Settle([F("a", "x.m4a", note: "N1"), F("b", "x.txt", note: "N2")], Counter());
        Assert.Equal(new Dictionary<string, string> { ["b"] = "N1" }, changes);
    }

    [Fact] public void A_transcript_only_note_keeps_its_id()
    {
        Assert.Empty(NoteIds.Settle([F("a", "x.m4a", note: "N1"), F("b", "x.txt", note: "N1"), F("c", "lonely.txt", note: "N2")], Counter()));
    }

    [Theory] [InlineData("")] [InlineData("a b")] [InlineData("<script>")]
    public void An_invalid_id_from_Drive_is_replaced(string bad)
    {
        Assert.Equal(new Dictionary<string, string> { ["a"] = "new1" }, NoteIds.Settle([F("a", "x.m4a", note: bad)], Counter()));
    }

    [Fact] public void New_ids_are_valid_and_unique()
    {
        var a = NoteIds.New();
        Assert.True(NoteIds.Valid(a));
        Assert.NotEqual(a, NoteIds.New());
    }
}
