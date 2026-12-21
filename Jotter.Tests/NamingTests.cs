using Jotter.Core;
using Xunit;

public class NamingTests
{
    static readonly DateTime T = new(2026, 12, 3, 5, 5, 0);

    [Fact] public void FirstHasNoCounter() => Assert.Equal("2026-12-03 0505 - Kratzen", NoteNaming.Build(T, 1, "Kratzen"));
    [Fact] public void SecondHasCounter() => Assert.Equal("2026-12-03 0505 (2) - Kratzen", NoteNaming.Build(T, 2, "Kratzen"));

    [Fact] public void NextCounterSkipsUsed()
    {
        var ex = new[] { "2026-12-03 0505 - A", "2026-12-03 0505 (2) - B", "2026-12-03 0506 - C" };
        Assert.Equal(3, NoteNaming.NextCounter(T, ex));
        Assert.Equal(1, NoteNaming.NextCounter(new DateTime(2026, 12, 4, 1, 1, 0), ex));
    }

    [Fact] public void DetectsNamed()
    {
        Assert.True(NoteNaming.IsAlreadyNamed("2026-12-03 0505 (1) - Kratzen verstärkt Juckreiz"));
        Assert.False(NoteNaming.IsAlreadyNamed("Neue Aufnahme 12"));
    }

    [Fact] public void SanitizesTitle() => Assert.Equal("A B", NoteNaming.SanitizeTitle("A/B:"));

    [Fact] public void TitleSkipsFillerGerman() =>
        Assert.Equal("Backup bei GMX anstoßen", new HeuristicTitleGenerator().Generate("Also ich muss Backup bei GMX anstoßen. Und noch was."));

    [Fact] public void TitleSkipsFillerEnglish() =>
        Assert.Equal("Call the dentist tomorrow", new HeuristicTitleGenerator().Generate("Okay so I need to call the dentist tomorrow. Also milk."));

    [Fact] public void Untitled_names_hold_their_counter()
    {
        // The phone and the watch name a recording "2026-12-03 0505" ("(2)" for the second in that minute) until it has a title.
        Assert.Equal(3, NoteNaming.NextCounter(T, ["2026-12-03 0505", "2026-12-03 0505 (2)"]));
        Assert.Equal(2, NoteNaming.NextCounter(T, ["2026-12-03 0505h"]));
        Assert.Equal(3, NoteNaming.NextCounter(T, ["2026-12-03 0505", "2026-12-03 0505h (2) Alter Titel"]));
    }

    [Fact] public void Untitled_names_give_their_recording_time()
    {
        Assert.Equal(T, NoteNaming.TimeFromFileName("2026-12-03 0505"));
        Assert.Equal(T, NoteNaming.TimeFromFileName("2026-12-03 0505 (2)"));
        Assert.Equal("2026-12-03 0505 (2) - Neu", NoteNaming.RenamedFor("2026-12-03 0505 (2)", "Neu", ["2026-12-03 0505"], DateTime.Now, DateTime.Now));
        Assert.Equal("2026-12-03 0505 (2) - Neu", NoteNaming.RenamedFor("2026-12-03 0505", "Neu", ["2026-12-03 0505 - Andere"], DateTime.Now, DateTime.Now));
    }
}

/// <summary>Until December 2026 the time in a name ended in "h" ("0505h"). Such names keep working and lose the "h" with a new title.</summary>
public class FormerHourSuffixTests
{
    [Theory]
    [InlineData("2026-12-03 0505h - Kratzen")]
    [InlineData("2026-12-03 0505h (2) - Kratzen")]
    [InlineData("2026-12-03 0902h GMX Backup")]
    public void Names_with_the_h_count_as_named(string n) => Assert.True(NoteNaming.IsAlreadyNamed(n));

    [Theory]
    [InlineData("2026-12-11 1930h")]
    [InlineData("2026-12-11 1930h (2)")]
    [InlineData("2026-12-11 1930")]
    [InlineData("2026-12-11 1930 (2)")]
    public void Untitled_recordings_are_not_named(string n) => Assert.False(NoteNaming.IsAlreadyNamed(n));

    [Fact] public void Title_and_parts_are_read_from_both_formats()
    {
        Assert.Equal("Kratzen", NoteNaming.TitleOf("2026-12-03 0505h (2) - Kratzen"));
        Assert.Equal("Kratzen", NoteNaming.TitleOf("2026-12-03 0505 (2) - Kratzen"));
        Assert.Equal(("Kratzen", "2026-12-03", "0505"), NoteNaming.Parts("2026-12-03 0505h - Kratzen"));
        Assert.Equal(("Kratzen", "2026-12-03", "0505"), NoteNaming.Parts("2026-12-03 0505 - Kratzen"));
    }

