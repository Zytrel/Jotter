using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jotter.Core;
using static SharedCases;

/// <summary>
/// The Drive sync scenarios of testdata/shared/drive-sync.json, played against <see cref="DriveSync"/> with a Drive in memory and
/// real folders (the Android tests play the same scenarios against the Kotlin sync). See testdata/shared/README.md.
/// </summary>
public class SharedDriveSyncTests
{
    public static TheoryData<string, int, string> Scenarios => Of("drive-sync.json", "scenarios");

    /// <summary>The scenario clock: whole seconds after this moment. Every step, and every change the sync makes on Drive, is one tick later.</summary>
    static readonly DateTime Epoch = new(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);

    sealed class Clock { public long Now = 100; public DateTime Tick() => Epoch.AddSeconds(++Now); }

    /// <summary>The Drive folder, the same fake as SharedDrive in SharedDriveSyncTest.kt.</summary>
    sealed class SharedDrive(Clock clock) : IDriveApi
    {
        public sealed class Item { public required DriveFile Meta; public required string Data; public bool Trashed; }
        public readonly List<Item> Items = [];
        public readonly Dictionary<(string, string), string> Revisions = new();
        int next, revs;
        /// <summary>Steps played once, at the next download or after the next upload (another device acting meanwhile).</summary>
        public JsonArray? DuringDownload, AfterUpload;
        public Action<JsonArray>? Run;
        public int FailUpdateAt, Updates;
        /// <summary>The next new file arrives, but its answer is lost: it is passed here and the upload fails.</summary>
        public Action<Item>? LoseAnswer;

        public Item Get(string id) => Items.Single(i => i.Meta.Id == id && !i.Trashed);

        DriveFile Content(DriveFile f, string data)
        {
            var bytes = Encoding.UTF8.GetBytes(data);
            var rev = "r" + ++revs;
            Revisions[(f.Id, rev)] = data;
            return f with
            {
                Size = bytes.Length, Md5 = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant(),
                Sha256 = Convert.ToHexString(SHA256.HashData(bytes)), HeadRevision = rev,
            };
        }

        public Item Put(string name, string data, string? noteId, long? created = null)
        {
            var t = clock.Tick();
            var made = created is { } c ? Epoch.AddSeconds(c) : t;
            var item = new Item { Meta = Content(new DriveFile("f" + ++next, name, DriveClient.MimeFor(name), 0, "", made, t) { NoteId = noteId }, data), Data = data };
            Items.Add(item);
            return item;
        }

        public void Change(Item item, string? name, string? data)
        {
            var meta = item.Meta with { Name = name ?? item.Meta.Name, Modified = clock.Tick() };
            if (data != null) { meta = Content(meta, data) with { Edited = null }; item.Data = data; }   // changed from outside: no edit time is recorded
            item.Meta = meta;
        }

        /// <summary>An upload by the sync records when the file was changed on the device, like <see cref="DriveClient"/>.</summary>
        static void Uploaded(Item item, string localPath) => item.Meta = item.Meta with
        {
            Edited = DriveFile.ParseEdited(DriveFile.EditedValue(File.GetLastWriteTimeUtc(localPath), new FileInfo(localPath).Length), item.Meta.Size, item.Meta.Modified),
        };

        void Once(ref JsonArray? steps) { var s = steps; steps = null; if (s != null) Run!(s); }

