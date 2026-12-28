using Jotter.Core;

namespace Jotter.Desktop;

/// <summary>What the page of a running recording says; its time and level come more often (<see cref="IMainView.ShowRecordingLevel"/>).</summary>
/// <param name="Name">The name the recording will get.</param>
/// <param name="Warning">A line in red, null when all is well.</param>
public sealed record RecordingView(string Name, RecordingState State, string? Warning);

public enum RecordingState { Running, Paused, Saving }

// Recording with a microphone of this computer. While it runs, the sound goes into a file outside the audio folder
// (RecordingStore), so neither the watcher, a run nor a sync sees it; it moves into the audio folder when it is complete.
public sealed partial class MainPresenter
{
    readonly RecordingStore recordings;
    RecordingSession? recording;
    bool recordBusy;           // the microphone is being opened, or the recording is being saved
    Task saving = Task.CompletedTask;
    readonly SemaphoreSlim saveGate = new(1);   // one recording is saved at a time: two would take the same name
    IUiTimer? recordTimer;
    int recordTicks;
    string storageLeft = "";
    string? microphoneNote;    // the chosen microphone is not there and the default one records
    RecordingView? shownRecording;

    bool Recording => recording != null || !saving.IsCompleted;

    IDisposable? microphoneWatch;
    bool microphoneThere = true;   // as the window starts; also when the system does not say
    bool checkingMicrophone, checkMicrophoneAgain;

    /// <summary>The record button is there while a microphone is connected, and comes and goes with it.</summary>
    async Task WatchMicrophonesAsync()
    {
        try
        {
            var watch = await Task.Run(() => platform.Recorder.WatchMicrophones(() => ui.Post(() => _ = CheckMicrophoneAsync())));
            microphoneWatch = watch;
            if (closed) { StopWatchingMicrophones(); return; }
        }
        catch (Exception ex) { Log.Error("Microphones that come and go are not noticed", ex); }
        await CheckMicrophoneAsync();   // after the watch began, so nothing is missed in between
    }

    /// <summary>One device often reports several changes at once: they are answered by one more look.</summary>
    async Task CheckMicrophoneAsync()
    {
        if (closed) return;
        if (checkingMicrophone) { checkMicrophoneAgain = true; return; }
        checkingMicrophone = true;
        try
        {
            do
            {
                checkMicrophoneAgain = false;
                var there = true;
                try { there = await Task.Run(platform.Recorder.HasMicrophone); }
                catch (Exception ex) { Log.Error("Looking for a microphone failed", ex); }
                if (closed) return;
                if (there == microphoneThere) continue;
                Log.Info(there ? "A microphone is connected" : "No microphone is connected");
                view.ShowMicrophone(microphoneThere = there);
            } while (checkMicrophoneAgain);
        }
        finally { checkingMicrophone = false; }
    }

    void StopWatchingMicrophones()
    {
        if (microphoneWatch is not { } watch) return;
        microphoneWatch = null;
        try { Task.Run(watch.Dispose).Wait(2000); } catch (Exception ex) { Log.Error("Ending the watch for microphones failed", ex); }
    }

    /// <summary>The record button.</summary>
    public async Task StartRecordingAsync()
    {
        if (Recording || recordBusy || Ending) return;
        if (!AudioFolder.IsUsable(folder)) { await PickFolderAsync(); return; }   // nowhere to put it yet
        if (!await LeaveEditsAsync() || Ending || Recording || recordBusy) return;
        recordBusy = true;
        StopPlayback();
        try
        {
            var (id, name, rate, bitRate) = (settings.Microphone, settings.MicrophoneName, RecordingFormat.ValidSampleRate(settings.RecordSampleRate), RecordingFormat.ValidBitRate(settings.RecordBitRate));
            var (session, fellBack) = await Task.Run(() => OpenSession(id, rate, bitRate));
            if (Ending) { await Task.Run(session.Dispose); return; }   // closed in this moment: the few words are saved at the next start
            microphoneNote = fellBack ? Strings.Get("MicrophoneMissing", name) : null;
            recording = session;
            session.Ended += ex => ui.Post(() => _ = RecordingEndedAsync(session, ex));
        }
        catch (Exception ex)
        {
            Log.Error("Recording could not be started", ex);
            await TellAsync(Strings.Get("RecordFailed"));
            return;
        }
        finally { recordBusy = false; }
        Log.Info("Recording started");
        KeepAwake(true);
        recordTicks = 0;
        recordTimer ??= ui.CreateTimer(TimeSpan.FromMilliseconds(RecordingSession.LevelMs));
        recordTimer.Tick -= RecordTick; recordTimer.Tick += RecordTick;
        recordTimer.Start();
        RecordTick(null, EventArgs.Empty);
        ShowTrayState();
        if (recording.HasEnded) await RecordingEndedAsync(recording, null);   // before anybody listened
    }