    [Fact] public void Parts_read_older_names_without_the_dash()
    {
        Assert.Equal(("Gedanken zu Bewusstsein und Traum", "2026-12-02", "0321"), NoteNaming.Parts("2026-12-02 0321h Gedanken zu Bewusstsein und Traum"));
        Assert.Null(NoteNaming.Parts("2026-12-11 1930 (2)"));
        Assert.Null(NoteNaming.Parts("2026-12-07 0615 Recording"));
        Assert.Null(NoteNaming.Parts("2026-12-11 1930"));
    }

    [Fact] public void A_new_title_drops_the_h_and_keeps_time_and_counter() =>
        Assert.Equal("2026-12-03 0505 (2) - Neu", NoteNaming.RenamedFor("2026-12-03 0505h (2) - Alt", "Neu", new[] { "2026-12-03 0505h - Erste" }, DateTime.Now, DateTime.Now));

    [Fact] public void Counters_of_both_formats_are_taken_together()
    {
        var existing = new[] { "2026-12-03 0505h - A", "2026-12-03 0505 (2) - B" };
        Assert.Equal(3, NoteNaming.NextCounter(new DateTime(2026, 12, 3, 5, 5, 0), existing));
    }
}

public class LegacyNamingTests
{
    [Theory]
    [InlineData("2026-12-03 0902 GMX Backup")]
    [InlineData("2026-12-03 05-05 Kratzen verstärkt Juckreiz")]
    [InlineData("2026-12-03 0505 (1) - Kratzen verstärkt Juckreiz")]
    public void OldNotesCountAsNamed(string n) => Assert.True(NoteNaming.IsAlreadyNamed(n));

    [Theory]
    [InlineData("2026-12-07 06-15 - Recording")]
    [InlineData("2026-12-07 06-15 - Recording 2")]
    [InlineData("2026-12-07 06-15 - Aufnahme")]
    public void RecorderPlaceholderNamesAreNotNamed(string n) => Assert.False(NoteNaming.IsAlreadyNamed(n));

    [Theory]
    [InlineData("2026-12-11 1930")]
    [InlineData("2026-12-11 1930 (2)")]
    [InlineData("Recording 2026-12-05 15-52")]
    [InlineData("Recording 2026-12-05 05-58 (1)")]
    public void NewRecordingsAreNotNamed(string n) => Assert.False(NoteNaming.IsAlreadyNamed(n));

    [Fact] public void ReadsTimeFromRecordingName() =>
        Assert.Equal(new DateTime(2026, 12, 5, 15, 52, 0), NoteNaming.TimeFromFileName("Recording 2026-12-05 15-52"));

    [Fact] public void NoTimeInName() => Assert.Null(NoteNaming.TimeFromFileName("Neue Aufnahme 12"));
}

public class RenameTitleTests
{
    [Theory]
    [InlineData("2026-12-03 0505 - Kratzen verstärkt Juckreiz", "Kratzen verstärkt Juckreiz")]
    [InlineData("2026-12-03 0505 (2) - Titel - mit Strich", "Titel - mit Strich")]
    [InlineData("2026-12-03 0505 Alter Titel", "Alter Titel")]
    [InlineData("2026-12-03 05-05 Juckreiz Kniekehlen", "Juckreiz Kniekehlen")]
    [InlineData("Einkaufsliste", "Einkaufsliste")]
    public void TitleOfStripsDateAndCounter(string name, string title) => Assert.Equal(title, NoteNaming.TitleOf(name));

    [Fact]
    public void NewTitleKeepsTimeAndCounterSoTheNoteStaysNamed()
    {
        var name = NoteNaming.RenamedFor("2026-12-03 0505 (2) - Alt", "Einkaufsliste", ["2026-12-03 0505 - Andere"], DateTime.Now, DateTime.Now);
        Assert.Equal("2026-12-03 0505 (2) - Einkaufsliste", name);
        Assert.True(NoteNaming.IsAlreadyNamed(name));
    }
}

public class RecordingKeyTests
{
    [Theory]
    [InlineData("2026-12-21 0503", "2026-12-21 0503 1")]
    [InlineData("2026-12-21 0503 - Testaufnahme", "2026-12-21 0503 1")]
    [InlineData("2026-12-21 0503h Titel", "2026-12-21 0503 1")]
    [InlineData("2026-12-21 0503 (2) - Titel", "2026-12-21 0503 2")]
    public void The_key_stays_the_same_when_a_title_is_added(string name, string key) => Assert.Equal(key, NoteNaming.RecordingKey(name));

    [Theory]
    [InlineData("Recording 2026-12-05 15-52")]
    [InlineData("2026-12-21 05031 Titel")]
    [InlineData("note")]
    public void Names_without_a_recording_time_have_no_key(string name) => Assert.Null(NoteNaming.RecordingKey(name));

}
