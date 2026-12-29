using Jotter.Core;

namespace Jotter.Desktop;

public sealed partial class MainPresenter
{
    // ---- Updates ----

    /// <summary>The newer release found by the last check (also kept in the settings, so the hint survives a restart).</summary>
    UpdateInfo? update;
    IUiTimer? updateTimer;
    bool installingUpdate;

    void StartUpdateChecks()
    {
        // A kept offer counts only while it is still newer than this version (the user may have updated by hand) and fits the channel.
        var kept = settings.PendingUpdate;
        update = kept != null && IsNewer(kept.Tag) && ReleaseChannels.Offers(settings.UpdateChannel, kept) ? kept : null;
        if (update == null && settings.PendingUpdate != null) { settings.PendingUpdate = null; try { SaveSettings(); } catch { } }
        UpdateTray();
        updateTimer ??= ui.CreateTimer(TimeSpan.FromHours(3));
        updateTimer.Tick += async (_, _) => await UpdateTickAsync();
        updateTimer.Start();
        _ = UpdateTickAsync();
    }

    static bool IsNewer(string tag) => AppVersion.TryParse(tag) is { } v && AppVersion.TryParse(VersionInfo.Current) is { } me && v.CompareTo(me) > 0;

    /// <summary>The automatic check: only when switched on and a day has passed since the last one.</summary>
    async Task UpdateTickAsync()
    {
        if (!settings.CheckForUpdates || installingUpdate || !UpdateChecker.Due(settings.LastUpdateCheck, DateTime.Now)) { await MaybeAutoUpdateAsync(); return; }
        await CheckUpdatesAsync(manual: false, settings.UpdateChannel);
    }

    /// <summary>One request to GitHub. Manual checks (the "Check now" button) ignore the daily limit and never open the popup.</summary>
    async Task<UpdateResult> CheckUpdatesAsync(bool manual, string channel)
    {
        var r = await Task.Run(() => UpdateChecker.CheckAsync(VersionInfo.Current, channel, CancellationToken.None));
        if (r.Error != null) { Log.Info("Update check: " + r.Error); return r; }
        // "Check now" with a channel that is not saved (yet): only show the result, never keep or install it.
        if (channel != settings.UpdateChannel) return r;
        settings.LastUpdateCheck = DateTime.Now;
        var isNew = r.Update != null && r.Update.Tag != update?.Tag;
        update = r.Update;
        settings.PendingUpdate = r.Update;
        try { SaveSettings(); } catch { }
        Log.Info(r.Update == null ? "Update check: up to date" : $"Update check: {r.Update.Tag} is available");
        UpdateTray();
        if (!manual && isNew) await AnnounceUpdateAsync(r.Update!);
        return r;
    }

    async Task AnnounceUpdateAsync(UpdateInfo u)
    {
        if (await MaybeAutoUpdateAsync() || Ending) return;
        if (!settings.UpdatePopup || settings.DismissedUpdate == u.Tag) return;
        if (!IsVisible) { tray?.ShowHint("Jotter", Strings.Get("TrayUpdateHint", u.Version)); return; }   // hidden in the tray: no popup out of nowhere
        await OfferUpdateAsync(u);
    }

    /// <summary>With "Install updates automatically" on: installs a found update as soon as nothing is being processed or recorded. True when it started.</summary>
    async Task<bool> MaybeAutoUpdateAsync()
    {
        if (update == null || !settings.CheckForUpdates || !settings.AutoUpdate || VersionInfo.IsDebug || scanning || Recording || recordBusy || installingUpdate || !UpdateChecker.CanInstall(update)) return false;
        await InstallUpdateAsync(update, automatic: true);
        return installingUpdate;
    }

    async Task OfferUpdateAsync(UpdateInfo u)
    {
        var canInstall = !VersionInfo.IsDebug && UpdateChecker.CanInstall(u);
        var note = VersionInfo.IsDebug ? Strings.Get("UpdateDebugNote") : canInstall ? null : Strings.Get("UpdateNoInstaller");
        var (choice, dontShowAgain) = await view.OfferUpdateAsync(u, canInstall, note);
        if (dontShowAgain) { settings.DismissedUpdate = u.Tag; try { SaveSettings(); } catch { } }   // no more popup for this version; the hint in the settings and the tray stays
        if (choice == UpdateChoice.OpenPage)
        {
            try { platform.OpenUrl(u.PageUrl); }
            catch (Exception ex) { Log.Error("Could not open the release page", ex); }
        }
        else if (choice == UpdateChoice.Install) await InstallUpdateAsync(u);
    }

    /// <summary>Downloads and verifies the installer, starts it silently and closes Jotter; the installer starts the new version afterwards.</summary>
    /// <param name="automatic">Nobody asked for it right now: it does not cut off a recording, a run or a benchmark that began during the download. The next check tries again.</param>
    async Task InstallUpdateAsync(UpdateInfo u, bool automatic = false)
    {
        if (installingUpdate || VersionInfo.IsDebug) return;
        installingUpdate = true;
        try
        {
            SetStatus(Strings.Get("UpdateDownloading", 0));
            var lastPercent = -1;
            var path = await Task.Run(() => UpdateChecker.DownloadAsync(u, Path.Combine(Path.GetTempPath(), "Jotter-update"), (done, total) =>
            {
                var p = total > 0 ? (int)(done * 100 / total) : 0;
                if (p == lastPercent) return;
                lastPercent = p;
                ui.Post(() => SetStatus(Strings.Get("UpdateDownloading", p)));
            }, CancellationToken.None));
            var working = scanning && !syncOnly;
            if (automatic && (Recording || recordBusy || working)) { installingUpdate = false; if (!working) SetReady(); return; }
            if (!await LeaveEditsAsync()) { installingUpdate = false; return; }
            Log.Info("Starting the installer of " + u.Tag);
            UpdateChecker.Installer.Start(path);
            await QuitAsync();
        }
        catch (Exception ex)
        {
            installingUpdate = false;
            Log.Error("Update failed", ex);
            SetReady();
            await view.AskAsync(Strings.Get("UpdateFailed", ex.Message));
        }
    }
}
