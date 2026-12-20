using Jotter.Core;
using Xunit;

public class ChangelogTests
{
    [Fact]
    public void Reads_releases_dates_and_entries()
    {
        var releases = Changelog.Parse("# Changelog\n\nIntro text.\n\n## Unreleased\n\n- New thing\n  that wraps.\r\n\n## 1.0.0-Alpha1 (2026-12-06)\n\n- First\n* Second\n\n## 0.9 (2026-01-01)\n");
        Assert.Equal(2, releases.Count);
        Assert.True(releases[0].IsUnreleased);
        Assert.Null(releases[0].Date);
        Assert.Equal(["New thing that wraps."], releases[0].Items);
        Assert.Equal("1.0.0-Alpha1", releases[1].Version);
        Assert.Equal("2026-12-06", releases[1].Date);
        Assert.Equal(["First", "Second"], releases[1].Items);
    }

    [Fact]
    public void Built_in_changelog_has_releases_with_entries()
    {
        var releases = Changelog.Load();
        Assert.NotEmpty(releases);
        Assert.All(releases, r => Assert.NotEmpty(r.Items));
        Assert.Contains(releases, r => r.Version == "1.0.0-Alpha1");
    }
}
