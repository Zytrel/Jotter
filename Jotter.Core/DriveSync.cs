using System.Text.Json;

namespace Jotter.Core;

/// <param name="Marked">Recordings whose edit status changed on Drive while their audio stayed the same.</param>
/// <param name="Paired">Transcripts renamed (here and on Drive) to the name of their recording, found by the note id.</param>
/// <param name="Originals">Untouched originals of recordings edited elsewhere, fetched from Drive into the backup folder (Restore works here then).</param>
public record DriveSyncReport(int Downloaded, int Uploaded, int Trashed, int RemovedLocally = 0, int Marked = 0, int Paired = 0, int Originals = 0)
{
    /// <summary>New local files that were left for the next sync (see <see cref="DriveSync.HoldNew"/>).</summary>
    public int Held { get; init; }

    public bool Changed => Downloaded + Uploaded + Trashed + RemovedLocally + Paired + Originals > 0;
}

/// <summary>What was synced for one Drive file the last time: its name, remote fingerprint and the local file's size/time.</summary>
public class DriveSyncEntry
{
    public string Name { get; set; } = "";
    public string Remote { get; set; } = "";
    public long LocalLength { get; set; }
    public long LocalWriteTicks { get; set; }
    /// <summary>The edit status Drive had for the file (see <see cref="AudioEditHistory.Property"/>); it can change without the content.</summary>
    public string AudioMark { get; set; } = "";
    /// <summary>The note the Drive file belongs to (see <see cref="NoteIds"/>); "" until Drive gave one.</summary>
    public string NoteId { get; set; } = "";
    /// <summary>The Drive version with the original that was already fetched (or found here) for this file, so it is fetched only once.</summary>
    public string OriginFetched { get; set; } = "";
    /// <summary>The digest of the original being put on Drive ahead of the edited recording; set until the edit is up, so an
    /// interrupted upload is resumed (the original on Drive is no newer version that wins over the edit here).</summary>
    public string UploadingOriginal { get; set; } = "";
    /// <summary>The recording date fixed on Drive (see <see cref="RecordedDate"/>), as Drive has it; "" until it has one.</summary>
    public string Recorded { get; set; } = "";
}

public class DriveSyncState
{
    public string FolderId { get; set; } = "";
    public Dictionary<string, DriveSyncEntry> Files { get; set; } = new();
    /// <summary>The notes the last run had to leave as they are, each with the reason (see <see cref="DriveSync.ProblemOf"/>).</summary>
    public Dictionary<string, string> Problems { get; set; } = new();
    /// <summary>The first sync of this folder has not gone through yet: what comes down is the collection as it is, nothing new.</summary>
    public bool Filling { get; set; }
    /// <summary>The recordings that had come down before <see cref="DriveSync.Unedited"/> existed were looked through for it, once.</summary>
    public bool LookedForUnedited { get; set; }
}

/// <summary>
/// Two-way mirror between a Drive folder and a local working folder. Jotter itself only ever works on the local folder; this
/// brings new recordings down before a run, and uploads results (renamed and normalized audio, transcripts) and removals after.
/// Nothing is ever deleted for good: removals go to the Drive trash here, and a file deleted on Drive goes to the Recycle Bin here (when unchanged since the last sync; otherwise it stays and is uploaded again).
/// With <paramref name="backup"/> (backups of originals on), the untouched original of an edited recording is kept on Drive as a version of
/// its file, and an original kept there by another device is fetched into the backup folder, so Restore works on every device.
/// </summary>
public class DriveSync(IDriveApi api, string folderId, string localDir, string? stateDir = null, AudioEditHistory? audioHistory = null, OriginalBackup? backup = null, ITrash? trash = null, Stars? stars = null)
{
    /// <summary>
    /// New local files (by name) that this sync leaves alone: recordings that the run asking for the sync is about to transcribe
    /// and name. They go up once, finished, with the sync after that run, instead of first as they were recorded and then again
    /// under their new name. The caller has to sync again without this (the report says how many were left).
    /// </summary>
    public Func<string, bool>? HoldNew { get; init; }

    /// <summary>
    /// Called with the path of every new recording that came from Drive as it was recorded: no device has edited its audio, and it
    /// was not brought back to its original either. Not for what the first sync of a folder brings. The first sync that knows this
    /// also names those of the last days (<see cref="LookBack"/>), which came down before.
    /// </summary>
    public Action<string>? Unedited { get; init; }

    /// <summary>How far back recordings are named that are here already (see <see cref="Unedited"/>).</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(7);

    /// <summary>
    /// Another audio folder was chosen since the last sync that went through (see <see cref="DriveSettings.IsOtherFolder"/>). The state
    /// kept for it can be old, so a file that is not there is no removal: it comes down again instead of going to the Drive trash.
    /// </summary>
    public bool FolderChanged { get; init; }

    /// <summary>The clock and the time zone of this computer; other ones in the tests.</summary>
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;
    public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Local;

