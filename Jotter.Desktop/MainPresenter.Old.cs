using Jotter.Core;

namespace Jotter.Desktop;

// "Delete old recordings": the question when the setting gets stricter, sharing the setting through Drive, and the clean-up
// itself (at the start, once a day, and right after the setting changed).
public sealed partial class MainPresenter
{
    bool oldDue;           // a clean-up is waiting for its moment (with Drive: the next sync that went through)
    readonly OldRule.Cache oldRuleCache = new();
    IUiTimer? oldRetry;

    OldRule OldRuleHere => new(settings.DeleteOld, settings.DeleteOldValue, settings.DeleteOldUnit, settings.DeleteOldAt);

    /// <summary>
    /// The settings were confirmed with another "Delete old recordings" than before. When more would be deleted than before
    /// (switched on, or a shorter period), asks first with the number of recordings that go now. False: keep the old setting.
    /// </summary>
    async Task<bool> ConfirmOldRuleAsync(Settings wanted, OldRule before)
    {
        var now = DateTime.Now;
        var stricter = wanted.DeleteOld && (!before.On || OldRecordings.IsShorter(wanted.DeleteOldValue, wanted.DeleteOldUnit, before.Value, before.Unit, now));
        if (!stricter || OldRecordings.Cutoff(wanted.DeleteOldValue, wanted.DeleteOldUnit, now) is not { } cutoff) return true;
        OldRecordings.Found found;
        try { found = await Task.Run(() => OldRecordings.Find(wanted.Folder, cutoff, stars.IsStarred, stored: RecordedDates(wanted, wanted.Folder))); }
        catch (Exception ex)
        {
            // Without the stars nobody can say what would go: the setting stays as it was.
            Log.Error("Counting the old recordings failed", ex);
            await view.AskAsync(ex.Message);
            return false;
        }
        if (found.Old.Count == 0) return true;   // nothing goes now; the note in the settings says what the option does
        var (yes, _) = await view.ConfirmAsync(Strings.Get("DeleteOld"), OldQuestion(found, wanted), OldCount("DeleteOldYes", found.Old.Count), Strings.Get("Cancel"), remember: false);
        return yes;
    }

    /// <summary>The recording dates fixed on Drive, as the last sync saw them; null without Drive.</summary>
    static Func<string, DateTime?>? RecordedDates(Settings s, string dir) =>
        s.Drive.Usable ? new DriveSync(null!, s.Drive.FolderId, dir).RecordedDates() : null;

    static string OldCount(string key, int n, string period = "") => Strings.Get(n == 1 ? key + "One" : key, n, period);

    /// <summary>"37 recordings are older than 1 year. They move to the Recycle Bin now, …": what happens, as the options are right now.</summary>
    static string OldQuestion(OldRecordings.Found found, Settings wanted)
    {
        var period = wanted.DeleteOldValue + " " + Strings.Get((wanted.DeleteOldValue == 1 ? "UnitOne." : "Unit.") + wanted.DeleteOldUnit);
        var text = OldCount("DeleteOldAsk", found.Old.Count, period) + " " + Strings.Get(wanted.Drive.Usable ? "DeleteOldAskDrive" : "DeleteOldAskLocal");
        return found.Starred == 0 ? text : text + "\n\n" + OldCount("DeleteOldAskStarred", found.Starred);
    }

