namespace Jotter.Core;

/// <summary>What <see cref="DriveListingCache"/> needs from Drive: its feed of changes.</summary>
public interface IDriveChanges
{
    /// <summary>The marker for <see cref="ChangedSinceAsync"/>: everything that changes from now on comes after it.</summary>
    Task<string> StartPageTokenAsync(CancellationToken ct = default);

    /// <summary>
    /// Did anything the app can see change since the marker (content, name, a property, the trash, a new or removed file)?
    /// With no change, the marker for the next question comes back.
    /// </summary>
    Task<(bool Changed, string? Next)> ChangedSinceAsync(string pageToken, CancellationToken ct = default);
}

/// <summary>
/// The Drive folder as the last sync saw it, so that a look at Drive that finds nothing new costs one small request instead of
/// the whole listing (the app looks every 2 minutes). The rule is all or nothing: Drive is asked whether anything changed since
/// the listing was read; any change at all, any doubt and any error means the whole folder is read again. Nothing is ever
/// worked out from the changes themselves, so a file never counts as deleted because a change was missed.
/// A listing is only kept when the sync that used it wrote nothing to Drive (<see cref="Keep"/>), and for
/// <see cref="MaxAge"/> at most, so that even a change Drive did not report shows up after that time.
/// </summary>
public sealed class DriveListingCache(Func<DateTime>? utcNow = null)
{
    /// <summary>After this time the whole folder is read again, whatever the changes say.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

    /// <summary>The answer of <see cref="LookAsync"/>; pass it on to <see cref="Keep"/> with the listing the sync used.</summary>
    /// <param name="Known">The listing to sync with; null when the folder has to be read.</param>
    public sealed record Look(List<DriveFile>? Known, string? Token, DateTime ReadUtc);

    readonly Func<DateTime> now = utcNow ?? (() => DateTime.UtcNow);
    string? folder;
    List<DriveFile>? listing;
    string? token;
    DateTime readUtc;

    /// <summary>Forgets the listing: the next look reads the whole folder.</summary>
    public void Drop() { folder = null; listing = null; token = null; }

    /// <summary>
    /// The look at Drive before a sync. What was kept is forgotten here in any case; only <see cref="Keep"/> after a sync that
    /// went through makes a listing count again.
    /// </summary>
    public async Task<Look> LookAsync(IDriveChanges api, string folderId, CancellationToken ct = default)
    {
        var (kept, since, read) = (listing, token, readUtc);
        var age = now() - read;
        var usable = kept != null && since != null && folder == folderId && age >= TimeSpan.Zero && age < MaxAge;
        Drop();
        try
        {
            if (usable)
            {
                var (changed, next) = await api.ChangedSinceAsync(since!, ct);
                if (!changed && !string.IsNullOrEmpty(next)) return new(kept, next, read);
            }
            // The marker is taken before the folder is read: a change in between is in the listing and is reported once more.
            return new(null, await api.StartPageTokenAsync(ct), now());
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The sync reads the folder itself and reports what is wrong with Drive, if anything is.
            Log.Info("Drive: the changes could not be asked for, reading the whole folder: " + ex.Message);
            return new(null, null, now());
        }
    }

    /// <summary>Keeps the listing a sync used, when that sync wrote nothing to Drive (its own changes would not be in it).</summary>
    public void Keep(string folderId, Look look, List<DriveFile> used)
    {
        if (string.IsNullOrEmpty(look.Token)) { Drop(); return; }
        (folder, listing, token, readUtc) = (folderId, used, look.Token, look.ReadUtc);
    }
}
