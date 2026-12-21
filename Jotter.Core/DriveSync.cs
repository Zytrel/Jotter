using System.Text.Json;

namespace Jotter.Core;

/// <param name="Marked">Recordings whose edit status changed on Drive while their audio stayed the same.</param>
public record DriveSyncReport(int Downloaded, int Uploaded, int Trashed, int Skipped, int RemovedLocally = 0, int Marked = 0)
{
    public bool Changed => Downloaded + Uploaded + Trashed + RemovedLocally > 0;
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
}

public class DriveSyncState
{
    public string FolderId { get; set; } = "";
    public Dictionary<string, DriveSyncEntry> Files { get; set; } = new();
}

/// <summary>
/// Two-way mirror between a Drive folder and a local working folder. Jotter itself only ever works on the local folder; this
/// brings new recordings down before a run, and uploads results (renamed and normalized audio, transcripts) and removals after.
/// Nothing is ever deleted for good: removals go to the Drive trash here, and a file deleted on Drive goes to the Recycle Bin here (when unchanged since the last sync; otherwise it stays and is uploaded again).
/// </summary>
public class DriveSync(IDriveApi api, string folderId, string localDir, string? stateDir = null, AudioEditHistory? audioHistory = null)
{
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
        return new DriveSyncState { FolderId = folderId };
    }

    void SaveState(DriveSyncState s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        AtomicFile.WriteAllText(StatePath, JsonSerializer.Serialize(s));
    }

    static (long, long) Stamp(string path) { var f = new FileInfo(path); return (f.Length, f.LastWriteTimeUtc.Ticks); }
    static bool LocalChanged(DriveSyncEntry e, string path) { var (l, t) = Stamp(path); return l != e.LocalLength || t != e.LocalWriteTicks; }

    void Remember(DriveSyncEntry e, DriveFile remote, string path)
    {
        audioHistory?.Import(path, remote.AudioMark, remote.AudioOrigin);
        e.AudioMark = remote.AudioMark ?? "";
        e.Name = remote.Name; e.Remote = remote.Fingerprint;
        (e.LocalLength, e.LocalWriteTicks) = Stamp(path);
    }

    /// <summary>A name coming from Drive may contain anything; only plain file names are accepted.</summary>
    static bool SafeName(string name) => name.Length > 0 && name == Path.GetFileName(name) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.StartsWith('.');

    public async Task<DriveSyncReport> SyncAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(localDir);
        var state = LoadState();
        int down = 0, up = 0, trashed = 0, skipped = 0, removed = 0, marked = 0;

        var remote = (await api.ListAsync(folderId, ct))
            .Where(f => !f.IsFolder && !f.IsGoogleDoc && SafeName(f.Name) && IsSupported(f.Name))
            .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderBy(f => f.Created).First()).ToList();   // Drive allows duplicate names; the oldest wins
        var remoteIds = remote.Select(f => f.Id).ToHashSet();

        // Files that vanished from Drive (deleted there, same rule as the Android app): unchanged here since the last sync, they go
        // to the Recycle Bin here as well. Changed here, the local copy stays and is uploaded again below. An empty Drive listing looks
        // more like a read problem than "everything was deleted", and a name that still exists on Drive (another id) is no deletion.
        var remoteNames = remote.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var id in state.Files.Keys.Where(id => !remoteIds.Contains(id)).ToList())
        {
            var e = state.Files[id];
            var path = Path.Combine(localDir, e.Name);
            if (remote.Count > 0 && !remoteNames.Contains(e.Name) && File.Exists(path) && !LocalChanged(e, path))
            {
                try { Trash.Remove(path); removed++; Log.Info($"Drive: {e.Name} was deleted on Drive; moved to the Recycle Bin here"); }
                catch (Exception ex) { Log.Info($"Drive: {e.Name} was deleted on Drive, but removing it here failed: {ex.Message}"); }
            }
            else Log.Info($"Drive: {e.Name} is gone from Drive; keeping the local copy");
            state.Files.Remove(id);
            SaveState(state);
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
        var vanished = state.Files.Where(kv => remoteIds.Contains(kv.Key) && !present.Contains(kv.Value.Name, StringComparer.OrdinalIgnoreCase))
            .GroupBy(kv => KeyOf(kv.Value.Name)).Where(g => g.Key != null).ToDictionary(g => g.Key!, g => g.ToList());
        foreach (var (key, names) in fresh)
        {
            if (names.Count != 1 || !vanished.TryGetValue(key, out var old) || old.Count != 1) continue;
            ct.ThrowIfCancellationRequested();
            var (id, e) = (old[0].Key, old[0].Value);
            var index = remote.FindIndex(f => f.Id == id);
            if (index < 0) continue;
            if (!remote[index].Name.Equals(e.Name, StringComparison.Ordinal))
            {
                // Renamed on Drive as well: the Drive name wins here too, so both devices end up with one note of one name.
                var drivePath = Path.Combine(localDir, remote[index].Name);
                if (File.Exists(drivePath)) continue;
                File.Move(Path.Combine(localDir, names[0]), drivePath);
                FollowTranscript(names[0], remote[index].Name, known);
                Log.Info($"Drive: {names[0]} was renamed on Drive as well; it keeps the Drive name {remote[index].Name}");
                e.Name = remote[index].Name;
                SaveState(state);
                continue;
            }
            var renamed = await api.RenameAsync(id, names[0], ct);
            Log.Info($"Drive: renamed {e.Name} to {names[0]}");
            remote[index] = remote[index] with { Name = renamed.Name };
            e.Name = names[0];   // the stamps stay: a change on either side is still seen
            SaveState(state);
        }

        // Drive files whose rename could not be applied here (the new name is taken by another local file), and that name: neither is
        // uploaded, changed or trashed until it can be settled. Taking the new name over anyway paired the Drive file with the
        // wrong local recording.
        var held = new HashSet<string>();
        var heldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Pull: new or changed files from Drive.
        foreach (var r in remote)
        {
            ct.ThrowIfCancellationRequested();
            var path = Path.Combine(localDir, r.Name);
            if (state.Files.TryGetValue(r.Id, out var e))
            {
                if (!e.Name.Equals(r.Name, StringComparison.Ordinal))
                {
                    var old = Path.Combine(localDir, e.Name);
                    if (File.Exists(old))
                    {
                        if (File.Exists(path) && !e.Name.Equals(r.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            held.Add(r.Id); heldNames.Add(r.Name);
                            Log.Info($"Drive: {e.Name} could not take the Drive name {r.Name}, another file has it; left as it is until it can");
                            continue;
                        }
                        File.Move(old, path);
                        Log.Info($"Drive: renamed {e.Name} to {r.Name}");
                        FollowTranscript(e.Name, r.Name, known);
                    }
                    e.Name = r.Name;
                }
                if (r.SameAs(e.Remote))
                {
                    // The same audio, but another device recorded a new edit status for it (an action that left the audio as it
                    // was, such as normalizing a recording that is already at the target loudness): take the status over.
                    if ((r.AudioMark ?? "") != e.AudioMark && File.Exists(path) && !LocalChanged(e, path))
                    {
                        if (audioHistory?.Import(path, r.AudioMark, r.AudioOrigin) == true) { marked++; Log.Info($"Drive: new edit status for {r.Name}"); }
                        e.AudioMark = r.AudioMark ?? "";
                        SaveState(state);
                    }
                    continue;
                }
                if (File.Exists(path) && LocalChanged(e, path))
                {
                    // Changed on both sides: the newer version wins. A local winner stays marked as changed and is uploaded below.
                    if (!RemoteIsNewer(r, path)) { Log.Info($"Drive: {r.Name} changed on both sides; the local version is newer and wins"); continue; }
                    Log.Info($"Drive: {r.Name} changed on both sides; the Drive version is newer and wins");
                    KeepReplaced(path);
                }
                await DownloadAsync(r, path, ct);
                Remember(e, r, path); down++;
            }
            else if (File.Exists(path))
            {
                if (SameContent(path, r)) { state.Files[r.Id] = new DriveSyncEntry(); Remember(state.Files[r.Id], r, path); }   // same file already here (e.g. state lost): just link it
                else if (RemoteIsNewer(r, path))
                {
                    Log.Info($"Drive: a different local file named {r.Name} exists; the Drive version is newer and wins");
                    KeepReplaced(path);
                    await DownloadAsync(r, path, ct);
                    var ne = new DriveSyncEntry(); Remember(ne, r, path); state.Files[r.Id] = ne; down++;
                }
                else
                {
                    // The local file is newer: link it to the Drive file and mark it as changed, so it replaces the Drive content below.
                    Log.Info($"Drive: a different local file named {r.Name} exists; the local version is newer and wins");
                    state.Files[r.Id] = new DriveSyncEntry { Name = r.Name, Remote = r.Fingerprint, LocalLength = -1 };
                }
            }
            else
            {
                await DownloadAsync(r, path, ct);
                var ne = new DriveSyncEntry(); Remember(ne, r, path); state.Files[r.Id] = ne; down++;
            }
            SaveState(state);
        }

        // Push, part 1: new local files and local changes.
        var tracked = state.Files.Values.Select(v => v.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(localDir).Where(p => IsSupported(p) && SafeName(Path.GetFileName(p))).OrderBy(p => p).ToList())
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (tracked.Contains(name) || heldNames.Contains(name)) continue;
            var created = await api.CreateAsync(folderId, name, path, ct);
            var ne = new DriveSyncEntry(); Remember(ne, created, path); state.Files[created.Id] = ne; up++;
            Log.Info("Drive: uploaded " + name);
            SaveState(state);
        }
        foreach (var (id, e) in state.Files.ToList())
        {
            ct.ThrowIfCancellationRequested();
            if (held.Contains(id)) continue;
            var path = Path.Combine(localDir, e.Name);
            if (!File.Exists(path) || !LocalChanged(e, path)) continue;
            var updated = await api.UpdateContentAsync(id, path, ct);
            Remember(e, updated, path); up++;
            Log.Info("Drive: updated " + e.Name);
            SaveState(state);
        }

        // Push, part 2: files removed (or renamed) locally go to the Drive trash. Done last so that nothing is trashed before its replacement is uploaded.
        foreach (var (id, e) in state.Files.ToList())
        {
            ct.ThrowIfCancellationRequested();
            if (held.Contains(id) || File.Exists(Path.Combine(localDir, e.Name))) continue;
            await api.TrashAsync(id, ct);
            state.Files.Remove(id); trashed++;
            Log.Info("Drive: moved to the Drive trash: " + e.Name);
            SaveState(state);
        }

        SaveState(state);
        Log.Info($"Drive sync: {down} downloaded, {up} uploaded, {trashed} moved to trash, {removed} removed here, {skipped} skipped");
        return new DriveSyncReport(down, up, trashed, skipped, removed, marked);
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

    /// <summary>True when the Drive version was modified after the local file.</summary>
    static bool RemoteIsNewer(DriveFile r, string path) => r.Modified > File.GetLastWriteTimeUtc(path);

    /// <summary>The older local version that loses is kept in ".replaced" (ignored by the sync), never just thrown away.</summary>
    void KeepReplaced(string path)
    {
        try
        {
            var dir = Path.Combine(localDir, ".replaced");
            Directory.CreateDirectory(dir);
            File.Copy(path, Path.Combine(dir, Path.GetFileName(path)), overwrite: true);
        }
        catch (Exception ex) { Log.Info("Keeping the replaced local file failed: " + ex.Message); }
    }

    async Task DownloadAsync(DriveFile r, string path, CancellationToken ct)
    {
        await api.DownloadAsync(r.Id, path, ct);
        // Keep Drive's times: the processor falls back to them when the file name carries no recording time.
        try { File.SetCreationTimeUtc(path, r.Created); File.SetLastWriteTimeUtc(path, r.Modified); } catch (Exception ex) { Log.Info("Setting file times failed: " + ex.Message); }
        Log.Info("Drive: downloaded " + r.Name);
    }
}
