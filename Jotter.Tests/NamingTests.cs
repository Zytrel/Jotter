using Jotter.Core;
using Xunit;

// The naming rules both apps share (named or not, counters, times, titles, recording keys) are checked by the cases in
// testdata/shared/note-naming.json (SharedCoreTests); these are the parts only the Windows app has.
public class NamingTests
{
    [Fact] public void TitleSkipsFillerGerman() =>
        Assert.Equal("Backup bei GMX anstoßen", new HeuristicTitleGenerator().Generate("Also ich muss Backup bei GMX anstoßen. Und noch was."));

    [Fact] public void TitleSkipsFillerEnglish() =>
        Assert.Equal("Call the dentist tomorrow", new HeuristicTitleGenerator().Generate("Okay so I need to call the dentist tomorrow. Also milk."));

    [Fact] public void Parts_are_read_from_both_formats()
    {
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

    [Fact] public void A_new_title_falls_back_to_the_older_file_time()
    {
        var created = new DateTime(2026, 12, 4, 8, 0, 0);
        var written = new DateTime(2026, 12, 4, 9, 30, 0);
        Assert.Equal("2026-12-04 0800 - Neu", NoteNaming.RenamedFor("Interview", "Neu", [], created, written));
        Assert.Equal("2026-12-04 0800 - Neu", NoteNaming.RenamedFor("Interview", "Neu", [], written, created));
    }
}