    /// <summary>Opens the chosen microphone, or the default one when that is not connected.</summary>
    (RecordingSession Session, bool FellBack) OpenSession(string id, int rate, int bitRate)
    {
        RecordingSession Open(string microphone)
        {
            var now = DateTime.Now;
            var path = recordings.New(now, bitRate);
            var mic = platform.Recorder.Open(microphone, rate);
            try { return new RecordingSession(mic, path, rate, now, recordings.FreeBytes); }
            catch { mic.Dispose(); throw; }
        }
        if (id.Length == 0) return (Open(""), false);
        try { return (Open(id), false); }
        catch (Exception ex) { Log.Error("The chosen microphone cannot be opened, using the default one", ex); return (Open(""), true); }
    }

    void KeepAwake(bool on) { try { platform.Recorder.KeepAwake(on); } catch (Exception ex) { Log.Error("Keeping the computer awake failed", ex); } }

    void RecordTick(object? sender, EventArgs e)
    {
        if (recording is not { } r) return;
        if (recordTicks++ % 10 == 0)
        {
            var left = r.Left;
            storageLeft = left.TotalHours >= 2 ? Strings.Get("StorageHours", (int)left.TotalHours) : Strings.Get("StorageMinutes", (int)left.TotalMinutes);
        }
        ShowRecording(r.Paused ? RecordingState.Paused : RecordingState.Running, r);
        var (levels, count) = r.LevelsSoFar;
        view.ShowRecordingLevel(RecordingTime(r.Elapsed), levels, count, storageLeft);
    }

    void ShowRecording(RecordingState state, RecordingSession r)
    {
        var now = new RecordingView(NoteNaming.Prefix(r.StartedAt), state, state == RecordingState.Saving ? null : r.Silent && !r.Paused ? Strings.Get("NoSound") : microphoneNote);
        if (now == shownRecording) return;
        view.ShowRecording(shownRecording = now);
    }

    void HideRecording()
    {
        if (recording != null) return;
        view.ShowRecording(shownRecording = null);
        ShowTrayState();
    }

