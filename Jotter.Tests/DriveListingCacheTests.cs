using Jotter.Core;
using Xunit;

namespace Jotter.Tests;

public class DriveListingCacheTests
{
    sealed class Changes : IDriveChanges
    {
        public int Markers, Questions;
        public bool Changed;
        public Exception? Fails;
        public string? Asked;

        public Task<string> StartPageTokenAsync(CancellationToken ct = default) => Task.FromResult("start" + ++Markers);

        public Task<(bool Changed, string? Next)> ChangedSinceAsync(string pageToken, CancellationToken ct = default)
        {
            Questions++; Asked = pageToken;
            if (Fails != null) throw Fails;
            return Task.FromResult<(bool, string?)>(Changed ? (true, null) : (false, pageToken + "+"));
        }
    }

    static List<DriveFile> Listing(string name) => [new("id", name, "audio/mp4", 1, "md5", DateTime.UtcNow, DateTime.UtcNow)];

    [Fact] public async Task The_first_look_reads_the_folder_and_takes_the_marker_before()
    {
        var c = new Changes(); var cache = new DriveListingCache();
        var look = await cache.LookAsync(c, "F");
        Assert.Null(look.Known); Assert.Equal("start1", look.Token);
        Assert.Equal(0, c.Questions);
    }

    [Fact] public async Task Without_a_change_the_kept_listing_is_used_again_and_again()
    {
        var c = new Changes(); var cache = new DriveListingCache();
        var listing = Listing("a.m4a");
        cache.Keep("F", await cache.LookAsync(c, "F"), listing);
        var second = await cache.LookAsync(c, "F");
        Assert.Same(listing, second.Known); Assert.Equal("start1", c.Asked); Assert.Equal("start1+", second.Token);
        cache.Keep("F", second, second.Known!);
        var third = await cache.LookAsync(c, "F");
        Assert.Same(listing, third.Known); Assert.Equal("start1+", c.Asked);
        Assert.Equal(1, c.Markers);
    }

    [Fact] public async Task Any_change_means_the_whole_folder_is_read_with_a_new_marker()
    {
        var c = new Changes(); var cache = new DriveListingCache();
        cache.Keep("F", await cache.LookAsync(c, "F"), Listing("a.m4a"));
        c.Changed = true;
        var look = await cache.LookAsync(c, "F");
        Assert.Null(look.Known); Assert.Equal("start2", look.Token);
    }

    [Fact] public async Task A_listing_counts_only_when_the_sync_kept_it()
    {
        // A sync that failed, was stopped or wrote to Drive does not keep its listing: the next look reads the folder.
        var c = new Changes(); var cache = new DriveListingCache();
        cache.Keep("F", await cache.LookAsync(c, "F"), Listing("a.m4a"));
        Assert.NotNull((await cache.LookAsync(c, "F")).Known);   // not kept after this look
        Assert.Null((await cache.LookAsync(c, "F")).Known);
    }

    [Fact] public async Task Another_folder_an_old_listing_or_a_clock_set_back_read_the_folder_again()
    {
        var c = new Changes(); var time = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        var cache = new DriveListingCache(() => time);
        cache.Keep("F", await cache.LookAsync(c, "F"), Listing("a.m4a"));
        Assert.Null((await cache.LookAsync(c, "G")).Known);

        cache.Keep("F", await cache.LookAsync(c, "F"), Listing("a.m4a"));
        time += DriveListingCache.MaxAge - TimeSpan.FromMinutes(1);
        var look = await cache.LookAsync(c, "F");
        Assert.NotNull(look.Known);
        cache.Keep("F", look, look.Known!);
        time += TimeSpan.FromMinutes(2);   // the age counts from when the folder was read, not from the last look
        Assert.Null((await cache.LookAsync(c, "F")).Known);

        cache.Keep("F", await cache.LookAsync(c, "F"), Listing("a.m4a"));
        time -= TimeSpan.FromHours(1);
        Assert.Null((await cache.LookAsync(c, "F")).Known);
    }

    [Fact] public async Task When_the_changes_cannot_be_asked_the_folder_is_read_and_nothing_is_kept()
    {
        var c = new Changes(); var cache = new DriveListingCache();
        cache.Keep("F", await cache.LookAsync(c, "F"), Listing("a.m4a"));
        c.Fails = new IOException("Google Drive error 400: Invalid page token");
        var look = await cache.LookAsync(c, "F");
        Assert.Null(look.Known); Assert.Null(look.Token);
        cache.Keep("F", look, Listing("a.m4a"));   // without a marker there is nothing to ask about next time
        c.Fails = null;
        var next = await cache.LookAsync(c, "F");
        Assert.Null(next.Known); Assert.Equal("start2", next.Token);
    }

    [Fact] public async Task A_stopped_look_is_not_taken_for_an_error()
    {
        var c = new Changes { Fails = new OperationCanceledException() }; var cache = new DriveListingCache();
        cache.Keep("F", await cache.LookAsync(c, "F"), Listing("a.m4a"));
        using var stop = new CancellationTokenSource(); stop.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => cache.LookAsync(c, "F", stop.Token));
    }
}
