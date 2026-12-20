using Jotter.Core;

namespace Jotter.Tests;

public class NoteSearchTests
{
    const string Name = "2026-12-07 0615h - Kleingeld für Münzmaschinen";

    [Fact]
    public void EmptyQueryMatchesEverything()
    {
        Assert.Empty(NoteSearch.Terms("   "));
        Assert.True(NoteSearch.Matches(Name, (string?)null, NoteSearch.Terms("")));
    }

    [Theory]
    [InlineData("kleingeld")]
    [InlineData("MÜNZ")]
    [InlineData("munz")]          // accents are ignored
    [InlineData("2026-12-07")]    // the date is part of the name
    [InlineData("0615h")]
    public void FindsNameParts(string query) =>
        Assert.True(NoteSearch.Matches(Name, (string?)null, NoteSearch.Terms(query)));

    [Fact]
    public void FindsTranscriptText_AndReadsItOnlyWhenNeeded()
    {
        var reads = 0;
        string Text() { reads++; return "Noch Euro-Münzen für den Automaten holen."; }

        Assert.True(NoteSearch.Matches(Name, Text, NoteSearch.Terms("kleingeld")));
        Assert.Equal(0, reads);   // name hit: the transcript is not read
        Assert.True(NoteSearch.Matches(Name, Text, NoteSearch.Terms("automaten")));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void EveryWordMustMatch_InNameOrTranscript()
    {
        var terms = NoteSearch.Terms("kleingeld  automaten");
        Assert.True(NoteSearch.Matches(Name, "zum Automaten", terms));
        Assert.False(NoteSearch.Matches(Name, "zur Bank", terms));
        Assert.False(NoteSearch.Matches(Name, (string?)null, terms));
    }
}