    /// <summary>"00:12", with hours from the first one on.</summary>
    static string RecordingTime(TimeSpan t) => t.ToString(t.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The pause button.</summary>
    public void TogglePauseRecording()
    {
        if (recording is not { } r) return;
        r.Paused = !r.Paused;
        RecordTick(null, EventArgs.Empty);
    }

    /// <summary>The bin: asks first; the recording goes on meanwhile.</summary>
    public async Task DiscardRecordingAsync()
    {
        if (recording is not { } r) return;
        var (yes, _) = await view.ConfirmAsync("Jotter", Strings.Get("DiscardRecording"), Strings.Get("DiscardChanges"), Strings.Get("Cancel"), remember: false);
        if (!yes || recording != r) return;   // stopped or ended by itself while the question was open: it is saved
        TakeRecording();
        await Task.Run(() =>
        {
            r.Dispose();
            try { File.Delete(r.Path); } catch (Exception ex) { Log.Error("Deleting the discarded recording failed", ex); }
        });
        Log.Info("Recording discarded by the user");
        HideRecording();
    }

    /// <summary>The check: ends the recording and saves it as a new note.</summary>
    public Task StopRecordingAsync() => SaveRecordingAsync(null);

    /// <summary>The microphone went away or the disk is full: what was recorded until then is saved, and the user hears why it ended.</summary>
    Task RecordingEndedAsync(RecordingSession r, Exception? ex)
    {
        if (recording != r) return Task.CompletedTask;
        Log.Error("The recording ended by itself", ex ?? new IOException("The microphone stopped."));
        return SaveRecordingAsync(Strings.Get(ex is IOException || r.Left <= TimeSpan.Zero ? "RecordEndedDisk" : "RecordEndedMicrophone"));
    }

    RecordingSession? TakeRecording()
    {
        var r = recording;
        recording = null;
        recordTimer?.Stop();
        KeepAwake(false);
        return r;
    }

    Task SaveRecordingAsync(string? why)
    {
        if (TakeRecording() is not { } r) return saving;
        return saving = SaveAsync(r, why);
    }

    async Task SaveAsync(RecordingSession r, string? why)
    {
        ShowRecording(RecordingState.Saving, r);
        string? name = null; Exception? failed = null;
        var into = folder;
        await saveGate.WaitAsync();
        try { name = await Task.Run(() => { r.Dispose(); return recordings.Save(r.Path, into, platform.Recorder); }); }
        catch (Exception ex) { failed = ex; Log.Error("The recording could not be saved, it is kept for the next start: " + r.Path, ex); }
        finally { saveGate.Release(); }
        if (Ending || closingAfterSave) return;
        ShowSaved(name);
        ui.Post(async () =>   // after "saving" is over
        {
            if (Ending) return;
            HideRecording();
            if (name != null) TakeUpSaved();
            if (failed != null) await TellAsync(Strings.Get("RecordSaveFailed", failed.Message));
            else if (why != null) await TellAsync(why);
        });
    }

    /// <summary>The new note is in the list, and open when nothing else is going on.</summary>
    void ShowSaved(string? name)
    {
        if (name == null) return;
        try { RefreshList(); } catch (Exception ex) { Log.Error("Listing the new recording failed", ex); return; }
        if (IsVisible && !EditsPending && listed?.Contains(name) == true) view.SelectedNote = name;
    }

    /// <summary>
    /// Transcribes a saved recording, or with Auto-transcribe off only brings it to Drive. A run or sync on the way may have looked
    /// at the folder before: with Auto-transcribe on the next run starts right after it, else one more sync does.
    /// </summary>
    void TakeUpSaved()
    {
        if (!scanning) _ = ScanAndProcessAsync();
        else if (autoPaused) syncWanted = true;
        else runWanted = true;
    }

    bool closingAfterSave;

    /// <summary>Jotter closes: a running recording is saved first. Whatever goes wrong here, the raw recording stays and is saved at the next start.</summary>
    async Task FinishRecordingAsync()
    {
        if (!Recording) return;
        closingAfterSave = true;
        await SaveRecordingAsync(null);
    }

    /// <summary>The window is gone without that (an unexpected error): only the file is closed.</summary>
    void DropRecording()
    {
        if (TakeRecording() is not { } r) return;
        try { Task.Run(r.Dispose).Wait(5000); } catch (Exception ex) { Log.Error("Closing the recording failed", ex); }
    }

    /// <summary>Saves recordings that did not reach the audio folder: Jotter or the computer ended meanwhile, or the folder was not there.</summary>
    async Task RecoverRecordingsAsync()
    {
        if (!AudioFolder.IsUsable(folder)) return;
        await saveGate.WaitAsync();
        var names = new List<string>(); Exception? failed = null;
        try
        {
            var into = folder;
            foreach (var path in await Task.Run(recordings.Leftovers))
            {
                try { if (await Task.Run(() => recordings.Save(path, into, platform.Recorder)) is { } name) names.Add(name); }
                catch (Exception ex) { failed = ex; Log.Error("An earlier recording could not be saved: " + path, ex); }
            }
        }
        finally { saveGate.Release(); }
        if (Ending || (names.Count == 0 && failed == null)) return;
        if (names.Count > 0)
        {
            try { RefreshList(); } catch (Exception ex) { Log.Error("Listing the recovered recording failed", ex); }
            TakeUpSaved();
            await TellAsync(Strings.Get("RecordRecovered", string.Join("\n", names)));
        }
        if (failed != null && !Ending) await TellAsync(Strings.Get("RecordSaveFailed", failed.Message));
    }

    /// <summary>A message about a recording: in the window, or next to the tray icon while the window is hidden.</summary>
    async Task TellAsync(string text)
    {
        if (!IsVisible && tray is { IsVisible: true }) { tray.ShowHint("Jotter", text); return; }
        await view.AskAsync(text);
    }
}