    DateTime Here(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    bool Starred(string file) => stars?.IsStarred(Path.GetFileNameWithoutExtension(file)) == true;

    /// <summary>
    /// A starred note whose Drive file is gone stays here (and goes up again) unless the star was removed on the device that
    /// deleted it: that one sets the property before it moves the file to the Drive trash.
    /// </summary>
    async Task<bool> StarProtectsAsync(string id, string file, CancellationToken ct)
    {
        if (!Starred(file)) return false;
        var name = Path.GetFileNameWithoutExtension(file);
        Star? remote = null;
        try { remote = Star.Decode(await api.GetStarAsync(id, ct)); }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { Log.Info($"Drive: cannot ask for the star of {file}: {ex.Message}"); }
        if (remote == null || Star.Decide(stars!.Get(name), remote) != Star.Step.Adopt) return true;
        stars.Put(name, remote);
        return remote.On;
    }
    /// <summary>Where the sync state lives: outside the audio folder, one file per local folder and Drive folder.</summary>
    public static string DefaultStateDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter", "drive-state");

    /// <summary>Earlier versions kept the state inside the audio folder.</summary>
    const string OldStateName = ".jotter-drive.json";

    string StatePath
    {
        get
        {
            var key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(localDir)).ToLowerInvariant() + "|" + folderId;
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..16];
            return Path.Combine(stateDir ?? DefaultStateDir, hash + ".json");
        }
    }

    /// <summary>Takes over the state file an earlier version left in the audio folder (so nothing is uploaded or linked twice), then removes it from there.</summary>
    void MigrateOldState()
    {
        var old = Path.Combine(localDir, OldStateName);
        try
        {
            if (!File.Exists(old)) return;
            if (!File.Exists(StatePath))
            {
                var s = JsonSerializer.Deserialize<DriveSyncState>(File.ReadAllText(old));
                if (s != null && s.FolderId == folderId) SaveState(s);
            }
            File.Delete(old);
        }
        catch (Exception ex) { Log.Info("Moving the old Drive sync state failed: " + ex.Message); }
    }

    static readonly string[] Supported = [.. NoteProcessor.Extensions, ".txt"];
    public static bool IsSupported(string name) => Supported.Contains(Path.GetExtension(name).ToLowerInvariant());

    DriveSyncState LoadState()
    {
        MigrateOldState();
        try
        {
            if (File.Exists(StatePath))
            {
                var s = JsonSerializer.Deserialize<DriveSyncState>(File.ReadAllText(StatePath));
                if (s != null && s.FolderId == folderId) return s;
            }
        }
        catch (Exception ex) { Log.Error("Drive sync state unreadable, starting it fresh", ex); }
        return new DriveSyncState { FolderId = folderId, Filling = true, LookedForUnedited = true };
    }

    void SaveState(DriveSyncState s)
    {
        unsaved = 0;
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        AtomicFile.WriteAllText(StatePath, JsonSerializer.Serialize(s));
    }

    /// <summary>
    /// Saves after a step whose loss a later sync repairs by itself (a download or upload it would link again by its content, a
    /// removal it would see again): written with the next save, at the latest after <see cref="SaveEvery"/> such steps and at the end
    /// of the run (also when it fails). The whole state is written each time, so saving after every file made a first sync of
    /// thousands of files quadratic. Steps that must be on disk before the next one (renames, an original going up ahead of its
    /// edit) still use <see cref="SaveState"/>.
    /// </summary>
    void SaveSoon(DriveSyncState s)
    {
        if (++unsaved >= SaveEvery) SaveState(s);
    }

    int unsaved;
    const int SaveEvery = 50;

    static (long, long) Stamp(string path) { var f = new FileInfo(path); return (f.Length, f.LastWriteTimeUtc.Ticks); }
    static (long, long)? StampIfPresent(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? (file.Length, file.LastWriteTimeUtc.Ticks) : null;
    }
    static bool LocalChanged(DriveSyncEntry e, string path) { var (l, t) = Stamp(path); return l != e.LocalLength || t != e.LocalWriteTicks; }

    /// <summary>Is a local file on Drive as it is now, as far as the last sync knows? One read of that for any number of files.</summary>
    public Func<string, bool> SyncedCheck()
    {
        var known = LoadState().Files.Values.ToLookup(e => e.Name, FileNames.Comparer);
        return path =>
        {
            var name = Path.GetFileName(path);
            if (!known.Contains(name) || StampIfPresent(path) is not { } stamp) return false;
            return known[name].Any(e => stamp == (e.LocalLength, e.LocalWriteTicks));
        };
    }

    /// <summary>
    /// The recording dates fixed on Drive, by note name (without extension), as the last sync saw them; one read for many notes.
    /// Null for a note that has none, or one this version cannot read.
    /// </summary>
    public Func<string, DateTime?> RecordedDates()
    {
        var dates = new Dictionary<string, DateTime>(FileNames.Comparer);
        foreach (var e in LoadState().Files.Values.OrderBy(e => NoteIds.IsTranscript(e.Name)))   // the recording's date counts before its transcript's
            if (RecordedDate.Decode(e.Recorded) is { } date) dates.TryAdd(Path.GetFileNameWithoutExtension(e.Name), date);
        return name => dates.TryGetValue(name, out var date) ? date : null;
    }

    /// <summary>
    /// Did another device change, rename or remove this file on Drive since the last sync here? Asked right before Jotter replaces
    /// a transcript by itself (transcribing again after an outage): of two changed sides the newer one wins, so an edit that
    /// another device made a moment earlier would lose against the new transcript. One request; false for a file the sync does not know.
    /// </summary>
    public async Task<bool> ChangedOnDriveAsync(string path, CancellationToken ct = default)
    {
        var name = Path.GetFileName(path);
        var known = LoadState().Files.FirstOrDefault(e => FileNames.Same(e.Value.Name, name));
        if (known.Key == null) return false;
        var remote = (await api.ListAsync(folderId, ct)).FirstOrDefault(f => f.Id == known.Key);
        return remote == null || !remote.Name.Equals(known.Value.Name, StringComparison.Ordinal) || !remote.SameAs(known.Value.Remote);
    }

    /// <summary>A file of the note is open in another program, or cannot be read, renamed or removed.</summary>
    public const string FileProblem = "file";
    /// <summary>The note was renamed on Drive to a name another file has here.</summary>
    public const string NameProblem = "name";

    /// <summary>
    /// Why the last sync could not settle the note of this file, or null. A run starts without problems once it has the Drive
    /// listing, so a problem lasts until a sync gets the note through; without a connection nothing changes here.
    /// </summary>
    public string? ProblemOf(string path) => LoadState().Problems.GetValueOrDefault(NoteOf(path));

    static string NoteOf(string file) => Path.GetFileNameWithoutExtension(file).ToLowerInvariant();

    Dictionary<string, string> problems = new();
    void Problem(string localName, string reason)
    {
        problems[NoteOf(localName)] = reason;
        unsaved++;   // written with the state, at the latest at the end of the run
    }

    void Remember(DriveSyncEntry e, DriveFile remote, string path, (long, long)? uploaded = null)
    {
        if (uploaded == null) audioHistory?.Import(path, remote.AudioMark, remote.AudioOrigin);
        e.AudioMark = remote.AudioMark ?? "";
        if (remote.NoteId != null) e.NoteId = remote.NoteId;
        if (!string.IsNullOrEmpty(remote.Recorded)) e.Recorded = remote.Recorded;
        e.UploadingOriginal = "";
        e.Name = remote.Name; e.Remote = remote.Fingerprint;
        // An edit after the upload read the file must still look changed on the next pass.
        (e.LocalLength, e.LocalWriteTicks) = uploaded ?? Stamp(path);
    }

    /// <summary>A name coming from Drive may contain anything; only plain file names are accepted.</summary>
    static bool SafeName(string name) => name.Length > 0 && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.StartsWith('.');

    bool renamedOnDrive;
    Task<DriveFile> RenameOnDriveAsync(string id, string name, CancellationToken ct)
    {
        renamedOnDrive = true;
        return api.RenameAsync(id, name, ct);
    }

    public async Task<DriveSyncReport> SyncAsync(CancellationToken ct = default) => (await SyncWithListingAsync(ct)).Report;

    /// <summary>Also returns the listing for the following read-mark pass when this run left Drive names and membership intact.</summary>
    /// <param name="known">The folder's listing when the caller knows that it is current (<see cref="DriveListingCache"/>); else Drive is asked.</param>
    public async Task<(DriveSyncReport Report, List<DriveFile>? Listing)> SyncWithListingAsync(CancellationToken ct = default, List<DriveFile>? known = null)
    {
        Directory.CreateDirectory(localDir);
        var state = LoadState();
        unsaved = 0;
        renamedOnDrive = false;
        RemoveStaleDownloads();
        var listing = known ?? await api.ListAsync(folderId, ct);
        problems = state.Problems;
        if (problems.Count > 0) { problems.Clear(); unsaved++; }
        try
        {
            var report = await SyncAsync(state, listing, ct);
            if (state.Filling) { state.Filling = false; unsaved++; }
            return (report, renamedOnDrive || report.Uploaded + report.Trashed > 0 ? null : listing);
        }
        finally { if (unsaved > 0) SaveState(state); }
    }

    async Task<DriveSyncReport> SyncAsync(DriveSyncState state, List<DriveFile> listing, CancellationToken ct)
    {
        int down = 0, up = 0, trashed = 0, removed = 0, marked = 0, paired = 0, originals = 0, heldBack = 0;

        var listed = listing
            .Where(f => !f.IsFolder && !f.IsGoogleDoc && SafeName(f.Name) && IsSupported(f.Name)).ToList();

        // Note ids: every Drive file gets the id of its note (files from before ids existed are paired by today's names, nothing is
        // renamed), and a copy becomes a note of its own. From here on, a recording and its transcript are paired by this id. Done
        // on the whole listing, before files of the same name are sorted out below, so that those are told apart too.
        var settled = NoteIds.Settle(listed.Select(f => new NoteIds.Item(f.Id, f.Name, f.Created, f.NoteId)).ToList());
        var indexOf = settled.Count == 0 ? [] : listed.Select((f, i) => (f.Id, i)).ToDictionary(x => x.Id, x => x.i);
        foreach (var (fileId, note) in settled)
        {
            ct.ThrowIfCancellationRequested();
            await api.SetNoteIdAsync(fileId, note, ct);
            var i = indexOf[fileId];
            listed[i] = listed[i] with { NoteId = note };
            Log.Info($"Drive: {listed[i].Name} belongs to note {note}");
        }
        // Most folders have no collisions. Avoid a directory scan and per-name sorting in that case.
        var remoteNames = listed.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var remote = listed;
        if (remoteNames.Count != listed.Count)
        {
            remote = await SettleDuplicatesAsync(listed, ct);
            remoteNames = remote.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        bool learned = false;
        foreach (var r in remote)
        {
            if (!state.Files.TryGetValue(r.Id, out var entry)) continue;
            if (r.NoteId != null && entry.NoteId != r.NoteId) { entry.NoteId = r.NoteId; learned = true; }
            if (!string.IsNullOrEmpty(r.Recorded) && entry.Recorded != r.Recorded) { entry.Recorded = r.Recorded; learned = true; }
        }
        if (learned) SaveSoon(state);
        var remoteIndex = remote.Select((f, i) => (f.Id, i)).ToDictionary(x => x.Id, x => x.i);

        // Drive files that cannot be settled in this run (such as a rename to a name another local file has), and their names: neither
        // is uploaded, changed or trashed until a later run settles it. Taking the new name over anyway paired the Drive file with
        // the wrong local recording.
        var held = new HashSet<string>();
        var heldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Files that vanished from Drive (deleted there, same rule as the Android app): unchanged here since the last sync, they go
        // to the Recycle Bin here as well. Changed here, the local copy stays and is uploaded again below. An empty Drive listing looks
        // more like a read problem than "everything was deleted", and a name that still exists on Drive (another id) is no deletion.
        // A recording that has to wait keeps its transcript, so the note stays whole until both can go (recordings come first).
        void HoldRemoval(string id, string name)
        {
            held.Add(id);
            Problem(name, FileProblem);
            if (!NoteIds.IsTranscript(name)) heldNames.Add(NoteIds.TranscriptName(name));
        }
        foreach (var id in state.Files.Keys.Where(id => !remoteIndex.ContainsKey(id)).OrderBy(id => NoteIds.IsTranscript(state.Files[id].Name)).ToList())
        {
            ct.ThrowIfCancellationRequested();
            var e = state.Files[id];
            if (heldNames.Contains(e.Name)) { held.Add(id); continue; }
            var path = Path.Combine(localDir, e.Name);
            bool unchanged;
            try
            {
                // Reading a recording can take time, so the stamp is checked again afterwards.
                unchanged = remote.Count > 0 && !remoteNames.Contains(e.Name) && File.Exists(path) &&
                    !LocalChanged(e, path) && !EditedUnderSameStamp(path, e) && !LocalChanged(e, path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                HoldRemoval(id, e.Name);
                Log.Info($"Drive: {e.Name} was deleted on Drive, but cannot be read here; left for the next sync: {ex.Message}");
                continue;
            }
            if (unchanged && await StarProtectsAsync(id, e.Name, ct))
            {
                Log.Info($"Drive: {e.Name} was deleted on Drive, but it is starred; keeping it");
                unchanged = false;
            }
            if (unchanged)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    (trash ?? Trash.Current).Remove(path);
                    removed++;
                    Log.Info($"Drive: {e.Name} was deleted on Drive; moved to the Recycle Bin here");
                }
                catch (RemovalDeclinedException)
                {
                    // Not asked again on every sync: the file stays and goes up again below, like one changed here.
                    Log.Info($"Drive: {e.Name} was deleted on Drive, but the user keeps it here");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Dropping the link here would upload the file again as a new recording below.
                    HoldRemoval(id, e.Name);
                    Log.Info($"Drive: could not remove {e.Name} here, waiting for the next sync: {ex.Message}");
                    continue;
                }
            }
            else Log.Info($"Drive: {e.Name} is gone from Drive; keeping the local copy");
            state.Files.Remove(id);
            SaveSoon(state);
        }

        // Renames made here. A recording that got its title here (the new name has the same date, time and counter as the old one,
        // one file on each side) is renamed on Drive instead of being uploaded as a new file with the old one trashed: a device that
        // still holds the old name follows the rename and does not bring it back as a second note. Done before the pull, so a change
        // made on Drive meanwhile lands in the renamed file. Only the name is taken over: what the sync knew about the content on
        // both sides stays, so a change on either side is still seen below.
        var present = Directory.EnumerateFiles(localDir).Where(p => IsSupported(p) && SafeName(Path.GetFileName(p))).Select(Path.GetFileName).OfType<string>().ToList();
        var known = state.Files.Values.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? KeyOf(string n) => NoteNaming.RecordingKey(Path.GetFileNameWithoutExtension(n)) is { } k ? k + Path.GetExtension(n).ToLowerInvariant() : null;
        var fresh = present.Where(n => !known.Contains(n)).GroupBy(KeyOf).Where(g => g.Key != null).ToDictionary(g => g.Key!, g => g.ToList());
        var presentNames = present.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var vanished = state.Files.Where(kv => remoteIndex.ContainsKey(kv.Key) && !presentNames.Contains(kv.Value.Name))
            .GroupBy(kv => KeyOf(kv.Value.Name)).Where(g => g.Key != null).ToDictionary(g => g.Key!, g => g.ToList());
        // A transcript renamed here along with its recording is one of these renames itself: it is renamed on Drive below (and then
        // takes the recording's name by the note id), not moved along as a new transcript, which uploaded it again and trashed the old one.
        foreach (var (key, names) in fresh)
            if (names.Count == 1 && vanished.TryGetValue(key, out var match) && match.Count == 1) known.Add(names[0]);
        foreach (var (key, names) in fresh)
        {
            if (names.Count != 1 || !vanished.TryGetValue(key, out var old) || old.Count != 1) continue;
            ct.ThrowIfCancellationRequested();
            var (id, e) = (old[0].Key, old[0].Value);
            var index = remoteIndex[id];
            if (!remote[index].Name.Equals(e.Name, StringComparison.Ordinal))
            {
                // Renamed on Drive as well: the Drive name wins here too, so both devices end up with one note of one name.
                var drivePath = Path.Combine(localDir, remote[index].Name);
                if (File.Exists(drivePath)) continue;
                if (!MoveHere(names[0], remote[index].Name, known))
                {
                    held.Add(id);
                    heldNames.Add(names[0]);
                    if (!NoteIds.IsTranscript(names[0])) heldNames.Add(NoteIds.TranscriptName(names[0]));
                    continue;
                }
                Log.Info($"Drive: {names[0]} was renamed on Drive as well; it keeps the Drive name {remote[index].Name}");
                e.Name = remote[index].Name;
                SaveState(state);
                continue;
            }
            var renamed = await RenameOnDriveAsync(id, names[0], ct);
            Log.Info($"Drive: renamed {e.Name} to {names[0]}");
            remote[index] = remote[index] with { Name = renamed.Name };
            e.Name = names[0];   // the stamps stay: a change on either side is still seen
            SaveState(state);
        }

        // Another audio folder: what is missing in it was not deleted. Without its link the pull below brings the file. After the
        // renames above, so that a file that got its title here is still known as the same one.
        foreach (var (id, e) in FolderChanged ? state.Files.ToList() : [])
        {
            if (held.Contains(id) || File.Exists(Path.Combine(localDir, e.Name))) continue;
            state.Files.Remove(id);
            SaveSoon(state);
            Log.Info($"Drive: {e.Name} is not in the newly chosen folder; it comes from Drive again");
        }

        async Task<bool> DownloadAsync(DriveFile file, string path, (long, long)? before, DriveSyncEntry? synced = null)
        {
            // Stage next to the destination. A recording or transcript can be created or edited during the transfer.
            var tmp = Path.Combine(localDir, $".{Guid.NewGuid():N}.download");
            string? copy = null;
            try
            {
                await api.DownloadAsync(file.Id, tmp, ct);
                ct.ThrowIfCancellationRequested();
                // The local version is kept only now, so that an edit during the transfer is in the copy even when size and time stayed
                // the same. Reading and copying a recording can take time, so the stamp is checked again afterwards.
                var current = StampIfPresent(path);
                if (current == before && before.HasValue)
                {
                    if (!KeptReplaced(path, file, held, heldNames, synced, out copy)) return false;
                    ct.ThrowIfCancellationRequested();
                    current = StampIfPresent(path);
                }
                if (current != before)
                {
                    held.Add(file.Id);
                    heldNames.Add(file.Name);
                    Log.Info($"Drive: {file.Name} changed locally during download, waiting for the next sync");
                    return false;
                }
                try { File.Move(tmp, path, overwrite: before.HasValue); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Open in another program (or here, while it is played): nothing was replaced, so the copy is not needed either.
                    held.Add(file.Id);
                    heldNames.Add(file.Name);
                    Problem(file.Name, FileProblem);
                    Log.Info($"Drive: {file.Name} cannot be replaced here, waiting for the next sync: {ex.Message}");
                    try { if (copy != null) File.Delete(copy); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("Removing the unused copy failed", e); }
                    return false;
                }
                // The processor falls back to Drive's times when the file name carries no recording time.
                try { File.SetCreationTimeUtc(path, file.Created); File.SetLastWriteTimeUtc(path, file.Modified); }
                catch (Exception ex) { Log.Info("Setting file times failed: " + ex.Message); }
                Log.Info("Drive: downloaded " + file.Name);
                return true;
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Removing staged download failed", ex); }
            }
        }

        // Names of the synced files here (kept up to date below), so an untracked Drive file is checked against them in one step.
        var syncedNames = state.Files.Values.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // A watch can send a recording again after it got a title. Only compare files from the same minute,
        // and only read the audio if a titled candidate exists. Keep counters out of the key (e.g. "(2)").
        static string? MinuteOf(string n) => NoteNaming.RecordingKey(Path.GetFileNameWithoutExtension(n)) is { } k ? k[..k.LastIndexOf(' ')] : null;
        static bool Titled(string n) => NoteNaming.IsAlreadyNamed(Path.GetFileNameWithoutExtension(n));
        ILookup<string?, DriveFile>? byMinute = null;
        DriveFile? Redelivery(string name, Func<string> digest)
        {
            if (NoteIds.IsTranscript(name) || Titled(name) || MinuteOf(name) is not { } minute) return null;
            byMinute ??= remote.Where(f => !NoteIds.IsTranscript(f.Name) && Titled(f.Name)).ToLookup(f => MinuteOf(f.Name));
            if (!byMinute.Contains(minute)) return null;
            var sha = digest();
            if (sha.Length == 0) return null;
            bool Same(string? other) => sha.Equals(other, StringComparison.OrdinalIgnoreCase);
            return byMinute[minute].FirstOrDefault(f => !held.Contains(f.Id) &&
                (Same(f.Sha256) || Same(f.AudioOrigin) && f.OriginRevision != null && (f.OriginRevisionFor == null || Same(f.OriginRevisionFor))) &&
                StillHere(f, sha, state));
        }

        // Pull recordings before transcripts. Within each group, renames go first to free their old names, and files known here come
        // before new ones, so that a second copy is compared with the titled recording as it is on Drive now.
        bool AsRecorded(DriveFile f) => NoteFiles.IsAudio(f.Name) && f.AudioMark == null &&
            !(f.OriginRevisionFor is { } original && original.Equals(f.Sha256, StringComparison.OrdinalIgnoreCase));   // restored by the user
        var recordings = remote.Where(f => !NoteIds.IsTranscript(f.Name) && f.NoteId != null).ToDictionary(f => f.NoteId!);
        // The one-time look back is for earlier syncs only. The pull below adds its own downloads to state.Files.
        var previousFiles = !state.LookedForUnedited && !FolderChanged && Unedited != null ? state.Files.Keys.ToHashSet() : null;
        var pullOrder = remote.OrderBy(r => NoteIds.IsTranscript(r.Name))
            .ThenByDescending(r => state.Files.TryGetValue(r.Id, out var known) && known.Name != r.Name)
            .ThenByDescending(r => state.Files.ContainsKey(r.Id));
        foreach (var r in pullOrder)
        {
            ct.ThrowIfCancellationRequested();
            // Downloading the text now would occupy the name FollowTranscript needs on retry.
            if (NoteIds.IsTranscript(r.Name) && r.NoteId != null && recordings.TryGetValue(r.NoteId, out var audio) && held.Contains(audio.Id))
            {
                held.Add(r.Id);
                heldNames.Add(r.Name);
                continue;
            }
            var path = Path.Combine(localDir, r.Name);
            if (held.Contains(r.Id)) continue;
            if (state.Files.TryGetValue(r.Id, out var e))
            {
                if (!e.Name.Equals(r.Name, StringComparison.Ordinal))
                {
                    var old = Path.Combine(localDir, e.Name);
                    if (File.Exists(old))
                    {
                        if (File.Exists(path) && !e.Name.Equals(r.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            // Only this file waits. The other local file of that name is a note of its own: it goes up like any new
                            // file, the two notes of one name are told apart on Drive (SettleDuplicates) and the name comes free.
                            held.Add(r.Id);
                            Problem(e.Name, NameProblem);
                            Log.Info($"Drive: {e.Name} could not take the Drive name {r.Name}, another file has it; left as it is until it can");
                            continue;
                        }
                        if (!MoveHere(e.Name, r.Name, known)) { held.Add(r.Id); continue; }
                        Log.Info($"Drive: renamed {e.Name} to {r.Name}");
                    }
                    e.Name = r.Name;
                    SaveState(state);   // remember the rename even when the following download fails
                    syncedNames.Add(r.Name);
                }
                if (e.UploadingOriginal.Length > 0 && r.Sha256.Equals(e.UploadingOriginal, StringComparison.OrdinalIgnoreCase) && !r.SameAs(e.Remote))
                {
                    // The original this device put up ahead of an edit that did not follow (the upload was cut short): no new
                    // version from elsewhere. The edit here is still marked as changed and goes up below.
                    e.Remote = r.Fingerprint;
                    SaveState(state);
                    Log.Info($"Drive: resuming the upload of the edited {r.Name}");
                    continue;
                }
                if (r.SameAs(e.Remote))
                {
                    // The same audio, but another device recorded a new edit status for it (an action that left the audio as it
                    // was, such as normalizing a recording that is already at the target loudness): take the status over.
                    if ((r.AudioMark ?? "") != e.AudioMark && File.Exists(path) && !LocalChanged(e, path))
                    {
                        try { if (audioHistory?.Import(path, r.AudioMark, r.AudioOrigin) == true) { marked++; Log.Info($"Drive: new edit status for {r.Name}"); } }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            Problem(r.Name, FileProblem);
                            Log.Info($"Drive: cannot read {r.Name} for its new edit status, waiting for the next sync: {ex.Message}");
                            continue;
                        }
                        e.AudioMark = r.AudioMark ?? "";
                        SaveSoon(state);
                    }
                    continue;
                }
                var before = StampIfPresent(path);
                bool sameStamp = before == (e.LocalLength, e.LocalWriteTicks);
                if (before.HasValue && !sameStamp)
                {
                    // Changed on both sides: the newer version wins. A local winner stays marked as changed and is uploaded below.
                    if (!RemoteEditIsNewer(r, path)) { Log.Info($"Drive: {r.Name} changed on both sides; the local version is newer and wins"); continue; }
                    Log.Info($"Drive: {r.Name} changed on both sides; the Drive version is newer and wins");
                }
                if (!await DownloadAsync(r, path, before, sameStamp ? e : null)) continue;
                Remember(e, r, path); down++;
            }
            else if (!File.Exists(path) && !presentNames.Contains(NoteIds.TranscriptName(r.Name)) &&
                Redelivery(r.Name, () => r.Sha256) is { } first && first.Created <= r.Created &&
                !remote.Any(t => NoteIds.IsTranscript(t.Name) && t.NoteId == r.NoteId) && !Starred(r.Name) && Star.Decode(r.Star)?.On != true)
            {
                // Another device put it up again. It is already here under its title, so the second copy does not become a note.
                await api.TrashAsync(r.Id, ct);
                trashed++;
                Log.Info($"Drive: {r.Name} is {first.Name} a second time; moved to the Drive trash");
            }
            else if (File.Exists(path) && syncedNames.Contains(r.Name))
            {
                // The local file of that name belongs to another Drive file (its rename is held): never pair it with this one.
                held.Add(r.Id);
                Log.Info($"Drive: {r.Name} is the name of another synced file here; left for the next sync");
                continue;
            }
            else if (StampIfPresent(path) is { } existing)
            {
                bool same;
                try { same = SameContent(path, r); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // No link yet. Also hold the local name so the push cannot create a duplicate.
                    held.Add(r.Id);
                    heldNames.Add(r.Name);
                    Problem(r.Name, FileProblem);
                    Log.Info($"Drive: cannot compare {r.Name} here, waiting for the next sync: {ex.Message}");
                    continue;
                }
                if (same) { state.Files[r.Id] = new DriveSyncEntry(); Remember(state.Files[r.Id], r, path); }   // same file already here (e.g. state lost): just link it
                else if (RemoteIsNewer(r, path))
                {
                    Log.Info($"Drive: a different local file named {r.Name} exists; the Drive version is newer and wins");
                    if (!await DownloadAsync(r, path, existing)) continue;
                    var ne = new DriveSyncEntry(); Remember(ne, r, path); state.Files[r.Id] = ne; down++;
                }
                else
                {
                    // The local file is newer: link it to the Drive file and mark it as changed, so it replaces the Drive content below.
                    Log.Info($"Drive: a different local file named {r.Name} exists; the local version is newer and wins");
                    state.Files[r.Id] = new DriveSyncEntry { Name = r.Name, Remote = r.Fingerprint, LocalLength = -1, NoteId = r.NoteId ?? "" };
                }
            }
            else
            {
                if (!await DownloadAsync(r, path, null)) continue;
                var ne = new DriveSyncEntry(); Remember(ne, r, path); state.Files[r.Id] = ne; down++;
                if (!state.Filling && !FolderChanged && AsRecorded(r)) Unedited?.Invoke(path);
            }
            SaveSoon(state);
        }

        if (!state.LookedForUnedited)
        {
            if (previousFiles != null)
            {
                var since = UtcNow() - LookBack;
                foreach (var r in remote)
                    if (previousFiles.Contains(r.Id) && r.Created > since && AsRecorded(r) && !held.Contains(r.Id) && state.Files.TryGetValue(r.Id, out var there) &&
                        Path.Combine(localDir, r.Name) is var path && File.Exists(path) && !LocalChanged(there, path)) Unedited?.Invoke(path);
            }
            state.LookedForUnedited = true;
            SaveSoon(state);
        }

        // Hold the local transcript as well, including on the first sync when there is no state entry yet.
        foreach (var audio in recordings.Values.Where(a => held.Contains(a.Id)))
            heldNames.Add(NoteIds.TranscriptName(state.Files.GetValueOrDefault(audio.Id)?.Name ?? audio.Name));

        paired = await PairTranscriptsAsync(remote, state, held, ct);
        originals = await FetchOriginalsAsync(remote, state, held, ct);

        // Push, part 1: new local files and local changes.
        var tracked = state.Files.Values.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // A new local file belongs to the note of the synced file of the same name (its recording first, else its transcript).
        var noteOfName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ofRecording = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Known(string fileName, string noteId)
        {
            if (noteId.Length == 0) return;
            var key = Path.GetFileNameWithoutExtension(fileName);
            if (!NoteIds.IsTranscript(fileName)) { if (ofRecording.Add(key)) noteOfName[key] = noteId; }
            else noteOfName.TryAdd(key, noteId);
        }
        foreach (var v in state.Files.Values) Known(v.Name, v.NoteId);
        // A file renamed here in a way that is no new title (another date in the name) goes up as a new one, and the old one to the
        // trash: it is still the same recording, so the date fixed for it goes along. Told by size, time and type.
        var renamedAway = state.Files.Where(kv => kv.Value.Recorded.Length > 0 && remoteIndex.ContainsKey(kv.Key) && !File.Exists(Path.Combine(localDir, kv.Value.Name)))
            .ToLookup(kv => (kv.Value.LocalLength, kv.Value.LocalWriteTicks, Path.GetExtension(kv.Value.Name).ToLowerInvariant()), kv => kv.Value.Recorded);
        var localFiles = Directory.EnumerateFiles(localDir).Where(p => IsSupported(p) && SafeName(Path.GetFileName(p))).OrderBy(p => p).ToList();
        var withAudio = localFiles.Where(NoteFiles.IsAudio).Select(p => Path.GetFileNameWithoutExtension(p)).ToHashSet(FileNames.Comparer);
        var withText = localFiles.Where(NoteIds.IsTranscript).Select(p => Path.GetFileNameWithoutExtension(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? DateFor(string name, string path, (long Length, long Ticks) stamp)
        {
            var before = renamedAway[(stamp.Length, stamp.Ticks, Path.GetExtension(name).ToLowerInvariant())].Take(2).ToList();
            if (before.Count == 1) return before[0];
            // A transcript only holds the date when there is no recording.
            return NoteIds.IsTranscript(name) && withAudio.Contains(Path.GetFileNameWithoutExtension(name)) ? null : RecordedDate.ToFix(name, Here(File.GetLastWriteTimeUtc(path)), Here(UtcNow()));
        }
        var waiting = false;   // a new local file could not go up yet
        foreach (var path in localFiles)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (tracked.Contains(name) || heldNames.Contains(name)) continue;
            if (!Readable(path)) { waiting = true; continue; }
            var uploading = Stamp(path);
            if (!withText.Contains(Path.GetFileNameWithoutExtension(name)) && !Starred(name) &&
                Redelivery(name, () => Sha256Of(path)) is { } same && !File.Exists(Path.ChangeExtension(path, ".txt")))
            {
                if (StampIfPresent(path) != uploading) { waiting = true; continue; }
                // Handed over again by a watch or phone after it got its title: what is here already holds it.
                try
                {
                    (trash ?? Trash.Current).Remove(path);
                    removed++;
                    Log.Info($"Drive: {name} is {same.Name} a second time; removed here");
                    continue;
                }
                catch (RemovalDeclinedException) { }   // the user keeps it: it goes up like any new file
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    waiting = true;
                    Problem(name, FileProblem);
                    Log.Info($"Drive: could not remove {name} here, waiting for the next sync: {ex.Message}");
                    continue;
                }
            }
            // Waiting counts like a file that could not go up: nothing is moved to the Drive trash in its place meanwhile.
            if (HoldNew?.Invoke(name) == true) { heldBack++; waiting = true; continue; }
            var note = noteOfName.GetValueOrDefault(Path.GetFileNameWithoutExtension(name)) ?? NoteIds.New();
            var recorded = DateFor(name, path, uploading);
            var keep = OriginToKeep(path);
            DriveFile created;
            if (keep is { Local: { } original })
            {
                // Edited before its first upload: the original goes up first and is kept as a version, then the edit goes on top.
                // The file is remembered as changed here in between, so a cut-short run resumes with the edit (see UploadingOriginal).
                created = await api.CreateAsync(folderId, name, original, note, recorded, ct);
                state.Files[created.Id] = new DriveSyncEntry { Name = name, Remote = created.Fingerprint, LocalLength = -1, NoteId = created.NoteId ?? note, UploadingOriginal = keep.Value.Origin, Recorded = created.Recorded ?? "" };
                SaveState(state);
                var kept = await KeepAsync(created, keep.Value.Origin, ct);
                created = await api.UpdateContentAsync(created.Id, path, ct);
                created = created with { OriginRevision = kept, OriginRevisionFor = kept != null ? keep.Value.Origin : null };
            }
            else
            {
                created = await api.CreateAsync(folderId, name, path, note, recorded, ct);
                if (keep != null && await KeepAsync(created, keep.Value.Origin, ct) is { } kept) created = created with { OriginRevision = kept, OriginRevisionFor = keep.Value.Origin };
            }
            var ne = new DriveSyncEntry(); Remember(ne, created, path, uploading); ne.NoteId = created.NoteId ?? note; state.Files[created.Id] = ne; up++;
            Known(name, ne.NoteId);
            Log.Info("Drive: uploaded " + name);
            SaveSoon(state);
        }
        foreach (var (id, e) in state.Files.ToList())
        {
            ct.ThrowIfCancellationRequested();
            if (held.Contains(id)) continue;
            var path = Path.Combine(localDir, e.Name);
            if (StampIfPresent(path) is not { } uploading || uploading == (e.LocalLength, e.LocalWriteTicks) || !Readable(path)) continue;
            var keep = OriginToKeep(path);
            var current = remoteIndex.TryGetValue(id, out var position) ? remote[position] : null;
            // A kept version only counts for the original it holds: another recording put under this name has another original.
            string? kept = keep != null && current?.OriginRevisionFor is { } kf && kf.Equals(keep.Value.Origin, StringComparison.OrdinalIgnoreCase) ? current.OriginRevision : null;
            if (keep != null && kept == null)
            {
                // Before the edit replaces the Drive content: keep the original there as a version. It is either what Drive has
                // right now, or the copy here, uploaded first (remembered, so a cut-short run resumes with the edit).
                if (current != null && current.Sha256.Equals(keep.Value.Origin, StringComparison.OrdinalIgnoreCase)) kept = await KeepAsync(current, keep.Value.Origin, ct);
                else if (keep.Value.Local is { } original)
                {
                    e.UploadingOriginal = keep.Value.Origin;
                    SaveState(state);
                    var up0 = await api.UpdateContentAsync(id, original, ct);
                    e.Remote = up0.Fingerprint;
                    SaveState(state);
                    kept = await KeepAsync(up0, keep.Value.Origin, ct);
                }
            }
            var updated = await api.UpdateContentAsync(id, path, ct);
            if (keep != null && kept == null) await KeepAsync(updated, keep.Value.Origin, ct);   // only states were recorded: the audio is the original
            Remember(e, updated, path, uploading); up++;
            Log.Info("Drive: updated " + e.Name);
            SaveState(state);
        }

        // Push, part 2: files removed (or renamed) locally go to the Drive trash. Done last so that nothing is trashed before its replacement is uploaded.
        // A new file that still waits may be such a replacement, so the removals wait with it.
        // A folder without a single recording or transcript is far more likely emptied, moved or not readable right now than
        // "everything was deleted": then nothing goes to the trash (the same rule as on Android), or every other device
        // would remove its copies too.
        var emptied = !Directory.EnumerateFiles(localDir).Any(p => IsSupported(p) && SafeName(Path.GetFileName(p)));
        if (emptied && state.Files.Count > 0) Log.Info("Drive: the audio folder is empty; nothing is moved to the Drive trash");
        foreach (var (id, e) in waiting || emptied ? [] : state.Files.ToList())
        {
            ct.ThrowIfCancellationRequested();
            if (held.Contains(id) || File.Exists(Path.Combine(localDir, e.Name))) continue;
            // Whether the note was starred when it was deleted here: other devices ask the trashed file (see StarProtectsAsync).
            if (stars?.Get(Path.GetFileNameWithoutExtension(e.Name)) is { } star && remoteIndex.TryGetValue(id, out var at) &&
                Star.Decide(star, Star.Decode(remote[at].Star)) == Star.Step.Push)
                await api.SetStarAsync(id, star.Encode(), ct);
            await api.TrashAsync(id, ct);
            state.Files.Remove(id); trashed++;
            Log.Info("Drive: moved to the Drive trash: " + e.Name);
            SaveSoon(state);
        }

        await FixDatesAsync(remote, state, ct);

        Log.Info($"Drive sync: {down} downloaded, {up} uploaded, {trashed} moved to trash, {removed} removed here");
        return new DriveSyncReport(down, up, trashed, removed, marked, paired, originals) { Held = heldBack };
    }

    /// <summary>
    /// Fixes the recording date of notes that went up before it was kept on Drive, a few per sync (see <see cref="RecordedDate.PerSync"/>).
    /// The first value counts: a date Drive has is never written over, also not one that cannot be read here, and Drive is asked
    /// again right before writing because another device may have been faster. What this run uploaded has its date already.
    /// </summary>
    async Task FixDatesAsync(List<DriveFile> remote, DriveSyncState state, CancellationToken ct)
    {
        var withRecording = remote.Where(f => !NoteIds.IsTranscript(f.Name)).Select(f => f.NoteId).ToHashSet();
        var left = RecordedDate.PerSync;
        foreach (var r in remote)
        {
            if (r.Recorded != null || !state.Files.TryGetValue(r.Id, out var e)) continue;
            if (NoteIds.IsTranscript(r.Name) && withRecording.Contains(r.NoteId)) continue;
            var value = e.Recorded.Length > 0 ? e.Recorded : RecordedDate.ToFix(r.Name, r.Edited is { } changed ? Here(changed) : null, Here(r.Created));
            if (value == null) continue;
            if (left-- == 0) return;
            ct.ThrowIfCancellationRequested();
            try
            {
                var there = await api.GetPropertyAsync(r.Id, RecordedDate.Property, ct);
                if (there == null) await api.SetPropertyAsync(r.Id, RecordedDate.Property, value, ct);
                e.Recorded = there ?? value;
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException)
            {
                Log.Info($"Drive: the recording date of {r.Name} could not be kept, trying again next time: {ex.Message}");
                return;
            }
            SaveSoon(state);
        }
    }

    /// <summary>
    /// The oldest recording keeps the name. Its transcript gets priority even if another note was transcribed first.
    /// Equal content is only redundant for a standalone file. Two notes can have identical text or audio.
    /// </summary>
    async Task<List<DriveFile>> SettleDuplicatesAsync(List<DriveFile> listed, CancellationToken ct)
    {
        var taken = new HashSet<string>(listed.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var p in Directory.EnumerateFiles(localDir)) taken.Add(Path.GetFileName(p));
        var result = new List<DriveFile>();
        var paired = listed.GroupBy(f => f.NoteId).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var audioByNote = new Dictionary<string, DriveFile>();
        foreach (var g in listed.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).OrderBy(g => NoteIds.IsTranscript(g.Key)).ToList())
        {
            var text = NoteIds.IsTranscript(g.Key);
            var ordered = g.OrderByDescending(f => text && f.NoteId != null && audioByNote.TryGetValue(f.NoteId, out var recording)
                    && NoteIds.TranscriptName(recording.Name).Equals(g.Key, StringComparison.OrdinalIgnoreCase))
                .ThenBy(f => f.Created).ThenBy(f => f.Id, StringComparer.Ordinal).ToList();
            result.Add(ordered[0]);
            if (!text && ordered[0].NoteId is { } firstId) audioByNote[firstId] = ordered[0];
            foreach (var other in ordered.Skip(1))
            {
                if (!paired.Contains(other.NoteId) && other.Md5.Length > 0 && other.Md5.Equals(ordered[0].Md5, StringComparison.OrdinalIgnoreCase)) continue;
                var audio = other.NoteId == null ? null : audioByNote.GetValueOrDefault(other.NoteId);
                var target = audio != null && !taken.Contains(NoteIds.TranscriptName(audio.Name)) ? NoteIds.TranscriptName(audio.Name) : NoteIds.FreeName(other.Name, taken);
                ct.ThrowIfCancellationRequested();
                await RenameOnDriveAsync(other.Id, target, ct);
                taken.Add(target);
                var renamed = other with { Name = target };
                result.Add(renamed);
                if (!text && other.NoteId != null) audioByNote[other.NoteId] = renamed;
                Log.Info($"Drive: another note was also named {other.Name}; it is now {target}");
            }
        }
        return result;
    }

    /// <summary>
    /// The titled file may have been replaced here and be about to overwrite the copy on Drive. Before removing a redelivery
    /// (its digest is <paramref name="sha256"/>), read the local file: it holds the listed content, whatever its size and time
    /// say, or it is an edit of exactly that recording whose upload keeps the original on Drive as a version.
    /// </summary>
    bool StillHere(DriveFile file, string sha256, DriveSyncState state)
    {
        if (file.Sha256.Length == 0 || !state.Files.TryGetValue(file.Id, out var e) || !FileNames.Same(e.Name, file.Name)) return false;
        var path = Path.Combine(localDir, e.Name);
        try
        {
            if (StampIfPresent(path) is not { } before) return false;
            bool Same(string? a, string? b) => a != null && a.Equals(b, StringComparison.OrdinalIgnoreCase);
            var holds = Same(file.Sha256, Sha256Of(path)) ||
                Same(OriginToKeep(path)?.Origin, sha256) &&
                (file.OriginRevision != null && Same(file.OriginRevisionFor, sha256) || file.HeadRevision.Length > 0 && Same(file.Sha256, sha256));
            return holds && StampIfPresent(path) == before;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    /// <summary>The digest of the untouched original of an edited recording, and where it is here (null when not on this computer).</summary>
    (string Origin, string? Local)? OriginToKeep(string path)
    {
        if (audioHistory == null || backup == null || NoteIds.IsTranscript(path)) return null;
        if (audioHistory.ExportMark(path) is not { Origin: { } origin }) return null;
        return (origin, audioHistory.Read(path)?.Original);
    }

    /// <summary>Keeps the Drive version of <paramref name="file"/> when it is the original; returns its id, or null.</summary>
    async Task<string?> KeepAsync(DriveFile file, string origin, CancellationToken ct)
    {
        if (file.HeadRevision.Length == 0 || !file.Sha256.Equals(origin, StringComparison.OrdinalIgnoreCase)) return null;
        await api.KeepOriginalAsync(file.Id, file.HeadRevision, origin, ct);
        Log.Info($"Drive: kept the original of {file.Name} as a version on Drive");
        return file.HeadRevision;
    }

    /// <summary>
    /// A recording edited on another device: its untouched original, kept on Drive as a version, is fetched into the backup folder
    /// once (when it is not here yet), so Restore works here too. Only with backups on, and only what matches the original's digest.
    /// </summary>
    async Task<int> FetchOriginalsAsync(List<DriveFile> remote, DriveSyncState state, HashSet<string> held, CancellationToken ct)
    {
        if (audioHistory == null || backup == null) return 0;
        var count = 0;
        foreach (var r in remote)
        {
            if (r.OriginRevision is not { } rev || r.AudioOrigin is not { } origin || r.AudioMark == null || held.Contains(r.Id)) continue;
            if (r.OriginRevisionFor is { } kf && !kf.Equals(origin, StringComparison.OrdinalIgnoreCase)) continue;   // kept for an earlier original
            if (!state.Files.TryGetValue(r.Id, out var e) || e.OriginFetched == rev || !e.Name.Equals(r.Name, StringComparison.Ordinal)) continue;
            var path = Path.Combine(localDir, r.Name);
            if (!File.Exists(path) || !Loudness.CanNormalize(path)) continue;
            ct.ThrowIfCancellationRequested();
            if (!audioHistory.HasOriginal(origin, path))
            {
                var target = backup.FreePath(r.Name);
                var tmp = target + ".download";
                try
                {
                    await api.DownloadRevisionAsync(r.Id, rev, tmp, ct);
                    File.Move(tmp, target);
                    if (audioHistory.AdoptOriginal(target, origin)) { count++; Log.Info($"Drive: fetched the original of {r.Name} into the backup folder"); }
                    else { File.Delete(target); Log.Info($"Drive: the kept original of {r.Name} is not the one it was made from; not used"); }
                }
                catch (IOException ex) { Log.Info($"Drive: fetching the original of {r.Name} failed, trying again next time: {ex.Message}"); continue; }
                catch (HttpRequestException ex) { Log.Info($"Drive: fetching the original of {r.Name} failed, trying again next time: {ex.Message}"); continue; }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }
            e.OriginFetched = rev;
            SaveSoon(state);
        }
        return count;
    }

    /// <summary>
    /// A transcript whose recording (same note id) has another name takes the recording's name, here and on Drive: however the two
    /// came apart (renamed on different devices, one of them offline, a rename only one of them got), the note ends up as one again.
    /// Only for notes that are settled here (both files synced under their Drive names, nothing held) and when the name is free.
    /// </summary>
    async Task<int> PairTranscriptsAsync(List<DriveFile> remote, DriveSyncState state, HashSet<string> held, CancellationToken ct)
    {
        var count = 0;
        foreach (var g in remote.Where(f => f.NoteId != null).GroupBy(f => f.NoteId).ToList())
        {
            var audio = g.Where(f => !NoteIds.IsTranscript(f.Name)).ToList();
            var text = g.Where(f => NoteIds.IsTranscript(f.Name)).ToList();
            if (audio.Count != 1 || text.Count != 1) continue;
            var (a, t) = (audio[0], text[0]);
            var target = NoteIds.TranscriptName(a.Name);
            if (t.Name.Equals(target, StringComparison.Ordinal) || held.Contains(a.Id) || held.Contains(t.Id)) continue;
            if (!state.Files.TryGetValue(a.Id, out var ea) || !state.Files.TryGetValue(t.Id, out var et)) continue;
            if (!ea.Name.Equals(a.Name, StringComparison.Ordinal) || !et.Name.Equals(t.Name, StringComparison.Ordinal)) continue;
            var from = Path.Combine(localDir, t.Name);
            var to = Path.Combine(localDir, target);
            if (!File.Exists(from) || !File.Exists(Path.Combine(localDir, a.Name))) continue;
            var caseOnly = t.Name.Equals(target, StringComparison.OrdinalIgnoreCase);
            if (!caseOnly && (File.Exists(to) || remote.Any(f => f.Name.Equals(target, StringComparison.OrdinalIgnoreCase))
                              || state.Files.Values.Any(v => v.Name.Equals(target, StringComparison.OrdinalIgnoreCase))))
            {
                Log.Info($"Drive: {t.Name} belongs to {a.Name}, but {target} is taken; left as it is");
                continue;
            }
            ct.ThrowIfCancellationRequested();
            await RenameOnDriveAsync(t.Id, target, ct);   // Drive first: if the local move fails, the next run moves it like any Drive rename
            var i = remote.FindIndex(f => f.Id == t.Id);
            remote[i] = remote[i] with { Name = target };
            try { File.Move(from, to); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Problem(t.Name, FileProblem);
                Log.Info($"Drive: could not rename {t.Name} to {target} here, waiting for the next sync: {ex.Message}");
                continue;
            }
            stars?.Move(Path.GetFileNameWithoutExtension(t.Name), Path.GetFileNameWithoutExtension(target));
            et.Name = target;   // the stamps stay: a rename changes neither size nor time
            SaveState(state);
            count++;
            Log.Info($"Drive: renamed {t.Name} to {target}, the name of its recording");
        }
        return count;
    }

    /// <summary>
    /// Gives a local file the name Drive has, its transcript along with it (see <see cref="FollowTranscript"/>). False when one of them
    /// is open somewhere: then both keep the old name, so the note stays together, and the next sync tries again.
    /// </summary>
    bool MoveHere(string from, string to, HashSet<string> known)
    {
        var (source, destination) = (Path.Combine(localDir, from), Path.Combine(localDir, to));
        var moved = false;
        try
        {
            File.Move(source, destination);
            moved = true;
            FollowTranscript(from, to, known);
            stars?.Move(Path.GetFileNameWithoutExtension(from), Path.GetFileNameWithoutExtension(to));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Info($"Drive: could not rename {from} to {to} here, waiting for the next sync: {ex.Message}");
            Problem(from, FileProblem);
            if (!moved) return false;
            try { File.Move(destination, source); return false; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Drive: {to} keeps its new name, its transcript the old one", e);
                return true;
            }
        }
    }

    /// <summary>False when another program has the file open for itself: then only this file waits, instead of its upload stopping the whole run.</summary>
    bool Readable(string path)
    {
        try { using var stream = File.OpenRead(path); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem(path, FileProblem);
            Log.Info($"Drive: cannot read {Path.GetFileName(path)} here, waiting for the next sync: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// When a recording took the name Drive gave it, its transcript (still under the name given here, and not yet on Drive) goes
    /// along, so the note stays one note. If Drive has a transcript of that name too, the newer of the two wins as usual.
    /// </summary>
    void FollowTranscript(string from, string to, HashSet<string> known)
    {
        if (Path.GetExtension(from).Equals(".txt", StringComparison.OrdinalIgnoreCase)) return;
        var transcript = Path.ChangeExtension(from, ".txt");
        var target = Path.ChangeExtension(to, ".txt");
        var source = Path.Combine(localDir, transcript);
        var destination = Path.Combine(localDir, target);
        if (known.Contains(transcript) || !File.Exists(source) || File.Exists(destination)) return;
        File.Move(source, destination);
        Log.Info($"Drive: renamed {transcript} to {target} along with its recording");
    }

    /// <summary>Same size is not enough: two transcripts that differ only in a digit have it too. Drive's MD5 decides when it has one.</summary>
    static bool SameContent(string path, DriveFile r)
    {
        if (new FileInfo(path).Length != r.Size) return false;
        if (r.Md5.Length == 0) return true;
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream)).Equals(r.Md5, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Before overwriting or removing a file that looks unchanged, check the last synced content when Drive supplied a digest.
    /// </summary>
    static bool EditedUnderSameStamp(string path, DriveSyncEntry e)
    {
        var md5 = e.Remote.Split('|')[0];
        if (md5.Length == 0) return false;
        using var stream = File.OpenRead(path);
        return !Convert.ToHexString(System.Security.Cryptography.MD5.HashData(stream)).Equals(md5, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the Drive version was modified after the local file.</summary>
    static bool RemoteIsNewer(DriveFile r, string path) => r.Modified > File.GetLastWriteTimeUtc(path);

    /// <summary>
    /// For a file that was changed here and on Drive since the last sync: the later edit wins, not the later upload. The Drive side counts with the time
    /// its content was changed on the uploading device when that is recorded (<see cref="DriveFile.Edited"/>), so a device that was offline longer does not
    /// win with the older text, and a mark set on Drive afterwards does not make old content look new. The same time (or no clear order) keeps the local one.
    /// Only for linked files: the time of an unlinked local file may be the stamp of a download, which is Drive's upload time.
    /// </summary>
    static bool RemoteEditIsNewer(DriveFile r, string path) => (r.Edited ?? r.Modified) > File.GetLastWriteTimeUtc(path);

    /// <summary>
    /// The older local version that loses is kept in ".replaced" (ignored by the sync), never just thrown away. When that copy cannot
    /// be made, only this file waits (left as it is here, not uploaded, not overwritten) and the rest of the sync goes on; the next
    /// sync tries again. With <paramref name="synced"/> (size and time are those of the last sync) a copy is only made when the content
    /// differs from what was synced then. <paramref name="copy"/> is where it went, null when none was needed.
    /// </summary>
    bool KeptReplaced(string path, DriveFile r, HashSet<string> held, HashSet<string> heldNames, DriveSyncEntry? synced, out string? copy)
    {
        copy = null;
        try
        {
            if (synced != null)
            {
                if (!EditedUnderSameStamp(path, synced)) return true;
                Log.Info($"Drive: {r.Name} was changed here although its size and time are the same; the local version is kept in {ReplacedFolder}");
            }
            copy = new OriginalBackup(Path.Combine(localDir, ReplacedFolder)).Backup(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            held.Add(r.Id); heldNames.Add(r.Name);
            Problem(r.Name, FileProblem);
            Log.Error($"Drive: the local {r.Name} could not be kept before the newer Drive version replaces it; left as it is until the next sync", ex);
            return false;
        }
    }

    /// <summary>
    /// Staged downloads (".&lt;id&gt;.download") left behind when the app was closed or crashed in the middle of one. Only old ones go,
    /// so a download that another running instance has under way is never touched.
    /// </summary>
    void RemoveStaleDownloads()
    {
        try
        {
            foreach (var p in Directory.EnumerateFiles(localDir, ".*.download", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(p) < StaleDownload) continue;
                    File.Delete(p);
                    Log.Info("Drive: removed a download left from an earlier run: " + Path.GetFileName(p));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("Removing an old staged download failed: " + ex.Message); }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Info("Looking for old staged downloads failed: " + ex.Message); }
    }

    static readonly TimeSpan StaleDownload = TimeSpan.FromHours(1);

    /// <summary>Where local versions that lost against a newer one from Drive are kept (inside the audio folder, ignored by the sync).</summary>
    public const string ReplacedFolder = ".replaced";
}
