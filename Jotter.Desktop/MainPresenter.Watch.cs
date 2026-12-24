using Jotter.Core;

namespace Jotter.Desktop;

public sealed partial class MainPresenter
{
    // The audio folder is watched while the app runs, also while the window is hidden. In "inactive" tray mode new recordings only
    // appear in the list (and light the tray dot); transcribing and audio processing wait until the window is opened. New recordings (made,
    // copied or synced while Jotter runs, also during a run) are processed after a short quiet period, because they are often
    // still being written when they appear.
    FileSystemWatcher? watcher;
    IUiTimer? quietTimer;
    // Safety net while watching: change notifications can be lost (buffer overflow when a sync client drops many files at once,
    // network or virtual drives that report nothing), so the folder is also looked at every few minutes. Cheap: one directory listing.
    IUiTimer? pollTimer;

    /// <summary>Starts, moves or stops the folder watcher to match the window state, the settings and the folder.</summary>
    void UpdateWatching()
    {
        var wanted = AudioFolder.IsUsable(folder);   // also while hidden in the tray as "inactive": new recordings are noticed, only the processing waits
        if (!wanted) { StopWatching(); return; }
        if (watcher?.Path == folder) return;
        StopWatching();
        try
        {
            quietTimer = ui.CreateTimer(TimeSpan.FromSeconds(15));
            quietTimer.Tick += (_, _) => FolderQuiet();
            watcher = new FileSystemWatcher(folder) { IncludeSubdirectories = false };
            void Changed(object? s, FileSystemEventArgs e) => ui.Post(() => { quietTimer?.Stop(); quietTimer?.Start(); });
            watcher.Created += Changed; watcher.Renamed += Changed; watcher.Changed += Changed;
            // Lost events (buffer overflow) or a folder that went away for a moment (drive reconnected): start watching again and look now.
            watcher.Error += (_, e) => ui.Post(() =>
            {
                Log.Error("Watching the audio folder failed, starting again", e.GetException());
                StopWatching();
                UpdateWatching();
                quietTimer?.Start();
            });
            watcher.EnableRaisingEvents = true;
            pollTimer = ui.CreateTimer(TimeSpan.FromMinutes(2));
            pollTimer.Tick += (_, _) => { if (quietTimer is { IsEnabled: false }) FolderQuiet(); };   // a pending quiet period does it anyway
            pollTimer.Start();
            Log.Info("Watching " + folder);
        }
        catch (Exception ex) { Log.Error("The audio folder cannot be watched: " + folder, ex); StopWatching(); }
    }

    /// <summary>The folder was quiet for a while after a change: show what is there and process what is new.</summary>
    void FolderQuiet()
    {
        quietTimer?.Stop();
        if (scanning || view.HasOpenDialog) { quietTimer?.Start(); return; }   // not during a run or while a dialog is open: later
        try
        {
            if (!AudioFolder.IsUsable(folder)) return;
            RefreshList();
            if (!autoPaused && ProcessingActive && (NoteProcessor.HasPending(folder, noSpeech, failedFiles, cancelledFiles) || (settings.Api.TranscribeEnabled && redo.IsDue(folder)))) _ = ScanAndProcessAsync();
        }
        catch (Exception ex) { Log.Error("Looking for new recordings failed", ex); }
    }

    void StopWatching()
    {
        if (watcher != null) { watcher.Dispose(); watcher = null; Log.Info("Stopped watching the audio folder"); }
        quietTimer?.Stop(); quietTimer = null;
        pollTimer?.Stop(); pollTimer = null;
    }
}
