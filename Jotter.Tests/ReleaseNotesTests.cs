using Jotter.Core;
using Xunit;

public class ReleaseNotesTests
{
    [Fact]
    public void Reads_releases_dates_and_entries()
    {
        var releases = ReleaseNotes.Parse("# Release Notes\n\nIntro text.\n\n## Unreleased\n\n- New thing\n  that wraps.\r\n\n## 1.0.0-Alpha1 (2026-12-06)\n\n- First\n* Second\n\n## 0.9 (2026-01-01)\n");
        Assert.Equal(2, releases.Count);
        Assert.True(releases[0].IsUnreleased);
        Assert.Null(releases[0].Date);
        Assert.Equal(["New thing that wraps."], releases[0].Items);
        Assert.Equal("1.0.0-Alpha1", releases[1].Version);
        Assert.Equal("2026-12-06", releases[1].Date);
        Assert.Equal(["First", "Second"], releases[1].Items);
    }

    [Fact]
    public void Reads_groups_and_keeps_entries_without_a_heading()
    {
        var releases = ReleaseNotes.Parse("## 2.0\n### New\n- A\n  wraps\n### Empty\n### Fixed\n- B\n## 1.0\n- C\n");
        Assert.Equal(["New", "Fixed"], releases[0].Groups.Select(g => g.Title));
        Assert.Equal(["A wraps", "B"], releases[0].Items);
        Assert.Null(Assert.Single(releases[1].Groups).Title);
    }

    [Fact]
    public void Built_in_notes_have_releases_with_entries()
    {
        var releases = ReleaseNotes.Load();
        Assert.NotEmpty(releases);
        Assert.All(releases, r => Assert.NotEmpty(r.Items));
        Assert.Contains(releases, r => r.Version == "1.0.0-Alpha1");
    }

    [Fact]
    public void German_notes_match_the_English_ones_release_by_release()
    {
        var en = ReleaseNotes.Load();
        var de = ReleaseNotes.Load("de");
        Assert.Equal(en.Select(r => (r.Version, r.Date, r.Items.Count)), de.Select(r => (r.Version, r.Date, r.Items.Count)));
        Assert.Equal(en.SelectMany(r => r.Groups).Select(g => (German(g.Title), g.Items.Count)), de.SelectMany(r => r.Groups).Select(g => (g.Title, g.Items.Count)));
        Assert.NotEqual(en[0].Items[0], de[0].Items[0]);
    }

    /// <summary>The German heading for an English one; an unknown heading fails the comparison.</summary>
    static string? German(string? title) => title switch { null => null, "New" => "Neu", "Changed" => "Geändert", "Fixed" => "Behoben", _ => "?" + title };
}