    /// <summary>The user changed the setting: it counts as the newest for all devices and takes effect right away.</summary>
    void OldRuleChanged()
    {
        settings.DeleteOldAt = Math.Max(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), settings.DeleteOldAt + 1);
    }

    /// <summary>A clean-up is due (start, once a day, the setting changed). With Drive it waits for the next sync, so that the stars and the shared setting are current.</summary>
    void OldRecordingsDue()
    {
        oldDue = true;
        if (!settings.Drive.Usable) _ = RemoveOldAsync();
    }

    /// <summary>
    /// Brings the shared setting and this PC together: the newer change wins. False when Drive holds a value this version cannot
    /// read (a newer app wrote it): then nothing is deleted and nothing is written over. Call after a sync that went through.
    /// </summary>
    async Task<bool> SyncOldRuleAsync(IDriveApi api, string folderId, bool driveChanged, CancellationToken ct)
    {
        var local = OldRuleHere;
        if (await oldRuleCache.CheckAsync(api, folderId, local, driveChanged, ct) is not { } rule || OldRuleHere != local) return false;
        if (rule != local)
        {
            (settings.DeleteOld, settings.DeleteOldValue, settings.DeleteOldUnit, settings.DeleteOldAt) = (rule.On, rule.Value, rule.Unit, rule.At);
            try { SaveSettings(); } catch (Exception ex) { Log.Error("Settings could not be saved", ex); }
            Log.Info($"\"Delete old recordings\" taken over from another device: {(rule.On ? "on" : "off")}, {rule.Value} {rule.Unit}");
            if (rule.On) oldDue = true;
        }
        return true;
    }

    /// <summary>
    /// For a run: which files belong to notes that the clean-up takes at its next turn. They are neither processed (nothing is
    /// transcribed only to be removed right after) nor held back from Drive. Null while the option is off.
    /// </summary>
    Func<string, bool>? GoesAsOld()
    {
        if (!settings.DeleteOld || OldRecordings.Cutoff(settings.DeleteOldValue, settings.DeleteOldUnit, DateTime.Now) is not { } cutoff) return null;
        var dates = RecordedDates(settings, folder);
        return path => OldRecordings.IsOld(path, cutoff, stars.IsStarred, dates);
    }

    /// <summary>
    /// Moves the notes that are older than the period to the trash and returns how many went, whether they have a transcript
    /// yet or not. Never touches starred notes or the open note while it is played or worked on. With Drive, call only right
    /// after a sync that went through.
    /// </summary>
    async Task<int> RemoveOldAsync(string? driveFolder = null)
    {
        if (!oldDue || quitting || Ending) return 0;
        // A local retry timer may fire after Drive was enabled. Only a verified sync can clean a Drive folder.
        bool SameFolder() => (settings.Drive.Usable ? settings.Drive.FolderId : null) == driveFolder;
        if (!SameFolder()) return 0;
        if (!settings.DeleteOld) { oldDue = false; return 0; }
        var rule = OldRuleHere;
        var dir = folder;
        if (!AudioFolder.IsUsable(dir) || OldRecordings.Cutoff(settings.DeleteOldValue, settings.DeleteOldUnit, DateTime.Now) is not { } cutoff) return 0;
        if (!settings.Drive.Usable && scanning)
        {
            // A run is working in the folder: look again shortly.
            if (oldRetry == null) { oldRetry = ui.CreateTimer(TimeSpan.FromMinutes(1)); oldRetry.Tick += (_, _) => { oldRetry.Stop(); _ = RemoveOldAsync(); }; }
            oldRetry.Stop(); oldRetry.Start();
            return 0;
        }
        oldDue = false;
        // The open note stays while it is played or worked on: unsaved edits, or a re-transcription or an audio edit on the way.
        var open = shownNote ?? Selected;
        var busy = open != null && (EditsPending || !canDelete || playback != null) ? open : null;
        List<string> removed;
        try
        {
            var found = await Task.Run(() =>
            {
                // With Drive only what is there as it is here: a recording that could not go up yet stays until it has.
                var synced = driveFolder == null ? null : new DriveSync(null!, driveFolder, dir).SyncedCheck();
                return OldRecordings.Find(dir, cutoff, stars.IsStarred, n => busy != null && FileNames.Same(n, busy),
                    RecordedDates(settings, dir), synced);
            });
            if (found.Old.Count == 0 || folder != dir || !SameFolder() || rule != OldRuleHere || Ending) return 0;
            open = shownNote ?? Selected;
            if (open != null && (EditsPending || !canDelete || playback != null)) found.Old.RemoveAll(n => FileNames.Same(n, open));
            if (open != null && found.Old.Any(n => FileNames.Same(n, open))) { StopPlayback(); ReleaseAudioProbes(); }   // as before a deletion by hand
            removed = await Task.Run(() => OldRecordings.Remove(dir, found.Old, stars));
        }
        catch (Exception ex)
        {
            Log.Error("Removing old recordings failed", ex);   // e.g. the stars cannot be read: nothing was removed
            return 0;
        }
        if (removed.Count == 0) return 0;
        Log.Info($"Old recordings: {removed.Count} moved to the trash (older than {settings.DeleteOldValue} {settings.DeleteOldUnit})");
        try { RefreshList(); } catch (Exception ex) { Log.Error("Listing the folder failed", ex); }
        return removed.Count;
    }
}