        public Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default) =>
            Task.FromResult(Items.Where(i => !i.Trashed).Select(i => i.Meta).ToList());
        public Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default)
        {
            var data = Get(fileId).Data;
            Once(ref DuringDownload);
            File.WriteAllText(destPath, data);
            return Task.CompletedTask;
        }
        public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, string? recorded = null, CancellationToken ct = default)
        {
            var item = Put(name, File.ReadAllText(localPath), noteId);
            item.Meta = item.Meta with { Recorded = recorded };
            Uploaded(item, localPath);
            if (LoseAnswer is { } lost) { LoseAnswer = null; lost(item); throw new IOException("answer lost"); }
            Once(ref AfterUpload);
            return Task.FromResult(item.Meta);
        }
        public Task<DriveFile> UpdateContentAsync(string fileId, string localPath, CancellationToken ct = default)
        {
            if (++Updates == FailUpdateAt) throw new IOException("connection lost");
            var item = Get(fileId);
            Change(item, null, File.ReadAllText(localPath));
            Uploaded(item, localPath);
            Once(ref AfterUpload);
            return Task.FromResult(item.Meta);
        }
        public Task<DriveFile> RenameAsync(string fileId, string newName, CancellationToken ct = default)
        {
            var item = Get(fileId);
            Change(item, newName, null);
            return Task.FromResult(item.Meta);
        }
        public Task TrashAsync(string fileId, CancellationToken ct = default)
        {
            foreach (var i in Items.Where(i => i.Meta.Id == fileId)) i.Trashed = true;
            return Task.CompletedTask;
        }
        public Task SetNoteIdAsync(string fileId, string noteId, CancellationToken ct = default)
        {
            var item = Get(fileId);
            item.Meta = item.Meta with { NoteId = noteId };
            return Task.CompletedTask;
        }
        public Task KeepOriginalAsync(string fileId, string revisionId, string originSha256, CancellationToken ct = default)
        {
            var item = Get(fileId);
            item.Meta = item.Meta with { OriginRevision = revisionId, OriginRevisionFor = originSha256 };
            return Task.CompletedTask;
        }
        public Task DownloadRevisionAsync(string fileId, string revisionId, string destPath, CancellationToken ct = default)
        {
            File.WriteAllText(destPath, Revisions[(fileId, revisionId)]);
            return Task.CompletedTask;
        }
        public Task SetStarAsync(string fileId, string value, CancellationToken ct = default)
        {
            var item = Get(fileId);
            item.Meta = item.Meta with { Star = value };
            return Task.CompletedTask;
        }
        public Task<string?> GetStarAsync(string fileId, CancellationToken ct = default) => Task.FromResult(Items.Single(i => i.Meta.Id == fileId).Meta.Star);
        public Task<string?> GetPropertyAsync(string fileId, string key, CancellationToken ct = default) =>
            Task.FromResult(key == RecordedDate.Property ? Get(fileId).Meta.Recorded : throw new NotSupportedException(key));
        public Task SetPropertyAsync(string fileId, string key, string value, CancellationToken ct = default)
        {
            if (key != RecordedDate.Property) throw new NotSupportedException(key);
            var item = Get(fileId);
            item.Meta = item.Meta with { Recorded = value, Modified = clock.Tick() };
            return Task.CompletedTask;
        }
        public Task MarkReadAsync(string fileId, CancellationToken ct = default)
        {
            var item = Get(fileId);
            item.Meta = item.Meta with { Read = true, Modified = clock.Tick() };
            return Task.CompletedTask;
        }
    }

    sealed record Device(string Root, string State)
    {
        /// <summary>The audio folder in use.</summary>
        public string Dir { get; private set; } = Path.Combine(Root, "audio");
        public bool FolderChanged;
        public void UseFolder(string name) { Dir = Directory.CreateDirectory(Path.Combine(Root, name)).FullName; FolderChanged = true; }
        public string PathOf(string name) => Path.Combine(Dir, name);
        public Stars Stars() => new(State + "-stars.json");
        public Dictionary<string, string> Files() => Directory.GetFiles(Dir).ToDictionary(p => Path.GetFileName(p), File.ReadAllText);
        public Dictionary<string, string> Kept()
        {
            var kept = Path.Combine(Dir, DriveSync.ReplacedFolder);
            return Directory.Exists(kept) ? Directory.GetFiles(kept).ToDictionary(p => Path.GetFileName(p), File.ReadAllText) : [];
        }
    }

    [Theory, MemberData(nameof(Scenarios))]
    public async Task Drive_sync(string section, int index, string label)
    {
        _ = label;
        var scenario = Case("drive-sync.json", section, index);
        var root = Directory.CreateTempSubdirectory("jotter-shared-").FullName;
        try { await Play(scenario, root); }
        finally { Directory.Delete(root, true); }
    }

    static async Task Play(JsonObject scenario, string root)
    {
        var clock = new Clock();
        var drive = new SharedDrive(clock);
        var aliases = new Dictionary<string, SharedDrive.Item>();
        var devices = (scenario["devices"] is JsonArray d ? Strings(d) : ["A"]).ToDictionary(n => n, n =>
        {
            var dev = new Device(Path.Combine(root, n), Path.Combine(root, n, "state"));
            Directory.CreateDirectory(dev.Dir);
            return dev;
        });
        Device DeviceOf(JsonObject step) => devices[Str(step["device"]) ?? devices.Keys.First()];

        // "origin": the Drive file is an edit of this content, kept as a version unless "keptOriginal" is false.
        static void Edited(SharedDrive.Item item, JsonObject step)
        {
            if (Str(step["origin"]) is not { } original) return;
            var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(original)));
            var kept = step["keptOriginal"]?.GetValue<bool>() != false;
            item.Meta = item.Meta with { AudioMark = "N", AudioOrigin = sha, OriginRevision = kept ? "original" : null, OriginRevisionFor = kept ? sha : null };
        }

        void Apply(JsonObject step)
        {
            if (step["drive"] is JsonNode op)
            {
                switch (op.GetValue<string>())
                {
                    case "put":
                        var item = drive.Put(Str(step["name"])!, Str(step["content"])!, Str(step["noteId"]), step["created"]?.GetValue<long>());
                        if (Str(step["as"]) is { } alias) aliases[alias] = item;
                        Edited(item, step);
                        if (Str(step["star"]) is { } star) item.Meta = item.Meta with { Star = star };
                        if (Str(step["recorded"]) is { } date) item.Meta = item.Meta with { Recorded = date };
                        if (step["edited"]?.GetValue<long>() is { } at) item.Meta = item.Meta with { Edited = Epoch.AddSeconds(at) };
                        break;
                    case "change":
                        drive.Change(aliases[Str(step["file"])!], Str(step["name"]), Str(step["content"]));
                        Edited(aliases[Str(step["file"])!], step);
                        if (Str(step["recorded"]) is { } fix) aliases[Str(step["file"])!].Meta = aliases[Str(step["file"])!].Meta with { Recorded = fix };
                        break;
                    case "trash": aliases[Str(step["file"])!].Trashed = true; break;
                    case "restore": aliases[Str(step["file"])!].Trashed = false; break;
                    default: throw new InvalidDataException("Unknown drive step " + op);
                }
                return;
            }
            if (step["local"] is JsonNode lop)
            {
                var dev = DeviceOf(step);
                var t = clock.Tick();
                switch (lop.GetValue<string>())
                {
                    case "put":
                    {
                        var path = dev.PathOf(Str(step["name"])!);
                        var keepTime = step["keepTime"]?.GetValue<bool>() == true;
                        var before = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : t;
                        File.WriteAllText(path, Str(step["content"])!);
                        File.SetLastWriteTimeUtc(path, keepTime ? before : t);
                        break;
                    }
                    case "rename": File.Move(dev.PathOf(Str(step["from"])!), dev.PathOf(Str(step["to"])!)); break;
                    case "delete": File.Delete(dev.PathOf(Str(step["name"])!)); break;
                    case "star": dev.Stars().Set(Str(step["name"])!, step["on"]!.GetValue<bool>()); break;
                    case "useFolder": dev.UseFolder(Str(step["name"])!); break;
                    case "loseState": Directory.Delete(dev.State, true); break;
                    default: throw new InvalidDataException("Unknown local step " + lop);
                }
                return;
            }
            throw new InvalidDataException("Unknown step " + step.ToJsonString());
        }
        drive.Run = steps => { foreach (var s in steps) Apply(s!.AsObject()); };

        async Task Sync(Device dev)
        {
            var stars = dev.Stars();
            await new DriveSync(drive, "folder", dev.Dir, dev.State, stars: stars) { UtcNow = () => Epoch.AddSeconds(clock.Now), Zone = TimeZoneInfo.Utc, FolderChanged = dev.FolderChanged }.SyncAsync();
            dev.FolderChanged = false;
            await stars.SyncAsync(drive, await drive.ListAsync("folder"));
        }

        foreach (var node in scenario["steps"]!.AsArray())
        {
            var step = node!.AsObject();
            if (step["sync"] is not JsonNode which) { Apply(step); continue; }
            var dev = devices[which.GetValue<string>()];
            drive.DuringDownload = step["duringDownload"]?.AsArray();
            drive.AfterUpload = step["afterUpload"]?.AsArray();
            drive.FailUpdateAt = step["failUpdateAt"]?.GetValue<int>() is int n ? drive.Updates + n : 0;
            if (Str(step["loseAnswer"]) is { } lostAs) drive.LoseAnswer = item => aliases[lostAs] = item;
            var fails = step["fails"]?.GetValue<bool>() == true;
            Exception? error = null;
            var locks = (step["locked"] is JsonArray l ? Strings(l) : []).Select(n => File.Open(dev.PathOf(n), FileMode.Open, FileAccess.ReadWrite, FileShare.None)).ToList();
            try { await Sync(dev); } catch (Exception ex) { error = ex; }
            locks.ForEach(f => f.Dispose());
            drive.DuringDownload = drive.AfterUpload = null;
            drive.FailUpdateAt = 0;
            drive.LoseAnswer = null;
            if (fails) Assert.True(error != null, "the sync was expected to fail");
            else if (error != null) throw new Exception("sync on " + which + " failed", error);
        }

        var expect = scenario["expect"]!.AsObject();
        Check(expect, drive, devices, aliases);
        if (expect["idle"]?.GetValue<bool>() != false)
        {
            // One more sync on every device changes nothing anywhere.
            var before = Snapshot(drive, devices);
            foreach (var dev in devices.Values) await Sync(dev);
            Assert.Equal(before, Snapshot(drive, devices));
        }
    }

    static string Snapshot(SharedDrive drive, Dictionary<string, Device> devices)
    {
        var sb = new StringBuilder();
        foreach (var i in drive.Items.Where(i => !i.Trashed).OrderBy(i => i.Meta.Id, StringComparer.Ordinal))
            sb.AppendLine($"drive {i.Meta.Id} {i.Meta.Name} {i.Data} {i.Meta.Modified.Ticks} {i.Meta.NoteId} {i.Meta.Recorded}");
        foreach (var (name, dev) in devices)
            foreach (var p in Directory.GetFiles(dev.Dir).Order(StringComparer.Ordinal))
                sb.AppendLine($"{name} {Path.GetFileName(p)} {File.ReadAllText(p)} {File.GetLastWriteTimeUtc(p).Ticks}");
        return sb.ToString();
    }

    static void Check(JsonObject expect, SharedDrive drive, Dictionary<string, Device> devices, Dictionary<string, SharedDrive.Item> aliases)
    {
        // The Drive file put up under this alias is still there (not trashed and uploaded again) and has this name now.
        if (expect["files"] is JsonObject files)
            foreach (var (alias, name) in files)
            {
                Assert.False(aliases[alias].Trashed, alias + " went to the Drive trash");
                Assert.Equal(Str(name), aliases[alias].Meta.Name);
            }
        if (expect["trashed"] is JsonArray trashed)
            foreach (var alias in Strings(trashed)) Assert.True(aliases[alias].Trashed, alias + " is not in the Drive trash");
        if (expect["noteOf"] is JsonObject noteOf)
            foreach (var (name, id) in noteOf) Assert.Equal(Str(id), drive.Items.Single(i => !i.Trashed && i.Meta.Name == name).Meta.NoteId);

        var live = drive.Items.Where(i => !i.Trashed).ToList();
        var onDrive = live.Select(i => $"{i.Meta.Name} = {i.Data}").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Map(expect["drive"]), onDrive);

        var local = expect["local"]!.AsObject();
        var kept = expect["keptAside"]?.AsObject();
        foreach (var (name, dev) in devices)
        {
            Assert.Equal(Map(local[name]), Sorted(dev.Files()));
            Assert.Equal(Map(kept?[name]), Sorted(dev.Kept()));
            var sync = new DriveSync(drive, "folder", dev.Dir, dev.State);
            Assert.Equal(Map(expect["problems"]?[name]), Sorted(dev.Files().Keys.Where(f => sync.ProblemOf(dev.PathOf(f)) != null).ToDictionary(f => f, f => sync.ProblemOf(dev.PathOf(f))!)));
        }

        if (expect["recorded"] is JsonObject recorded)
            foreach (var (name, date) in recorded) Assert.Equal((name, Str(date)), (name, live.Single(i => i.Meta.Name == name).Meta.Recorded));
        if (expect["dates"] is JsonObject dates)
            foreach (var (name, notesOf) in dates)
            {
                var known = new DriveSync(drive, "folder", devices[name].Dir, devices[name].State).RecordedDates();
                foreach (var (note, date) in notesOf!.AsObject()) Assert.Equal((note, Str(date)), (note, known(note) is { } t ? RecordedDate.Encode(t) : null));
            }

        if (expect["starred"] is JsonObject starred)
            foreach (var (name, dev) in devices)
            {
                var stars = dev.Stars();
                var names = drive.Items.Select(i => Path.GetFileNameWithoutExtension(i.Meta.Name)).Concat(dev.Files().Keys.Select(f => Path.GetFileNameWithoutExtension(f)))
                    .Distinct().Where(stars.IsStarred).Order(StringComparer.Ordinal);
                Assert.Equal(Strings(starred[name]!.AsArray()), names);
            }

        if (expect["notes"] is JsonArray notes)
        {
            var seen = new HashSet<string>();
            foreach (var group in notes)
            {
                var ids = Strings(group).Select(n => live.Single(i => i.Meta.Name == n).Meta.NoteId).Distinct().ToList();
                Assert.True(ids.Count == 1 && ids[0] != null, "one note id for " + group!.ToJsonString() + ", got " + string.Join(", ", ids));
                Assert.True(seen.Add(ids[0]!), "the note of " + group.ToJsonString() + " is not a note of its own");
            }
        }
    }

    /// <summary>Name to content; a list of contents stands for several files of that name (only Drive can hold those).</summary>
    static List<string> Map(JsonNode? n) => n == null ? [] : n.AsObject()
        .SelectMany(p => p.Value is JsonArray all ? all.Select(v => $"{p.Key} = {Str(v)}") : [$"{p.Key} = {Str(p.Value)}"])
        .Order(StringComparer.Ordinal).ToList();
    static List<string> Sorted(Dictionary<string, string> files) => files.Select(p => $"{p.Key} = {p.Value}").Order(StringComparer.Ordinal).ToList();
}
