using System.Net;
using System.Text;
using Jotter.Core;

public class DriveSyncTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter-drive").FullName;
    readonly string stateDir = Directory.CreateTempSubdirectory("jotter-drive-state").FullName;
    public void Dispose() { Directory.Delete(dir, true); Directory.Delete(stateDir, true); }

    /// <summary>In-memory Drive folder.</summary>
    sealed class FakeDrive : IDriveApi
    {
        public readonly Dictionary<string, (DriveFile Meta, byte[] Data, bool Trashed)> Items = new();
        int next = 1;
        public int Version = 1;

        public string Add(string name, string content, string mime = "audio/mp4")
        {
            var id = "id" + next++;
            Put(id, name, content, mime);
            return id;
        }

        public void Put(string id, string name, string content, string mime)
        {
            var data = Encoding.UTF8.GetBytes(content);
            var rev = "rev" + Version;
            Revisions[(id, rev)] = data;
            var meta = new DriveFile(id, name, mime, data.Length, Convert.ToHexString(System.Security.Cryptography.MD5.HashData(data)).ToLowerInvariant(), new DateTime(2026, 12, 3, 5, 5, 0, DateTimeKind.Utc), new DateTime(2026, 12, 3, 5, 5, 0, DateTimeKind.Utc).AddSeconds(Version++))
                { Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)), HeadRevision = rev };
            Items[id] = (Items.TryGetValue(id, out var old) ? meta with { Read = old.Meta.Read, NoteId = old.Meta.NoteId, OriginRevision = old.Meta.OriginRevision, OriginRevisionFor = old.Meta.OriginRevisionFor } : meta, data, false);   // a content update keeps the properties, like Drive
        }

        public int Listings;
        public Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default)
        {
            Listings++;
            return Task.FromResult(Items.Values.Where(i => !i.Trashed).Select(i => i.Meta).ToList());
        }
        public Action? DuringDownload;
        public Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default)
        {
            DuringDownload?.Invoke();
            File.WriteAllBytes(destPath, Items[fileId].Data);
            return Task.CompletedTask;
        }
        public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, string? recorded = null, CancellationToken ct = default)
        {
            var id = "id" + next++; Put(id, name, File.ReadAllText(localPath), DriveClient.MimeFor(localPath));
            Items[id] = Items[id] with { Meta = Items[id].Meta with { NoteId = noteId } };
            Mark(id, localPath);
            return Task.FromResult(Items[id].Meta);
        }
        public List<string> NoteIdWrites = new();
        public Task SetNoteIdAsync(string fileId, string noteId, CancellationToken ct = default)
        {
            NoteIdWrites.Add(Items[fileId].Meta.Name);
            Items[fileId] = Items[fileId] with { Meta = Items[fileId].Meta with { NoteId = noteId } };
            return Task.CompletedTask;
        }
        /// <summary>When set, uploads carry the edit properties like <see cref="DriveClient"/> does.</summary>
        public AudioEditHistory? History;
        void Mark(string id, string localPath)
        {
            if (History == null) return;
            var mark = History.ExportMark(localPath);
            Items[id] = Items[id] with { Meta = Items[id].Meta with { AudioMark = mark?.Mark, AudioOrigin = mark?.Origin } };
        }
        public readonly Dictionary<(string, string), byte[]> Revisions = new();
        public readonly List<(string File, string Revision)> Kept = new();
        public Task KeepOriginalAsync(string fileId, string revisionId, string originSha256, CancellationToken ct = default)
        {
            Kept.Add((fileId, revisionId));
            Items[fileId] = Items[fileId] with { Meta = Items[fileId].Meta with { OriginRevision = revisionId, OriginRevisionFor = originSha256 } };
            return Task.CompletedTask;
        }
        public Task DownloadRevisionAsync(string fileId, string revisionId, string destPath, CancellationToken ct = default) { File.WriteAllBytes(destPath, Revisions[(fileId, revisionId)]); return Task.CompletedTask; }
        public string? NoteOf(string name) => Items.Values.Single(i => !i.Trashed && i.Meta.Name == name).Meta.NoteId;
        /// <summary>The upload with this number (1 = the first) fails, as when the connection drops.</summary>
        public int FailUpdateAt;
        int updates;
        public Task<DriveFile> UpdateContentAsync(string fileId, string localPath, CancellationToken ct = default)
        {
            if (++updates == FailUpdateAt) throw new IOException("connection lost");
            Put(fileId, Items[fileId].Meta.Name, File.ReadAllText(localPath), Items[fileId].Meta.MimeType);
            Mark(fileId, localPath);
            return Task.FromResult(Items[fileId].Meta);
        }
        public List<string> Renames = new();
        public Task<DriveFile> RenameAsync(string fileId, string newName, CancellationToken ct = default)
        {
            Renames.Add(Items[fileId].Meta.Name + " -> " + newName);
            Items[fileId] = Items[fileId] with { Meta = Items[fileId].Meta with { Name = newName, Modified = Items[fileId].Meta.Modified.AddSeconds(Version++) } };
            return Task.FromResult(Items[fileId].Meta);
        }
        public Task TrashAsync(string fileId, CancellationToken ct = default) { Items[fileId] = Items[fileId] with { Trashed = true }; return Task.CompletedTask; }
        public Task MarkReadAsync(string fileId, CancellationToken ct = default) { Items[fileId] = Items[fileId] with { Meta = Items[fileId].Meta with { Read = true, Modified = Items[fileId].Meta.Modified.AddSeconds(Version++) } }; return Task.CompletedTask; }
        public Task SetSourceAsync(string fileId, string value, CancellationToken ct = default) { Items[fileId] = Items[fileId] with { Meta = Items[fileId].Meta with { Source = value, Modified = Items[fileId].Meta.Modified.AddSeconds(Version++) } }; return Task.CompletedTask; }
        public Task SetPropertyAsync(string fileId, string key, string value, CancellationToken ct = default)
        {
            if (key != TranscriptSource.TitleProperty) return Task.CompletedTask;
            Items[fileId] = Items[fileId] with { Meta = Items[fileId].Meta with { Titled = value, Modified = Items[fileId].Meta.Modified.AddSeconds(Version++) } };
            return Task.CompletedTask;
        }
        public IEnumerable<string> LiveNames => Items.Values.Where(i => !i.Trashed).Select(i => i.Meta.Name).OrderBy(n => n);
    }

    // The sync rules both apps share (renames together with changes, conflicts, duplicates, interrupted transfers) are played as
    // scenarios from testdata/shared/drive-sync.json (SharedDriveSyncTests). Here: what only the Windows sync does or reports.
    const string Old = "2026-12-21 0503.m4a", Titled = "2026-12-21 0503 - Test.m4a";

    /// <summary>What another device does on Drive: new name and/or new content, at <paramref name="when"/>.</summary>
    static void ChangeOnDrive(FakeDrive d, string id, string? name = null, string? content = null, DateTime? when = null)
    {
        var item = d.Items[id];
        var data = content == null ? item.Data : Encoding.UTF8.GetBytes(content);
        var md5 = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(data)).ToLowerInvariant();
        d.Items[id] = (item.Meta with { Name = name ?? item.Meta.Name, Size = data.Length, Md5 = md5, Modified = when ?? item.Meta.Modified.AddSeconds(1) }, data, false);
    }

    [Fact]
    public void Another_audio_folder_than_the_last_synced_one_is_noticed()
    {
        var a = Path.Combine(Path.GetTempPath(), "jotter-a");
        var b = Path.Combine(Path.GetTempPath(), "jotter-b");
        var d = new DriveSettings { FolderId = "folder" };
        Assert.False(d.IsOtherFolder(a));   // never synced
        d.LastSynced = d.SyncKey(a);
        Assert.False(d.IsOtherFolder(a + Path.DirectorySeparatorChar));
        Assert.True(d.IsOtherFolder(b));
        d.FolderId = "another";
        Assert.True(d.IsOtherFolder(a));
    }

    [Fact] public async Task A_change_from_another_device_is_seen_before_a_transcript_is_replaced_here()
    {
        var d = new FakeDrive();
        var id = d.Add("2026-12-21 0503 - Test.txt", "local model text", "text/plain");
        var other = d.Add("2026-12-21 0700 - Other.txt", "other", "text/plain");
        var path = Path.Combine(dir, "2026-12-21 0503 - Test.txt");
        DriveSync Sync() => new(d, "folder", dir, stateDir);
        await Sync().SyncAsync();
        Assert.False(await Sync().ChangedOnDriveAsync(path));
        File.WriteAllText(Path.Combine(dir, "new.txt"), "never synced");
        Assert.False(await Sync().ChangedOnDriveAsync(Path.Combine(dir, "new.txt")));

        // A change of another note, or only of a property (the read mark moves the modified time), is none of this text.
        ChangeOnDrive(d, other, content: "other, edited");
        await d.MarkReadAsync(id);
        Assert.False(await Sync().ChangedOnDriveAsync(path));

        // Edited on the phone a moment ago. Replacing the text here now would make this side the newer one, and the edit would be lost.
        ChangeOnDrive(d, id, content: "edited on the phone");
        Assert.True(await Sync().ChangedOnDriveAsync(path));
        // Left alone, the next sync brings the edit.
        await Sync().SyncAsync();
        Assert.Equal("edited on the phone", File.ReadAllText(path));
        Assert.False(await Sync().ChangedOnDriveAsync(path));

        ChangeOnDrive(d, id, name: "2026-12-21 0503 - Title from the phone.txt");
        Assert.True(await Sync().ChangedOnDriveAsync(path));
        await Sync().SyncAsync();
        path = Path.Combine(dir, "2026-12-21 0503 - Title from the phone.txt");
        Assert.False(await Sync().ChangedOnDriveAsync(path));

        await d.TrashAsync(id);
        Assert.True(await Sync().ChangedOnDriveAsync(path));
    }

    [Fact] public async Task A_new_edit_status_for_the_same_audio_is_taken_over()
    {
        var d = new FakeDrive();
        var id = d.Add("note.m4a", "audio");
        var history = new AudioEditHistory(Path.Combine(stateDir, "history"));
        var path = Path.Combine(dir, "note.m4a");
        await new DriveSync(d, "folder", dir, stateDir, history).SyncAsync();
        Assert.Null(history.Read(path));

        // The phone recorded "normalized" for a recording that was already at the target loudness: same content, new property.
        var item = d.Items[id];
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(item.Data));
        d.Items[id] = item with { Meta = item.Meta with { AudioMark = "N:" + hash, Modified = item.Meta.Modified.AddSeconds(30) } };
        var r = await new DriveSync(d, "folder", dir, stateDir, history).SyncAsync();
        Assert.Equal(1, r.Marked);
        Assert.Equal(0, r.Downloaded + r.Uploaded);
        Assert.True(history.Read(path)!.Normalized);
        Assert.Equal(0, (await new DriveSync(d, "folder", dir, stateDir, history).SyncAsync()).Marked);
    }

    [Fact] public async Task Download_imports_the_audio_mark_without_a_restore_path()
    {
        var d = new FakeDrive();
        var id = d.Add("note.m4a", "audio");
        var item = d.Items[id];
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(item.Data));
        d.Items[id] = item with { Meta = item.Meta with { AudioMark = "NT:" + hash, Read = true } };
        var history = new AudioEditHistory(Path.Combine(stateDir, "history"));
        await new DriveSync(d, "folder", dir, stateDir, history).SyncAsync();
        var edit = history.Read(Path.Combine(dir, "note.m4a"))!;
        Assert.True(edit.Normalized && edit.Trimmed);
        Assert.Null(edit.Original);
    }

    [Fact] public async Task What_made_a_transcript_reaches_the_other_device_and_a_new_one_replaces_it()
    {
        var d = new FakeDrive(); var id = d.Add("2026-12-03 0505 - Itch.txt", "text", "text/plain");
        async Task<List<DriveFile>> List() => await d.ListAsync("folder");
        var key = TranscriptSource.Key("2026-12-03 0505 - Itch", (await List())[0].Md5);
        var here = new TranscriptSources(Path.Combine(stateDir, "here.json")); var there = new TranscriptSources(Path.Combine(stateDir, "there.json"));
        var local = new TranscriptSource(false, "", "large-v3-turbo", Fallback: true); var cloud = new TranscriptSource(true, "Groq", "whisper-large-v3");

        here.Set(key, local, dirty: true);
        await here.SyncAsync(d, await List());
        await there.SyncAsync(d, await List());
        Assert.Equal((local, false), there.Get(key));

        there.Set(key, cloud, dirty: true);   // transcribed again there, with the same words
        await there.SyncAsync(d, await List());
        await here.SyncAsync(d, await List());
        Assert.Equal((cloud, false), new TranscriptSources(Path.Combine(stateDir, "here.json")).Get(key));

        // Other text under the same property (written by an app that does not know it): nothing is claimed about it.
        Assert.Null(TranscriptSource.FromProperty(d.Items[id].Meta.Source, new string('0', 32)));
    }

    [Fact] public async Task What_wrote_a_title_reaches_the_other_device_until_the_note_gets_another_title()
    {
        const string name = "2026-12-03 0505 - Itch", renamed = "2026-12-03 0505 - My own title";
        var d = new FakeDrive(); var id = d.Add(name + ".txt", "text", "text/plain");
        var here = new TranscriptSources(Path.Combine(stateDir, "here.json"), titles: true); var there = new TranscriptSources(Path.Combine(stateDir, "there.json"), titles: true);
        var by = new TranscriptSource(false, "GPU", "Qwen2.5 3B");

        here.Set(TranscriptSource.TitleKey(name), by, dirty: true);
        await here.SyncAsync(d, await d.ListAsync("folder"));
        Assert.Null(d.Items[id].Meta.Source);   // says nothing about the transcript
        await there.SyncAsync(d, await d.ListAsync("folder"));
        Assert.Equal((by, false), there.Get(TranscriptSource.TitleKey(name)));

        // Renamed, perhaps by a version that does not know the property: it stays on the file, but is not about this title.
        await d.RenameAsync(id, renamed + ".txt");
        await there.SyncAsync(d, await d.ListAsync("folder"));
        Assert.NotNull(d.Items[id].Meta.Titled);
        Assert.Null(there.Get(TranscriptSource.TitleKey(renamed)).Source);
    }

    [Fact] public async Task Read_marks_go_to_all_files_of_the_opened_note_and_come_back()
    {
        var d = new FakeDrive(); var a = d.Add("2026-12-03 0505 Itch.m4a", "audio"); var t = d.Add("2026-12-03 0505 Itch.txt", "text", "text/plain"); var other = d.Add("2026-12-04 0600 Other.m4a", "audio2");
        var read = await ReadMarks.SyncAsync(d, "folder", ["2026-12-03 0505 Itch", "gone"]);
        Assert.Equal(["2026-12-03 0505 Itch"], read.ToArray());
        Assert.True(d.Items[a].Meta.Read); Assert.True(d.Items[t].Meta.Read); Assert.False(d.Items[other].Meta.Read);
        // Another device only reads: it learns about the mark and adds nothing.
        var seen = await ReadMarks.SyncAsync(d, "folder", []);
        Assert.Equal(["2026-12-03 0505 Itch"], seen.ToArray());
        Assert.False(d.Items[other].Meta.Read);
    }

    [Fact] public async Task A_file_that_missed_the_mark_gets_it_when_the_note_is_read_elsewhere()
    {
        var d = new FakeDrive(); d.Add("n.m4a", "audio");
        await ReadMarks.SyncAsync(d, "folder", ["n"]);
        var t = d.Add("n.txt", "text", "text/plain");   // transcript arrives after the note was read
        await ReadMarks.SyncAsync(d, "folder", []);
        Assert.True(d.Items[t].Meta.Read);
    }

    [Fact] public async Task Marking_a_file_read_does_not_download_it_again()
    {
        var d = new FakeDrive(); d.Add("n.m4a", "audio");
        await Sync(d).SyncAsync();
        await ReadMarks.SyncAsync(d, "folder", ["n"]);   // moves Drive's modified time, not the content
        var r = await Sync(d).SyncAsync();
        Assert.False(r.Changed);
    }

    DriveSync Sync(FakeDrive d) => new(d, "folder", dir, stateDir);

    [Fact] public async Task The_synced_check_knows_what_Drive_has_as_it_is_here()
    {
        var d = new FakeDrive();
        var up = Path.Combine(dir, "2025-01-10 0900 - Up.m4a");
        File.WriteAllText(up, "audio");
        await Sync(d).SyncAsync();
        var later = Path.Combine(dir, "2025-01-11 0900 - Later.m4a");
        File.WriteAllText(later, "audio");   // not gone up yet
        var synced = Sync(d).SyncedCheck();
        Assert.True(synced(up));
        Assert.Equal(OperatingSystem.IsWindows(), synced(Path.Combine(dir, Path.GetFileName(up).ToUpperInvariant())));
        Assert.False(synced(later));
        Assert.False(synced(Path.Combine(dir, "Nothing.m4a")));
        File.WriteAllText(up, "edited since the sync");
        Assert.False(synced(up));
        File.Delete(up);
        Assert.False(synced(up));
    }

    [Fact] public async Task New_recordings_are_downloaded_with_drive_times()
    {
        var d = new FakeDrive(); d.Add("Recording 2026-12-03 05-05.m4a", "audio1");
        var r = await Sync(d).SyncAsync();
        Assert.Equal(1, r.Downloaded);
        var p = Path.Combine(dir, "Recording 2026-12-03 05-05.m4a");
        Assert.Equal("audio1", File.ReadAllText(p));
        Assert.Equal(new DateTime(2026, 12, 3, 5, 5, 1, DateTimeKind.Utc), File.GetLastWriteTimeUtc(p));
    }

    [Fact] public async Task Ignores_folders_google_docs_unsupported_and_unsafe_names()
    {
        var d = new FakeDrive();
        d.Add("sub", "", DriveFile.FolderMime); d.Add("doc.m4a", "x", "application/vnd.google-apps.document");
        d.Add("photo.jpg", "x"); d.Add("..\\evil.m4a", "x"); d.Add(".hidden.m4a", "x"); d.Add("ok.m4a", "x");
        await Sync(d).SyncAsync();
        Assert.Equal(["ok.m4a"], Directory.EnumerateFiles(dir).Select(Path.GetFileName).Where(n => !n!.StartsWith('.')).ToArray());
    }

    [Fact] public async Task A_new_recording_that_a_run_is_about_to_finish_goes_up_once_under_its_final_name()
    {
        var d = new FakeDrive(); d.Add("old.m4a", "x");
        await Sync(d).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "Recording.m4a"), "raw");
        File.WriteAllText(Path.Combine(dir, "other.m4a"), "o");
        File.Delete(Path.Combine(dir, "old.m4a"));
        // The sync at the start of the run: the recording waits, everything else goes up. Nothing is trashed meanwhile.
        var first = await new DriveSync(d, "folder", dir, stateDir) { HoldNew = n => n == "Recording.m4a" }.SyncAsync();
        Assert.Equal(1, first.Held); Assert.Equal(1, first.Uploaded); Assert.Equal(0, first.Trashed);
        Assert.Equal(["old.m4a", "other.m4a"], d.LiveNames);
        // what the processor does
        File.Move(Path.Combine(dir, "Recording.m4a"), Path.Combine(dir, "2026-12-03 0505 - Title.m4a"));
        File.WriteAllText(Path.Combine(dir, "2026-12-03 0505 - Title.txt"), "text");
        var last = await Sync(d).SyncAsync();
        Assert.Equal(0, last.Held); Assert.Equal(2, last.Uploaded); Assert.Equal(1, last.Trashed);
        Assert.Equal(["2026-12-03 0505 - Title.m4a", "2026-12-03 0505 - Title.txt", "other.m4a"], d.LiveNames);
        Assert.DoesNotContain(d.Items.Values, i => i.Meta.Name == "Recording.m4a");   // never went up under its first name
        Assert.False((await Sync(d).SyncAsync()).Changed);
    }

    [Fact] public async Task New_recordings_without_audio_edits_are_named_but_not_those_of_the_first_sync()
    {
        var d = new FakeDrive();
        var named = new List<string>();
        DriveSync Naming(bool otherFolder = false) => new(d, "folder", dir, stateDir) { Unedited = p => named.Add(Path.GetFileName(p)), FolderChanged = otherFolder };
        void Put(string name, Func<DriveFile, DriveFile>? with = null)
        {
            var id = d.Add(name, "audio of " + name);
            if (with != null) d.Items[id] = d.Items[id] with { Meta = with(d.Items[id].Meta) };
        }
        Put("a.m4a"); Put("b.m4a");
        var downloads = 0;
        d.DuringDownload = () => { if (++downloads == 2) throw new IOException("connection lost"); };
        await Assert.ThrowsAsync<IOException>(() => Naming().SyncAsync());
        d.DuringDownload = null;
        await Naming().SyncAsync();   // still the first one, it had not gone through
        Assert.Empty(named);

        Put("raw.m4a"); d.Add("raw.txt", "text", "text/plain");
        Put("edited.m4a", f => f with { AudioMark = "N:" + f.Sha256 });
        Put("restored.m4a", f => f with { OriginRevision = "rev", OriginRevisionFor = f.Sha256 });
        await Naming().SyncAsync();
        Assert.Equal(["raw.m4a"], named);
        await Naming().SyncAsync();
        Assert.Single(named);

        File.Delete(Path.Combine(dir, "raw.m4a"));
        await Naming(otherFolder: true).SyncAsync();   // it comes again, and is nothing new
        Assert.True(File.Exists(Path.Combine(dir, "raw.m4a")));
        Assert.Single(named);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Recordings_that_came_down_before_are_named_once_if_they_are_of_the_last_days(bool otherFolder)
    {
        var d = new FakeDrive();
        d.Add("recent.m4a", "one");
        var old = d.Add("old.m4a", "two");
        d.Items[old] = d.Items[old] with { Meta = d.Items[old].Meta with { Created = new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc) } };
        await Sync(d).SyncAsync();
        // The state as the version before this one wrote it.
        var file = Assert.Single(Directory.GetFiles(stateDir));
        var state = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        state.Remove("Filling"); state.Remove("LookedForUnedited");
        File.WriteAllText(file, state.ToJsonString());
        d.Add("fresh.m4a", "three");
        if (otherFolder) File.Delete(Path.Combine(dir, "recent.m4a"));
        var named = new List<string>();
        for (var i = 0; i < 2; i++)
            await new DriveSync(d, "folder", dir, stateDir) { FolderChanged = otherFolder && i == 0,
                Unedited = p => named.Add(Path.GetFileName(p)), UtcNow = () => new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc) }.SyncAsync();
        Assert.True(File.Exists(Path.Combine(dir, "recent.m4a")));
        if (otherFolder) Assert.Empty(named);
        else Assert.Equal(["fresh.m4a", "recent.m4a"], named.Order());
    }

    [Fact] public async Task A_recording_that_was_held_back_goes_up_as_it_is_when_the_run_did_not_finish_it()
    {
        var d = new FakeDrive();
        File.WriteAllText(Path.Combine(dir, "Recording.m4a"), "raw");
        Assert.Equal(1, (await new DriveSync(d, "folder", dir, stateDir) { HoldNew = _ => true }.SyncAsync()).Held);
        Assert.Empty(d.LiveNames);
        var r = await Sync(d).SyncAsync();
        Assert.Equal(1, r.Uploaded);
        Assert.Equal(["Recording.m4a"], d.LiveNames);
    }

    [Fact] public async Task Only_new_files_can_be_held_back_not_changes_to_synced_ones()
    {
        var d = new FakeDrive(); var id = d.Add("Recording.m4a", "raw");
        await Sync(d).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "Recording.m4a"), "edited here");
        var r = await new DriveSync(d, "folder", dir, stateDir) { HoldNew = _ => true }.SyncAsync();
        Assert.Equal(0, r.Held); Assert.Equal(1, r.Uploaded);
        Assert.Equal("edited here", Encoding.UTF8.GetString(d.Items[id].Data));
    }

    [Fact] public async Task A_sync_that_is_given_the_listing_does_not_ask_drive_for_it()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x");
        var (first, listing) = await Sync(d).SyncWithListingAsync();
        Assert.Equal(1, first.Downloaded); Assert.NotNull(listing); Assert.Equal(1, d.Listings);
        File.WriteAllText(Path.Combine(dir, "new.m4a"), "n");   // what changed here still goes up
        var (second, after) = await Sync(d).SyncWithListingAsync(known: listing);
        Assert.Equal(1, second.Uploaded); Assert.Null(after);   // Drive changed: this listing is not right any more
        Assert.Equal(1, d.Listings);
        Assert.Equal(["a.m4a", "new.m4a"], d.LiveNames);
    }

    [Fact] public async Task A_folder_that_is_suddenly_empty_trashes_nothing_on_drive()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x"); d.Add("a.txt", "t", "text/plain");
        await Sync(d).SyncAsync();
        File.Delete(Path.Combine(dir, "a.m4a")); File.Delete(Path.Combine(dir, "a.txt"));
        File.WriteAllText(Path.Combine(dir, "notes.docx"), "not a recording");   // other files do not make it a folder with notes
        var r = await Sync(d).SyncAsync();
        Assert.Equal(0, r.Trashed);
        Assert.Equal(2, d.LiveNames.Count());
        // Once there is a note in the folder again, what is still missing counts as deleted.
        File.WriteAllText(Path.Combine(dir, "b.txt"), "new");
        r = await Sync(d).SyncAsync();
        Assert.Equal(2, r.Trashed);
        Assert.Equal(["b.txt"], d.LiveNames);
    }

    [Fact] public async Task A_sync_that_fails_halfway_still_remembers_the_files_it_brought_down()
    {
        var d = new FakeDrive();
        for (var i = 0; i < 8; i++) d.Add($"n{i}.txt", "text " + i, "text/plain");
        var downloads = 0;
        d.DuringDownload = () => { if (++downloads == 6) throw new IOException("connection lost"); };
        await Assert.ThrowsAsync<IOException>(() => Sync(d).SyncAsync());   // saved in batches: what was done before is still written
        d.DuringDownload = null;
        Assert.Equal(3, (await Sync(d).SyncAsync()).Downloaded);   // only the three that were not down yet
    }

    [Fact] public async Task A_download_left_from_a_crash_is_removed_and_a_recent_one_is_left_alone()
    {
        var d = new FakeDrive();
        var old = Path.Combine(dir, ".0123456789abcdef0123456789abcdef.download");
        var recent = Path.Combine(dir, ".fedcba9876543210fedcba9876543210.download");
        File.WriteAllText(old, "half"); File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));
        File.WriteAllText(recent, "under way");
        await Sync(d).SyncAsync();
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));   // another instance may be downloading it right now
        Assert.Empty(d.LiveNames);
    }

    [Fact] public async Task Cancelling_a_download_before_replacement_keeps_the_file_and_cleans_up_the_staged_copy()
    {
        var d = new FakeDrive();
        var id = d.Add("a.txt", "original", "text/plain");
        await Sync(d).SyncAsync();
        ChangeOnDrive(d, id, content: "updated");
        using var cancel = new CancellationTokenSource();
        d.DuringDownload = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Sync(d).SyncAsync(cancel.Token));
        Assert.Equal("original", File.ReadAllText(Assert.Single(Directory.GetFiles(dir))));
        d.DuringDownload = null;
        Assert.Equal(1, (await Sync(d).SyncAsync()).Downloaded);
        Assert.Equal("updated", File.ReadAllText(Path.Combine(dir, "a.txt")));
    }

    [Fact] public async Task An_unlinked_recording_held_for_a_failed_copy_also_holds_its_new_local_transcript()
    {
        var d = new FakeDrive();
        var id = d.Add("a.m4a", "recording");
        ChangeOnDrive(d, id, when: DateTime.UtcNow.AddDays(1));
        File.WriteAllText(Path.Combine(dir, "a.m4a"), "local recording");
        File.WriteAllText(Path.Combine(dir, "a.txt"), "new text");
        File.WriteAllText(Path.Combine(dir, "b.txt"), "independent");
        var blocked = Path.Combine(dir, DriveSync.ReplacedFolder);
        File.WriteAllText(blocked, "blocks the folder");
        await Sync(d).SyncAsync();
        Assert.Equal(["a.m4a", "b.txt"], d.LiveNames.ToArray());
        File.Delete(blocked);
        await Sync(d).SyncAsync();
        Assert.Equal(d.NoteOf("a.m4a"), d.NoteOf("a.txt"));
        Assert.False((await Sync(d).SyncAsync()).Changed);
    }

    [Fact] public async Task A_different_local_file_whose_copy_fails_is_neither_replaced_nor_uploaded_twice()
    {
        var d = new FakeDrive();
        File.WriteAllText(Path.Combine(dir, "a.txt"), "made here");
        File.SetLastWriteTimeUtc(Path.Combine(dir, "a.txt"), DateTime.UtcNow.AddDays(-1));
        var id = d.Add("a.txt", "made on the phone", "text/plain");
        d.Items[id] = d.Items[id] with { Meta = d.Items[id].Meta with { Modified = DateTime.UtcNow } };   // newer on Drive
        File.WriteAllText(Path.Combine(dir, ".replaced"), "blocks the folder");
        await Sync(d).SyncAsync();
        Assert.Equal("made here", File.ReadAllText(Path.Combine(dir, "a.txt")));
        Assert.Single(d.LiveNames);
        File.Delete(Path.Combine(dir, ".replaced"));
        await Sync(d).SyncAsync();
        Assert.Equal("made on the phone", File.ReadAllText(Path.Combine(dir, "a.txt")));
        Assert.Equal("made here", File.ReadAllText(Path.Combine(dir, ".replaced", "a.txt")));
    }

    [Fact] public async Task A_failed_conflict_copy_holds_only_that_file_and_retry_keeps_both_local_versions()
    {
        var d = new FakeDrive();
        var id = d.Add("a.txt", "original", "text/plain");
        await Sync(d).SyncAsync();
        var path = Path.Combine(dir, "a.txt");
        var copies = Path.Combine(dir, ".replaced");
        File.WriteAllText(path, "local edit");
        ChangeOnDrive(d, id, content: "remote edit", when: DateTime.UtcNow.AddDays(1));
        File.WriteAllText(copies, "blocks the folder");
        d.Add("b.txt", "another note", "text/plain");
        File.WriteAllText(Path.Combine(dir, "c.txt"), "new here");
        await Sync(d).SyncAsync();   // no exception: only a.txt waits
        Assert.Equal("local edit", File.ReadAllText(path));
        Assert.Equal("remote edit", Encoding.UTF8.GetString(d.Items[id].Data));   // the older local edit did not go up either
        Assert.Equal("another note", File.ReadAllText(Path.Combine(dir, "b.txt")));   // the rest of the sync went on
        Assert.Contains("c.txt", d.LiveNames);
        File.Delete(copies);
        Directory.CreateDirectory(copies);
        File.WriteAllText(Path.Combine(copies, "a.txt"), "earlier edit");
        await Sync(d).SyncAsync();
        Assert.Equal("remote edit", File.ReadAllText(path));
        Assert.Equal("earlier edit", File.ReadAllText(Path.Combine(copies, "a.txt")));
        Assert.Equal("local edit", File.ReadAllText(Path.Combine(copies, "a (2).txt")));
    }

    [Fact] public async Task Read_marks_use_one_listing_unless_the_sync_changed_Drive_names_or_membership()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "audio");
        var sync = Sync(d);
        await sync.SyncAsync();
        await d.MarkReadAsync(id);

        async Task<HashSet<string>> Run(int expectedListings)
        {
            d.Listings = 0;
            var (_, listing) = await sync.SyncWithListingAsync();
            var read = await ReadMarks.SyncAsync(d, "folder", ["new"], listing: listing);
            Assert.Equal(expectedListings, d.Listings);
            return read;
        }

        Assert.Contains(Path.GetFileNameWithoutExtension(Old), await Run(1));
        File.Move(Path.Combine(dir, Old), Path.Combine(dir, Titled));
        Assert.Contains(Path.GetFileNameWithoutExtension(Titled), await Run(2));
        File.WriteAllText(Path.Combine(dir, "new.m4a"), "new recording");
        Assert.Contains("new", await Run(2));
        File.Delete(Path.Combine(dir, "new.m4a"));
        Assert.DoesNotContain("new", await Run(2));
        Assert.Contains(Path.GetFileNameWithoutExtension(Titled), await Run(1));
    }

    // Windows refuses to move an open file (a note being played, for example); other systems do not.
    [Theory, InlineData(Old), InlineData("2026-12-21 0503.txt")]
    public async Task An_open_file_that_was_renamed_on_Drive_waits_with_its_transcript_and_the_rest_is_synced(string open)
    {
        if (!OperatingSystem.IsWindows()) return;
        var d = new FakeDrive();
        var id = d.Add(Old, "audio");
        await Sync(d).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503.txt"), "new transcript");
        ChangeOnDrive(d, id, Titled);
        d.Add("b.m4a", "other");
        using (File.Open(Path.Combine(dir, open), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal((1, 0, 0), await Counts(d));
        Assert.Equal(new[] { Old, "2026-12-21 0503.txt", "b.m4a" }.Order(), LocalNames);
        await Sync(d).SyncAsync();
        Assert.Equal(new[] { Titled, "2026-12-21 0503 - Test.txt", "b.m4a" }.Order(), LocalNames);
        Assert.Equal(d.NoteOf(Titled), d.NoteOf("2026-12-21 0503 - Test.txt"));
    }

    [Fact] public async Task An_open_file_that_was_changed_on_Drive_waits_without_piling_up_copies()
    {
        if (!OperatingSystem.IsWindows()) return;
        var d = new FakeDrive();
        var id = d.Add("a.m4a", "audio");
        await Sync(d).SyncAsync();
        var path = Path.Combine(dir, "a.m4a");
        File.WriteAllText(path, "edited here");
        ChangeOnDrive(d, id, content: "edited elsewhere", when: DateTime.UtcNow.AddDays(1));
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal((0, 0, 0), await Counts(d));
            Assert.Equal((0, 0, 0), await Counts(d));
        }
        var copies = Path.Combine(dir, DriveSync.ReplacedFolder);
        Assert.Empty(Directory.GetFiles(copies));
        Assert.Equal((1, 0, 0), await Counts(d));
        Assert.Equal("edited elsewhere", File.ReadAllText(path));
        Assert.Equal("edited here", File.ReadAllText(Assert.Single(Directory.GetFiles(copies))));
    }

    async Task<(int, int, int)> Counts(FakeDrive d) { var r = await Sync(d).SyncAsync(); return (r.Downloaded, r.Uploaded, r.Trashed); }

    sealed class DecliningTrash : ITrash
    {
        public void Remove(string path) => throw new RemovalDeclinedException("The user keeps the file");
    }

    [Fact] public async Task A_file_the_user_wants_to_keep_is_uploaded_again_and_not_asked_about_twice()
    {
        var d = new FakeDrive();
        var id = d.Add("a.m4a", "audio");
        d.Add("b.m4a", "other");
        await Sync(d).SyncAsync();
        await d.TrashAsync(id);
        var report = await new DriveSync(d, "folder", dir, stateDir, trash: new DecliningTrash()).SyncAsync();
        Assert.Equal((1, 0), (report.Uploaded, report.RemovedLocally));
        Assert.Equal(["a.m4a", "b.m4a"], d.LiveNames.Order());
        Assert.False((await new DriveSync(d, "folder", dir, stateDir, trash: new DecliningTrash()).SyncAsync()).Changed);
    }

    sealed class RefusingTrash : ITrash
    {
        public void Remove(string path) => throw new IOException("Recycle Bin unavailable");
    }

    [Fact] public async Task A_failed_local_removal_does_not_reupload_the_deleted_file()
    {
        var d = new FakeDrive();
        var id = d.Add("a.m4a", "audio");
        await Sync(d).SyncAsync();
        await d.TrashAsync(id);
        d.Add("b.m4a", "other");

        var report = await new DriveSync(d, "folder", dir, stateDir, trash: new RefusingTrash()).SyncAsync();
        Assert.Equal((1, 0, 0), (report.Downloaded, report.Uploaded, report.RemovedLocally));
        Assert.Equal(["b.m4a"], d.LiveNames);
        Assert.True(File.Exists(Path.Combine(dir, "a.m4a")));
        Assert.Equal(1, (await Sync(d).SyncAsync()).RemovedLocally);
        Assert.False(File.Exists(Path.Combine(dir, "a.m4a")));
    }

    [Fact] public async Task A_locked_file_on_first_comparison_does_not_block_other_downloads_or_create_a_duplicate()
    {
        var d = new FakeDrive();
        d.Add("a.m4a", "audio");
        d.Add("b.m4a", "other");
        var path = Path.Combine(dir, "a.m4a");
        File.WriteAllText(path, "audio");
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var report = await Sync(d).SyncAsync();
            Assert.Equal((1, 0), (report.Downloaded, report.Uploaded));
        }
        Assert.Equal("other", File.ReadAllText(Path.Combine(dir, "b.m4a")));
        Assert.False((await Sync(d).SyncAsync()).Changed);
        Assert.Equal(["a.m4a", "b.m4a"], d.LiveNames);
    }

    [Fact] public async Task A_file_in_use_while_deleted_on_Drive_waits_and_the_rest_is_synced()
    {
        var d = new FakeDrive();
        var id = d.Add("a.m4a", "audio");
        d.Add("b.m4a", "other");
        await Sync(d).SyncAsync();
        await d.TrashAsync(id);
        d.Add("c.m4a", "new");
        var path = Path.Combine(dir, "a.m4a");
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var report = await Sync(d).SyncAsync();
            Assert.Equal((1, 0, 0, 0), (report.Downloaded, report.Uploaded, report.Trashed, report.RemovedLocally));
        }
        Assert.True(File.Exists(path));
        Assert.Equal(1, (await Sync(d).SyncAsync()).RemovedLocally);
        Assert.False(File.Exists(path));
    }

    [Fact] public async Task An_idle_sync_does_not_rewrite_the_state()
    {
        var d = new FakeDrive();
        d.Add("a.m4a", "audio");
        d.Add("a.txt", "text", "text/plain");
        await Sync(d).SyncAsync();
        var state = Assert.Single(Directory.GetFiles(stateDir));
        File.SetLastWriteTimeUtc(state, DateTime.UtcNow.AddDays(-1));
        var written = File.GetLastWriteTimeUtc(state);
        Assert.False((await Sync(d).SyncAsync()).Changed);
        Assert.Equal(written, File.GetLastWriteTimeUtc(state));
    }

    [Fact] public async Task State_is_kept_outside_the_audio_folder()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        Assert.Single(Directory.GetFiles(stateDir));
        Assert.DoesNotContain(Directory.GetFiles(dir), f => Path.GetFileName(f).StartsWith(".jotter"));
    }

    [Fact] public async Task State_from_the_audio_folder_is_taken_over_without_duplicates()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        // Simulate the old layout: state file inside the audio folder, none in the new place.
        var moved = Directory.GetFiles(stateDir).Single();
        File.Move(moved, Path.Combine(dir, ".jotter-drive.json"));
        File.WriteAllText(Path.Combine(dir, "b.txt"), "local only");
        var r = await Sync(d).SyncAsync();
        Assert.Equal(1, r.Uploaded);                     // only the new file, a.m4a is not uploaded or linked again
        Assert.Equal(2, d.LiveNames.Count());
        Assert.False(File.Exists(Path.Combine(dir, ".jotter-drive.json")));
        Assert.Single(Directory.GetFiles(stateDir));
    }

    [Fact] public async Task Other_folder_id_starts_with_fresh_state()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        File.Delete(Path.Combine(dir, "a.m4a"));
        await new DriveSync(d, "another-folder", dir, stateDir).SyncAsync();   // not trashed: state of the first folder does not apply
        Assert.Equal(["a.m4a"], d.LiveNames.Take(1));
    }

    // Persistent note ids: a recording and its transcript are paired by the id on Drive, not by their names.

    static void SetNote(FakeDrive d, string id, string note) => d.Items[id] = d.Items[id] with { Meta = d.Items[id].Meta with { NoteId = note } };
    string[] LocalNames => Directory.GetFiles(dir).Select(Path.GetFileName).Order().OfType<string>().ToArray();

    [Fact] public async Task Existing_files_get_note_ids_from_their_names_without_being_renamed()
    {
        var d = new FakeDrive();
        d.Add(Titled, "recorded");
        d.Add("2026-12-21 0503 - Test.txt", "transcript", "text/plain");
        d.Add("2026-12-21 0600.m4a", "other");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal(d.NoteOf(Titled), d.NoteOf("2026-12-21 0503 - Test.txt"));
        Assert.NotEqual(d.NoteOf(Titled), d.NoteOf("2026-12-21 0600.m4a"));
        Assert.True(d.Items.Values.All(i => NoteIds.Valid(i.Meta.NoteId)));
        Assert.Empty(d.Renames);
        Assert.Equal(["2026-12-21 0503 - Test.m4a", "2026-12-21 0503 - Test.txt", "2026-12-21 0600.m4a"], d.LiveNames.ToArray());
        d.NoteIdWrites.Clear();
        Assert.False((await new DriveSync(d, "folder", dir, stateDir).SyncAsync()).Changed);
        Assert.Empty(d.NoteIdWrites);   // settled: nothing is written again
    }

    [Fact] public async Task Files_synced_before_note_ids_get_them_without_any_transfer()
    {
        var d = new FakeDrive();
        d.Add(Titled, "recorded");
        d.Add("2026-12-21 0503 - Test.txt", "transcript", "text/plain");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        foreach (var id in d.Items.Keys.ToList()) d.Items[id] = d.Items[id] with { Meta = d.Items[id].Meta with { NoteId = null } };   // as an older version left them
        var report = await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal((0, 0, 0), (report.Downloaded, report.Uploaded, report.Trashed));
        Assert.NotNull(d.NoteOf(Titled));
        Assert.Equal(d.NoteOf(Titled), d.NoteOf("2026-12-21 0503 - Test.txt"));
    }

    [Fact] public async Task A_new_note_is_uploaded_with_one_id_for_recording_and_transcript()
    {
        var d = new FakeDrive();
        File.WriteAllText(Path.Combine(dir, Titled), "recorded");
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503 - Test.txt"), "transcript");
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0600.m4a"), "other");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal(d.NoteOf(Titled), d.NoteOf("2026-12-21 0503 - Test.txt"));
        Assert.NotEqual(d.NoteOf(Titled), d.NoteOf("2026-12-21 0600.m4a"));
        Assert.Empty(d.NoteIdWrites);   // set with the upload, no extra request
    }

    [Fact] public async Task A_synced_transcript_follows_its_recording_renamed_on_another_device()
    {
        // Name-based pairing could only move a transcript that was not on Drive yet; the id also finds one that is.
        var d = new FakeDrive();
        var audio = d.Add(Old, "recorded");
        d.Add("2026-12-21 0503.txt", "transcript", "text/plain");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        ChangeOnDrive(d, audio, Titled);   // e.g. an older app version renamed only the recording
        var report = await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        string[] note = [Titled, "2026-12-21 0503 - Test.txt"];
        Assert.Equal(note, LocalNames);
        Assert.Equal(note, d.LiveNames.ToArray());
        Assert.Equal(1, report.Paired);
        Assert.Equal("transcript", File.ReadAllText(Path.Combine(dir, "2026-12-21 0503 - Test.txt")));
        Assert.False((await new DriveSync(d, "folder", dir, stateDir).SyncAsync()).Changed);
        Assert.False(File.Exists(Path.Combine(dir, ".replaced", "2026-12-21 0503 - Test.txt")));
    }

    [Fact] public async Task Titled_here_while_retitled_elsewhere_recording_and_synced_transcript_end_up_under_one_name()
    {
        var d = new FakeDrive();
        var audio = d.Add(Old, "recorded");
        d.Add("2026-12-21 0503.txt", "transcript", "text/plain");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.Move(Path.Combine(dir, Old), Path.Combine(dir, Titled));
        File.Move(Path.Combine(dir, "2026-12-21 0503.txt"), Path.Combine(dir, "2026-12-21 0503 - Test.txt"));
        ChangeOnDrive(d, audio, "2026-12-21 0503 - Other.m4a");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        string[] note = ["2026-12-21 0503 - Other.m4a", "2026-12-21 0503 - Other.txt"];
        Assert.Equal(note, LocalNames);
        Assert.Equal(note, d.LiveNames.ToArray());
        Assert.Equal(0, d.Items.Values.Count(i => i.Trashed));
        Assert.Equal(2, d.Items.Count);   // the transcript was renamed, not uploaded again
        Assert.Equal("transcript", File.ReadAllText(Path.Combine(dir, "2026-12-21 0503 - Other.txt")));
    }

    [Fact] public async Task A_transcript_does_not_take_its_recordings_name_when_another_file_has_it()
    {
        var d = new FakeDrive();
        var audio = d.Add(Old, "recorded");
        var text = d.Add("2026-12-21 0503.txt", "transcript", "text/plain");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        d.Add("2026-12-21 0503 - Test.txt", "another note's transcript", "text/plain");
        SetNote(d, d.Items.Keys.Last(), "someone-else");
        ChangeOnDrive(d, audio, Titled);
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("2026-12-21 0503.txt", d.Items[text].Meta.Name);
        Assert.Equal("transcript", File.ReadAllText(Path.Combine(dir, "2026-12-21 0503.txt")));
        Assert.Equal("another note's transcript", File.ReadAllText(Path.Combine(dir, "2026-12-21 0503 - Test.txt")));
    }

    [Fact] public async Task A_held_rename_does_not_move_the_transcript()
    {
        var d = new FakeDrive();
        var audio = d.Add(Old, "recorded");
        var text = d.Add("2026-12-21 0503.txt", "transcript", "text/plain");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.WriteAllText(Path.Combine(dir, Titled), "another recording");   // the Drive name is taken here
        ChangeOnDrive(d, audio, Titled);
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("2026-12-21 0503.txt", d.Items[text].Meta.Name);
        Assert.True(File.Exists(Path.Combine(dir, "2026-12-21 0503.txt")));
        Assert.Equal("recorded", File.ReadAllText(Path.Combine(dir, Old)));
    }

    // The untouched original of an edited recording is kept on Drive as a version of its file, so every device can restore it.

    sealed record Device(string Dir, string State, AudioEditHistory History, OriginalBackup Backup)
    {
        public static Device Make(string root, string name)
        {
            var d = Path.Combine(root, name);
            return new Device(Path.Combine(d, "audio"), Path.Combine(d, "state"), new AudioEditHistory(Path.Combine(d, "history")), new OriginalBackup(Path.Combine(d, "backup")));
        }
        public Task<DriveSyncReport> SyncAsync(IDriveApi api, bool backups = true) => new DriveSync(api, "folder", Dir, State, History, backups ? Backup : null).SyncAsync();
        public string PathOf(string name) => System.IO.Path.Combine(Dir, name);
        /// <summary>What normalizing does here: a backup of the original, the edited audio in its place.</summary>
        public void Edit(string name, string content)
        {
            var path = PathOf(name);
            var encoded = path + ".tmp.m4a";
            File.WriteAllText(encoded, content);
            History.Commit(path, encoded, normalized: true, trimmed: false, Backup.Backup(path));
        }
    }

    static string Sha(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [Fact] public async Task An_edit_keeps_the_original_on_Drive_and_another_device_can_restore_it()
    {
        var a = Device.Make(stateDir, "desktop"); var b = Device.Make(stateDir, "phone");
        var d = new FakeDrive { History = a.History };
        var id = d.Add("note.m4a", "original");
        await a.SyncAsync(d); await b.SyncAsync(d);
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d);
        var (file, rev) = Assert.Single(d.Kept);
        Assert.Equal(id, file);
        Assert.Equal("original", Encoding.UTF8.GetString(d.Revisions[(id, rev)]));
        Assert.Equal("normalized", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.Equal(rev, d.Items[id].Meta.OriginRevision);

        var report = await b.SyncAsync(d);
        Assert.Equal(1, report.Originals);
        var edit = b.History.Read(b.PathOf("note.m4a"))!;
        Assert.NotNull(edit.Original);
        Assert.Equal("original", File.ReadAllText(edit.Original!));
        b.History.Restore(b.PathOf("note.m4a"), edit);
        Assert.Equal("original", File.ReadAllText(b.PathOf("note.m4a")));
    }

    // The edit is not on Drive yet: the titled file there still holds the recording as it was made, and the upload of the edit keeps it.
    [Theory, InlineData(true, true), InlineData(true, false), InlineData(false, true), InlineData(false, false)]
    public async Task A_second_copy_of_a_recording_edited_here_goes_only_when_the_original_is_kept(bool onDrive, bool backups)
    {
        const string old = "2026-12-21 0503.m4a", titled = "2026-12-21 0503 - Test.m4a";
        var a = Device.Make(stateDir, "desktop");
        var d = new FakeDrive { History = a.History };
        var id = d.Add(titled, "original");
        await a.SyncAsync(d, backups);
        a.Edit(titled, "normalized");
        if (onDrive) d.Add(old, "original"); else File.WriteAllText(a.PathOf(old), "original");
        await a.SyncAsync(d, backups);
        Assert.Equal("normalized", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.Equal(backups ? [titled] : [titled, old], d.LiveNames.Order().ToArray());
        Assert.Equal(!backups, File.Exists(a.PathOf(old)));
        if (backups) Assert.Equal("original", Encoding.UTF8.GetString(d.Revisions[Assert.Single(d.Kept)]));
    }

    [Fact] public async Task The_original_is_fetched_only_once()
    {
        var a = Device.Make(stateDir, "desktop"); var b = Device.Make(stateDir, "phone");
        var d = new FakeDrive { History = a.History };
        d.Add("note.m4a", "original");
        await a.SyncAsync(d); await b.SyncAsync(d);
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d); await b.SyncAsync(d);
        foreach (var f in Directory.GetFiles(b.Backup.Folder)) File.Delete(f);   // the backup was pruned
        Assert.Equal(0, (await b.SyncAsync(d)).Originals);
        Assert.Empty(Directory.GetFiles(b.Backup.Folder));
        Assert.Single(d.Kept);   // and the second edit run of the desktop keeps nothing more
    }

    [Fact] public async Task A_recording_edited_before_its_first_upload_puts_its_original_up_first()
    {
        var a = Device.Make(stateDir, "phone"); var b = Device.Make(stateDir, "desktop");
        var d = new FakeDrive { History = a.History };
        Directory.CreateDirectory(a.Dir);
        File.WriteAllText(a.PathOf("note.m4a"), "original");
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d);
        var (id, rev) = Assert.Single(d.Kept);
        Assert.Equal("original", Encoding.UTF8.GetString(d.Revisions[(id, rev)]));
        Assert.Equal(["note.m4a"], d.LiveNames.ToArray());
        Assert.Equal("normalized", Encoding.UTF8.GetString(d.Items[id].Data));

        await b.SyncAsync(d);
        Assert.Equal("normalized", File.ReadAllText(b.PathOf("note.m4a")));
        Assert.Equal("original", File.ReadAllText(b.History.Read(b.PathOf("note.m4a"))!.Original!));
    }

    [Fact] public async Task Without_backups_nothing_is_kept_or_fetched()
    {
        var a = Device.Make(stateDir, "desktop"); var b = Device.Make(stateDir, "phone");
        var d = new FakeDrive { History = a.History };
        d.Add("note.m4a", "original");
        await a.SyncAsync(d, backups: false); await b.SyncAsync(d);
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d, backups: false);
        Assert.Empty(d.Kept);
        Assert.Equal(0, (await b.SyncAsync(d)).Originals);
    }

    [Fact] public async Task A_kept_version_that_is_not_the_original_is_not_used()
    {
        var a = Device.Make(stateDir, "desktop"); var b = Device.Make(stateDir, "phone");
        var d = new FakeDrive { History = a.History };
        var id = d.Add("note.m4a", "original");
        await a.SyncAsync(d); await b.SyncAsync(d);
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d);
        d.Revisions[d.Kept[0]] = Encoding.UTF8.GetBytes("something else");
        Assert.Equal(0, (await b.SyncAsync(d)).Originals);
        Assert.Null(b.History.Read(b.PathOf("note.m4a"))!.Original);
        Assert.Empty(Directory.GetFiles(b.Backup.Folder));
        Assert.Equal(Sha("original"), d.Items[id].Meta.AudioOrigin);
    }

    [Fact] public async Task A_second_edit_keeps_the_same_original()
    {
        var a = Device.Make(stateDir, "desktop");
        var d = new FakeDrive { History = a.History };
        d.Add("note.m4a", "original");
        await a.SyncAsync(d);
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d);
        var encoded = a.PathOf("note.m4a") + ".tmp.m4a";
        File.WriteAllText(encoded, "normalized and trimmed");
        a.History.Commit(a.PathOf("note.m4a"), encoded, normalized: true, trimmed: true, backup: null);
        await a.SyncAsync(d);
        Assert.Single(d.Kept);
    }

    // Review of 214777b.

    [Fact] public async Task An_upload_cut_short_after_the_original_resumes_with_the_edit()
    {
        var a = Device.Make(stateDir, "phone");
        var d = new FakeDrive { History = a.History, FailUpdateAt = 1 };
        Directory.CreateDirectory(a.Dir);
        File.WriteAllText(a.PathOf("note.m4a"), "original");
        a.Edit("note.m4a", "normalized");
        await Assert.ThrowsAsync<IOException>(() => a.SyncAsync(d));   // the original is up, the edit is not
        Assert.Equal("original", Encoding.UTF8.GetString(d.Items.Values.Single().Data));
        var only = d.Items.Keys.Single();
        d.Items[only] = d.Items[only] with { Meta = d.Items[only].Meta with { Modified = DateTime.UtcNow.AddMinutes(5) } };   // uploaded after the edit
        await a.SyncAsync(d);
        Assert.Equal("normalized", File.ReadAllText(a.PathOf("note.m4a")));
        Assert.Equal("normalized", Encoding.UTF8.GetString(d.Items.Values.Single().Data));
        Assert.False(Directory.Exists(Path.Combine(a.Dir, ".replaced")));
        Assert.Single(d.Kept);
    }

    [Fact] public async Task An_update_that_stops_between_original_and_edit_does_not_roll_the_edit_back()
    {
        var a = Device.Make(stateDir, "desktop");
        var d = new FakeDrive { History = a.History };
        var id = d.Add("note.m4a", "original");
        await a.SyncAsync(d, backups: false);
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d, backups: false);
        var encoded = a.PathOf("note.m4a") + ".tmp.m4a";
        File.WriteAllText(encoded, "normalized and trimmed");
        a.History.Commit(a.PathOf("note.m4a"), encoded, normalized: true, trimmed: true, backup: null);
        d.FailUpdateAt = 3;   // upload 1 was the first edit; now the original goes up (2) and the edit (3) fails
        await Assert.ThrowsAsync<IOException>(() => a.SyncAsync(d));
        Assert.Equal("original", Encoding.UTF8.GetString(d.Items[id].Data));
        d.Items[id] = d.Items[id] with { Meta = d.Items[id].Meta with { Modified = DateTime.UtcNow.AddMinutes(5) } };   // newer than the edit here
        d.FailUpdateAt = 0;
        await a.SyncAsync(d);
        Assert.Equal("normalized and trimmed", File.ReadAllText(a.PathOf("note.m4a")));
        Assert.Equal("normalized and trimmed", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.False(Directory.Exists(Path.Combine(a.Dir, ".replaced")));
        Assert.Equal("original", Encoding.UTF8.GetString(d.Revisions[d.Kept.Single()]));
        d.Put(id, "note.m4a", "original", "audio/mp4");   // restored on another device: a real change now, not the cut-short upload any more
        d.Items[id] = d.Items[id] with { Meta = d.Items[id].Meta with { Modified = DateTime.UtcNow.AddMinutes(10) } };
        await a.SyncAsync(d);
        Assert.Equal("original", File.ReadAllText(a.PathOf("note.m4a")));
    }

    [Fact] public async Task Another_recording_under_the_same_name_gets_its_own_kept_original()
    {
        var a = Device.Make(stateDir, "desktop"); var b = Device.Make(stateDir, "phone");
        var d = new FakeDrive { History = a.History };
        var id = d.Add("note.m4a", "original");
        await a.SyncAsync(d); await b.SyncAsync(d);
        a.Edit("note.m4a", "normalized");
        await a.SyncAsync(d); await b.SyncAsync(d);
        File.WriteAllText(a.PathOf("note.m4a"), "another recording");   // replaced under the same name
        a.Edit("note.m4a", "another, normalized");
        await a.SyncAsync(d);
        Assert.Equal(2, d.Kept.Count);
        Assert.Equal(Sha("another recording"), d.Items[id].Meta.OriginRevisionFor);
        Assert.Equal(1, (await b.SyncAsync(d)).Originals);
        Assert.Equal("another recording", File.ReadAllText(b.History.Read(b.PathOf("note.m4a"))!.Original!));
    }

}

public class DriveClientTests
{
    [Fact] public void The_edit_time_counts_only_for_the_content_it_was_uploaded_with()
    {
        static DriveFile File(string properties, string size = "4", string modified = "2026-12-24T12:00:00.000Z") => DriveClient.Parse(System.Text.Json.JsonDocument.Parse(
            "{\"id\":\"x\",\"name\":\"a.txt\",\"size\":\"" + size + "\",\"modifiedTime\":\"" + modified + "\",\"properties\":{" + properties + "}}").RootElement);
        var edited = new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal("1798106400000|4", DriveFile.EditedValue(edited, 4));
        Assert.Equal(edited, File("\"jotterEdited\":\"1798106400000|4\"").Edited);
        Assert.Null(File("\"jotterRead\":\"1\"").Edited);                                   // an upload by a version that does not record it
        Assert.Null(File("\"jotterEdited\":\"1798106400000|4\"", size: "5").Edited);         // the content was replaced since, the property was left behind
        Assert.Null(File("\"jotterEdited\":\"yesterday|4\"").Edited);
        Assert.Null(File("\"jotterEdited\":\"1798106400000\"").Edited);
        Assert.Null(File("\"jotterEdited\":\"-5|4\"").Edited);
        // A device clock that runs ahead cannot claim an edit after the upload itself.
        Assert.Equal(new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc), File("\"jotterEdited\":\"1798106400000|4\"", modified: "2026-12-24T09:00:00.000Z").Edited);
    }

    [Fact] public async Task Audio_upload_and_restore_only_patch_the_audio_properties()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-upload-");
        try
        {
            var history = new AudioEditHistory(dir.FullName);
            var path = Path.Combine(dir.FullName, "note.wav");
            var encoded = Path.Combine(dir.FullName, "edited.wav");
            File.WriteAllText(path, "original");
            File.WriteAllText(encoded, "edited");
            history.Commit(path, encoded, true, true, new OriginalBackup(Path.Combine(dir.FullName, "backup")).Backup(path));
            var mark = history.ExportMark(path)?.Mark;
            var properties = new List<string?>();
            var origins = new List<string?>();
            var h = new Handler(req =>
            {
                if (req.Method == HttpMethod.Put) return Json("""{"id":"f","name":"note.wav","properties":{"jotterRead":"1"}}""");
                var json = System.Text.Json.JsonDocument.Parse(req.Content!.ReadAsStream());
                var sent = json.RootElement.GetProperty("properties");
                Assert.Equal(new[] { "jotterAudio", "jotterEdited", "jotterOrigin" }, sent.EnumerateObject().Select(p => p.Name).Order());   // never the read mark
                properties.Add(sent.GetProperty("jotterAudio").GetString());
                origins.Add(sent.GetProperty("jotterOrigin").GetString());
                var response = Json("{}");
                response.Headers.Location = new Uri("https://example.invalid/upload");
                return response;
            });
            var client = new DriveClient(_ => Task.FromResult("token"), new HttpClient(h)) { AudioHistory = history };
            await client.CreateAsync("folder", "note.wav", path);
            await client.UpdateContentAsync("f", path);
            history.Restore(path, history.Read(path)!);
            Assert.True((await client.UpdateContentAsync("f", path)).Read);
            Assert.Equal(new string?[] { mark, mark, null }, properties);
            // The digest of the original travels along, so the computer that keeps the copy finds it again; a restored original has neither.
            var origin = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("original")));
            Assert.Equal(new string?[] { origin, origin, null }, origins);
        }
        finally { dir.Delete(true); }
    }

    [Fact] public async Task The_note_id_is_uploaded_set_and_read()
    {
        var bodies = new List<string>();
        var h = new Handler(req =>
        {
            if (req.Method == HttpMethod.Put) return Json("""{"id":"f","name":"note.txt","properties":{"jotterNote":"N-1"}}""");
            bodies.Add(req.Content!.ReadAsStringAsync().Result);
            var response = Json("""{"id":"f"}""");
            response.Headers.Location = new Uri("https://example.invalid/upload");
            return response;
        });
        var dir = Directory.CreateTempSubdirectory("jotter-note-");
        try
        {
            var path = Path.Combine(dir.FullName, "note.txt");
            File.WriteAllText(path, "text");
            var client = new DriveClient(_ => Task.FromResult("token"), new HttpClient(h));
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc));
            Assert.Equal("N-1", (await client.CreateAsync("folder", "note.txt", path, "N-1")).NoteId);
            // Every upload says when the file was changed here and how large it is (see DriveFile.EditedProperty).
            Assert.Contains("\"properties\":{\"jotterNote\":\"N-1\",\"jotterEdited\":\"1798106400000|4\"}", bodies[0]);
            await client.UpdateContentAsync("f", path);
            Assert.Equal("{\"properties\":{\"jotterEdited\":\"1798106400000|4\"}}", bodies[1]);
            bodies.RemoveAt(1);
            // The recording date goes up with a new file only; new content (above) never touches it.
            await client.CreateAsync("folder", "note.txt", path, "N-1", "2026-12-21T05:03");
            Assert.Contains("\"jotterNote\":\"N-1\",\"jotterRecorded\":\"2026-12-21T05:03\"", bodies[1]);
            bodies.RemoveAt(1);
            await client.SetNoteIdAsync("f", "N-2");
            Assert.Equal("""{"properties":{"jotterNote":"N-2"}}""", bodies[1]);   // only the id, never the other properties
        }
        finally { dir.Delete(true); }
        var parsed = DriveClient.Parse(System.Text.Json.JsonDocument.Parse("""{"id":"x","name":"a.m4a","properties":{"jotterNote":"bad id!","jotterRecorded":"later format"}}""").RootElement);
        Assert.Null(parsed.NoteId);   // an id that is not plain is ignored
        Assert.Equal("later format", parsed.Recorded);   // kept as it is, so that nothing writes over it
    }

    [Fact] public async Task The_original_version_is_kept_forever_named_and_downloaded()
    {
        var requests = new List<string>();
        var h = new Handler(req =>
        {
            requests.Add(req.Method + " " + req.RequestUri!.AbsolutePath + " " + (req.Content?.ReadAsStringAsync().Result ?? ""));
            return req.RequestUri!.Query.Contains("alt=media") ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("original") } : Json("""{"id":"f"}""");
        });
        var client = new DriveClient(_ => Task.FromResult("token"), new HttpClient(h), "https://drive.test");
        await client.KeepOriginalAsync("f", "R1", new string('a', 64));
        Assert.Equal("PATCH /drive/v3/files/f/revisions/R1 {\"keepForever\":true}", requests[0]);
        Assert.Equal("PATCH /drive/v3/files/f {\"properties\":{\"jotterOriginRev\":\"R1\",\"jotterOriginSha\":\"" + new string('A', 64) + "\"}}", requests[1]);
        var dir = Directory.CreateTempSubdirectory("jotter-rev-");
        try
        {
            await client.DownloadRevisionAsync("f", "R1", Path.Combine(dir.FullName, "o.m4a"));
            Assert.Equal("original", File.ReadAllText(Path.Combine(dir.FullName, "o.m4a")));
            Assert.StartsWith("GET /drive/v3/files/f/revisions/R1", requests[2]);
        }
        finally { dir.Delete(true); }
        var parsed = DriveClient.Parse(System.Text.Json.JsonDocument.Parse("""{"id":"x","name":"a.m4a","sha256Checksum":"ab","headRevisionId":"R2","properties":{"jotterOriginRev":"R1"}}""").RootElement);
        Assert.Equal(("AB", "R2", "R1"), (parsed.Sha256, parsed.HeadRevision, parsed.OriginRevision));
        Assert.Null(DriveClient.Parse(System.Text.Json.JsonDocument.Parse("""{"id":"x","name":"a.m4a","properties":{"jotterOriginRev":"../x?y"}}""").RootElement).OriginRevision);
    }

    sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public readonly List<string> Urls = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Urls.Add(r.Method + " " + r.RequestUri); return Task.FromResult(f(r)); }
    }
    static HttpResponseMessage Json(string body, HttpStatusCode c = HttpStatusCode.OK) => new(c) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    const string FolderJson = """{"id":"F1","name":"Jotter","mimeType":"application/vnd.google-apps.folder","createdTime":"2026-12-03T05:05:00Z","modifiedTime":"2026-12-03T05:05:00Z"}""";

    [Fact] public async Task A_transcript_is_sent_as_html_to_become_a_Google_Doc()
    {
        var bodies = new List<string>();
        var h = new Handler(r =>
        {
            bodies.Add(r.Content!.Headers.ContentType!.MediaType + "\n" + r.Content.ReadAsStringAsync().Result);
            return Json("""{"id":"D1","name":"Milk","mimeType":"application/vnd.google-apps.document","properties":{"jotterNote":"n1","jotterDocOf":"aa"}}""");
        });
        var api = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h));
        var doc = await api.WriteDocAsync(null, "DOCS", "Milk", "<p>x</p>", "n1", "aa");
        Assert.Equal(("n1", "aa", true), (doc.NoteId, doc.DocOf, doc.IsGoogleDoc));
        await api.WriteDocAsync("D1", "DOCS", "Milk", "<p>y</p>", "n1", "bb");
        Assert.StartsWith("POST https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart", h.Urls[0]);
        Assert.StartsWith("PATCH https://www.googleapis.com/upload/drive/v3/files/D1?uploadType=multipart", h.Urls[1]);
        Assert.StartsWith("multipart/related", bodies[0]);
        Assert.Contains("\"parents\":[\"DOCS\"]", bodies[0]);
        Assert.Contains("\"mimeType\":\"application/vnd.google-apps.document\"", bodies[0]);
        Assert.Contains("<p>x</p>", bodies[0]);
        Assert.DoesNotContain("parents", bodies[1]);
        Assert.Equal(2, api.Writes);
    }

    [Fact] public async Task Jotter_folder_is_reused_when_it_exists()
    {
        var h = new Handler(_ => Json("{\"files\":[" + FolderJson + "]}"));
        var f = await new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h)).FindOrCreateRootFolderAsync("Jotter");
        Assert.Equal("F1", f.Id);
        Assert.Single(h.Urls);
        Assert.Contains("GET", h.Urls[0]);
        Assert.Contains("%27root%27", h.Urls[0]);
    }

    [Fact] public async Task Jotter_folder_is_created_in_My_Drive_when_missing()
    {
        var h = new Handler(r => r.Method == HttpMethod.Get ? Json("""{"files":[]}""") : Json(FolderJson));
        var f = await new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h)).FindOrCreateRootFolderAsync("Jotter");
        Assert.Equal("F1", f.Id);
        Assert.Equal(2, h.Urls.Count);
        Assert.StartsWith("POST", h.Urls[1]);
    }

    [Fact] public void Only_the_drive_file_scope_is_requested() =>
        Assert.Equal("https://www.googleapis.com/auth/drive.file", GoogleAuth.Scope);

    [Fact] public async Task List_follows_pages_and_parses_files()
    {
        var h = new Handler(r => r.RequestUri!.Query.Contains("pageToken")
            ? Json("""{"files":[{"id":"2","name":"b.txt","mimeType":"text/plain","size":"5","createdTime":"2026-12-03T05:05:00Z","modifiedTime":"2026-12-03T05:06:00Z"}]}""")
            : Json("""{"nextPageToken":"p2","files":[{"id":"1","name":"a.m4a","mimeType":"audio/mp4","size":"10","md5Checksum":"abc","createdTime":"2026-12-03T05:05:00Z","modifiedTime":"2026-12-03T05:05:00Z"}]}"""));
        var c = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h));
        var files = await c.ListAsync("F");
        Assert.Equal(["a.m4a", "b.txt"], files.Select(f => f.Name));
        Assert.Equal(10, files[0].Size); Assert.Equal("abc", files[0].Md5);
        Assert.Equal(2, h.Urls.Count);
        Assert.Contains("in parents", h.Urls[0]);
    }

    [Fact] public async Task Asking_for_changes_is_one_small_request_and_only_no_change_at_all_counts_as_unchanged()
    {
        var answer = """{"changes":[],"newStartPageToken":"t2"}""";
        var h = new Handler(r => r.RequestUri!.AbsolutePath.EndsWith("/startPageToken") ? Json("""{"startPageToken":"t1"}""") : Json(answer));
        var c = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h));
        Assert.Equal("t1", await c.StartPageTokenAsync());
        Assert.Equal((false, "t2"), await c.ChangedSinceAsync("t1"));
        Assert.Contains("/drive/v3/changes?pageToken=t1&pageSize=1&", h.Urls[1]);
        Assert.Contains("includeRemoved=true", h.Urls[1]);
        answer = """{"changes":[{"fileId":"x"}],"newStartPageToken":"t3"}""";
        Assert.Equal((true, null), await c.ChangedSinceAsync("t2"));
        answer = """{"changes":[],"nextPageToken":"more"}""";   // an empty page with more to come is a change
        Assert.Equal((true, null), await c.ChangedSinceAsync("t2"));
        answer = "{}";   // no marker for the next question: nothing to go on
        Assert.Equal((true, null), await c.ChangedSinceAsync("t2"));
        Assert.Equal(0, c.Writes);
    }

    [Fact] public async Task The_client_counts_what_it_changes_on_drive_not_what_it_reads()
    {
        var h = new Handler(r => r.Method == HttpMethod.Get ? Json("""{"files":[]}""") : Json("""{"id":"1","name":"n","mimeType":"text/plain","createdTime":"2026-12-03T05:05:00Z","modifiedTime":"2026-12-03T05:05:00Z"}"""));
        var c = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h));
        await c.ListAsync("F");
        Assert.Equal(0, c.Writes);
        await c.MarkReadAsync("1"); await c.TrashAsync("1");
        Assert.Equal(2, c.Writes);
    }

    [Fact] public async Task Trash_sends_trashed_true_and_never_deletes()
    {
        var h = new Handler(_ => Json("""{"id":"1"}"""));
        await new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h)).TrashAsync("1");
        Assert.Single(h.Urls);
        Assert.StartsWith("PATCH ", h.Urls[0]);
    }

    [Fact] public async Task Api_errors_become_readable_exceptions()
    {
        var h = new Handler(_ => Json("""{"error":{"message":"File not found: x"}}""", HttpStatusCode.NotFound));
        var ex = await Assert.ThrowsAsync<IOException>(() => new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h)).ListAsync("x"));
        Assert.Contains("File not found", ex.Message);
    }

    [Fact] public async Task Unauthorized_is_an_auth_error()
    {
        var h = new Handler(_ => Json("""{"error":{"message":"Invalid Credentials"}}""", HttpStatusCode.Unauthorized));
        await Assert.ThrowsAsync<DriveAuthException>(() => new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h)).ListAsync("x"));
    }

    [Fact] public async Task A_refused_access_token_is_replaced_once_before_it_counts_as_signed_out()
    {
        var token = "old";
        var asked = new List<string>();
        var h = new Handler(r => r.Headers.Authorization!.Parameter == "new" ? Json("""{"files":[]}""") : Json("""{"error":{"message":"Invalid Credentials"}}""", HttpStatusCode.Unauthorized));
        var c = new DriveClient(_ => { asked.Add(token); return Task.FromResult(token); }, new HttpClient(h)) { TokenRejected = refused => { Assert.Equal("old", refused); token = "new"; } };
        Assert.Empty(await c.ListAsync("x"));
        Assert.Equal(["old", "new"], asked);

        // A new token that is refused as well is a real "signed out": no third try.
        var never = new Handler(_ => Json("""{"error":{"message":"Invalid Credentials"}}""", HttpStatusCode.Unauthorized));
        var ex = await Assert.ThrowsAsync<DriveAuthException>(() => new DriveClient(_ => Task.FromResult("tok"), new HttpClient(never)) { TokenRejected = _ => { } }.ListAsync("x"));
        Assert.True(ex.SignInExpired);
        Assert.Equal(2, never.Urls.Count);
    }

    [Fact] public async Task Download_never_leaves_a_partial_file_under_the_real_name()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-dl").FullName;
        try
        {
            var h = new Handler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") });
            var c = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h)) { RetryPause = TimeSpan.FromMilliseconds(1) };
            await Assert.ThrowsAsync<IOException>(() => c.DownloadAsync("1", Path.Combine(dir, "a.m4a")));
            Assert.Equal(4, h.Urls.Count);   // a server hiccup is tried again three times
            Assert.Empty(Directory.EnumerateFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>A line that went quiet in the middle of a download: reads never come back.</summary>
    sealed class SilentStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) { await Task.Delay(Timeout.Infinite, ct); return 0; }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact] public async Task A_download_that_goes_quiet_ends_instead_of_holding_the_sync_for_good()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-dl").FullName;
        try
        {
            var h = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SilentStream()) });
            var c = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h)) { StallLimit = TimeSpan.FromMilliseconds(200) };
            var download = c.DownloadAsync("1", Path.Combine(dir, "a.m4a"));
            Assert.Same(download, await Task.WhenAny(download, Task.Delay(TimeSpan.FromSeconds(30))));
            // The same kind of failure as a request that ran out of time: no "Stop" by the user, and nothing is left behind.
            var ex = await Assert.ThrowsAsync<TaskCanceledException>(() => download);
            Assert.IsType<TimeoutException>(ex.InnerException);
            Assert.Empty(Directory.EnumerateFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact] public async Task Stop_ends_a_quiet_download_as_a_stop()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-dl").FullName;
        try
        {
            var h = new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SilentStream()) });
            var c = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h));
            using var stop = new CancellationTokenSource(200);
            var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.DownloadAsync("1", Path.Combine(dir, "a.m4a"), stop.Token));
            Assert.IsNotType<TimeoutException>(ex.InnerException);
            Assert.Empty(Directory.EnumerateFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact] public void A_larger_upload_gets_more_time()
    {
        Assert.Equal(TimeSpan.FromMinutes(10), DriveClient.UploadLimit(0));
        Assert.Equal(TimeSpan.FromMinutes(11), DriveClient.UploadLimit(1));
        Assert.Equal(TimeSpan.FromMinutes(40), DriveClient.UploadLimit(60L * 1024 * 1024));   // an hour of speech: no longer cut off after ten minutes
    }
}

public class GoogleAuthTests
{
    [Fact] public void The_sign_in_is_kept_between_syncs_until_the_credentials_change()
    {
        var first = GoogleAuth.For("c", "s", "refresh-1");
        Assert.Same(first, GoogleAuth.For("c", "s", "refresh-1"));   // so its access token is asked for once an hour, not at every sync
        var again = GoogleAuth.For("c", "s", "refresh-2");            // signed in again: nothing of the old sign-in is used
        Assert.NotSame(first, again);
        Assert.Equal("refresh-2", again.RefreshToken);
        Assert.NotSame(first, GoogleAuth.For("c", "s", "refresh-1"));
    }

    [Fact] public async Task Two_callers_at_once_fetch_one_access_token()
    {
        var gate = new TaskCompletionSource();
        var calls = 0;
        var h = new SlowTokenHandler(async () => { Interlocked.Increment(ref calls); await gate.Task; return new(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"A","expires_in":3600}""") }; });
        var a = new GoogleAuth("c", "s", "refresh", new HttpClient(h));
        var one = a.GetAccessTokenAsync();
        var two = a.GetAccessTokenAsync();
        gate.SetResult();
        Assert.Equal(("A", "A"), (await one, await two));
        Assert.Equal(1, calls);
    }

    sealed class SlowTokenHandler(Func<Task<HttpResponseMessage>> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => f();
    }

    [Fact] public void Pkce_challenge_is_the_sha256_of_the_verifier()
    {
        var (v, c) = GoogleAuth.NewPkce();
        Assert.Equal(GoogleAuth.Base64Url(System.Security.Cryptography.SHA256.HashData(Encoding.ASCII.GetBytes(v))), c);
        Assert.True(v.Length >= 43 && !v.Contains('=') && !v.Contains('+') && !v.Contains('/'));
    }

    [Fact] public void Auth_url_asks_for_offline_access_with_pkce_and_loopback()
    {
        var url = GoogleAuth.BuildAuthUrl("cid", "http://127.0.0.1:5555/", "chal", "st");
        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", url);
        Assert.Contains("client_id=cid", url); Assert.Contains("access_type=offline", url);
        Assert.Contains("code_challenge_method=S256", url);
        Assert.Contains(Uri.EscapeDataString("http://127.0.0.1:5555/"), url);
        Assert.Contains(Uri.EscapeDataString("https://www.googleapis.com/auth/drive"), url);
    }

    sealed class TokenHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Calls++; return Task.FromResult(f(r)); }
    }

    [Fact] public async Task Access_token_is_cached_until_it_expires()
    {
        var h = new TokenHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent("""{"access_token":"A","expires_in":3600}""") });
        var a = new GoogleAuth("c", "s", "refresh", new HttpClient(h));
        Assert.Equal("A", await a.GetAccessTokenAsync());
        Assert.Equal("A", await a.GetAccessTokenAsync());
        Assert.Equal(1, h.Calls);
    }

    [Fact] public async Task A_forgotten_access_token_is_fetched_again()
    {
        var n = 0;
        var h = new TokenHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent($$"""{"access_token":"A{{++n}}","expires_in":3600}""") });
        var a = new GoogleAuth("c", "s", "refresh", new HttpClient(h));
        var first = await a.GetAccessTokenAsync();
        a.Forget("another token");   // not the one in use: it stays
        Assert.Equal("A1", await a.GetAccessTokenAsync());
        a.Forget(first);
        Assert.Equal("A2", await a.GetAccessTokenAsync());
        Assert.Equal(2, h.Calls);
    }

    [Fact] public async Task Revoked_refresh_token_asks_for_a_new_sign_in()
    {
        var h = new TokenHandler(_ => new(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""") });
        var ex = await Assert.ThrowsAsync<DriveAuthException>(() => new GoogleAuth("c", "s", "refresh", new HttpClient(h)).GetAccessTokenAsync());
        Assert.Contains("sign in again", ex.Message);
    }

    [Fact] public async Task Without_sign_in_there_is_no_token()
    {
        await Assert.ThrowsAsync<DriveAuthException>(() => new GoogleAuth("c", "s").GetAccessTokenAsync());
    }
}

public class GoogleClientConfigTests
{
    [Fact] public void Reads_the_file_that_google_cloud_offers_for_download()
    {
        var (id, sec) = GoogleClientConfig.Parse("""{"installed":{"client_id":"abc.apps.googleusercontent.com","client_secret":"GOCSPX-xyz","redirect_uris":["http://localhost"]}}""");
        Assert.Equal("abc.apps.googleusercontent.com", id); Assert.Equal("GOCSPX-xyz", sec);
    }

    [Fact] public void Reads_the_simple_format()
    {
        var (id, sec) = GoogleClientConfig.Parse("""{"clientId":" a ","clientSecret":"b"}""");
        Assert.Equal(("a", "b"), (id, sec));
    }

    [Theory] [InlineData("not json")] [InlineData("{}")] [InlineData("""{"installed":{}}""")]
    public void Anything_else_gives_empty(string json) => Assert.Equal(("", ""), GoogleClientConfig.Parse(json));

    [Fact] public void Loads_google_client_json_from_a_folder()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-gc").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, GoogleClientConfig.FileName), """{"clientId":"i","clientSecret":"s"}""");
            Assert.Equal(("i", "s"), GoogleClientConfig.Load(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class DriveMirrorTests
{
    [Theory]
    [InlineData(@"C:\Users\x\Documents\Google Drive\Easy Voice Recorder", true)]
    [InlineData(@"G:\My Drive\Audio", true)]
    [InlineData(@"G:\Meine Ablage", true)]
    [InlineData(@"D:\Audio Notes", false)]
    [InlineData("", false)]
    public void Drive_for_desktop_folders_are_recognized(string path, bool expected) => Assert.Equal(expected, DriveMirror.IsInside(path));
}

public class DriveImportTests
{
    sealed class FakeApi : IDriveApi
    {
        public List<DriveFile> Remote = [];
        public List<string> Created = [];
        public Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default) => Task.FromResult(Remote.ToList());
        public Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default) { File.WriteAllText(destPath, "remote"); return Task.CompletedTask; }
        public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, string? recorded = null, CancellationToken ct = default)
        {
            Created.Add(name);
            var f = new DriveFile("id-" + name, name, "audio/mp4", new FileInfo(localPath).Length, "", DateTime.UtcNow, DateTime.UtcNow) { NoteId = noteId };
            Remote.Add(f);
            return Task.FromResult(f);
        }
        public Task<DriveFile> UpdateContentAsync(string fileId, string localPath, CancellationToken ct = default) => Task.FromResult(Remote.First(r => r.Id == fileId));
        public Task<DriveFile> RenameAsync(string fileId, string newName, CancellationToken ct = default) { var i = Remote.FindIndex(r => r.Id == fileId); Remote[i] = Remote[i] with { Name = newName }; return Task.FromResult(Remote[i]); }
        public Task TrashAsync(string fileId, CancellationToken ct = default) { Remote.RemoveAll(r => r.Id == fileId); return Task.CompletedTask; }
        public Task MarkReadAsync(string fileId, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetNoteIdAsync(string fileId, string noteId, CancellationToken ct = default)
        {
            var i = Remote.FindIndex(r => r.Id == fileId); Remote[i] = Remote[i] with { NoteId = noteId }; return Task.CompletedTask;
        }
        public Task KeepOriginalAsync(string fileId, string revisionId, string originSha256, CancellationToken ct = default) => Task.CompletedTask;
        public Task DownloadRevisionAsync(string fileId, string revisionId, string destPath, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact] public async Task Existing_local_recordings_are_imported_once_and_not_duplicated()
    {
        var root = Directory.CreateTempSubdirectory("jotter-import-");
        try
        {
            var dir = root.CreateSubdirectory("audio").FullName;
            var st = root.CreateSubdirectory("state").FullName;
            File.WriteAllText(Path.Combine(dir, "2026-12-03 0505 Title.m4a"), "audio");
            File.WriteAllText(Path.Combine(dir, "2026-12-03 0505 Title.txt"), "text");
            var api = new FakeApi();
            var first = await new DriveSync(api, "F", dir, st).SyncAsync();
            Assert.Equal(2, first.Uploaded);
            var second = await new DriveSync(api, "F", dir, st).SyncAsync();
            Assert.False(second.Changed);
            Assert.Equal(2, api.Created.Count);
            Assert.True(File.Exists(Path.Combine(dir, "2026-12-03 0505 Title.m4a")));
        }
        finally { root.Delete(recursive: true); }
    }
}

public class GoogleClientBuiltInTests
{
    [Fact]
    public void Built_in_client_is_consistent_and_not_plain_text()
    {
        // Without google-client.json at build time (CI) there is no built-in client; with it, it must decode to an id and a secret.
        var (id, secret) = GoogleClientConfig.Load(Path.Combine(Path.GetTempPath(), "jotter-no-such-dir"));
        if (id.Length == 0) { Assert.Equal("", secret); return; }
        Assert.EndsWith(".apps.googleusercontent.com", id);
        Assert.NotEmpty(secret);
        Assert.DoesNotContain(id, System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(typeof(GoogleClientConfig).Assembly.Location)));
    }
}

public class DriveTokenClientTests
{
    static DriveSettings Signed(string tokenClient = "", string clientId = "mine.apps.googleusercontent.com")
    {
        var d = new DriveSettings { Enabled = true, ClientId = clientId, RefreshTokenProtected = "tok", TokenClientId = tokenClient, FolderId = "f", FolderPath = "p", AccountHint = "a@b" };
        return d;
    }

    [Fact]
    public void Token_of_the_same_client_stays()
    {
        var d = Signed("mine.apps.googleusercontent.com");
        Assert.False(d.ReconcileClient());
        Assert.True(d.SignedIn); Assert.False(d.ReauthNeeded); Assert.Equal("f", d.FolderId);
    }

    sealed class Readable(bool ok) : ISecretStore
    {
        public string Protect(string plain) => plain;
        public string Unprotect(string protectedValue) => ok ? protectedValue : "";
    }

    [Fact]
    public void A_stored_token_that_cannot_be_decrypted_is_shown_as_expired()
    {
        var d = Signed("mine.apps.googleusercontent.com");
        Assert.True(d.DropUnreadableToken(new Readable(false)));
        Assert.False(d.SignedIn); Assert.True(d.ReauthNeeded); Assert.False(d.ReauthNoticed);
        Assert.Equal("f", d.FolderId);   // the folder stays: the same one is used after signing in again
        Assert.False(d.DropUnreadableToken(new Readable(false)));   // nothing left to drop
    }

    [Fact]
    public void Without_a_platform_store_the_sign_in_is_left_alone()
    {
        var d = Signed("mine.apps.googleusercontent.com");
        Assert.False(d.DropUnreadableToken(new UnavailableSecretStore()));   // e.g. the Avalonia app on the same settings: it cannot judge
        Assert.True(d.SignedIn); Assert.False(d.ReauthNeeded);
    }

    [Fact]
    public void A_readable_token_stays()
    {
        var d = Signed("mine.apps.googleusercontent.com");
        Assert.False(d.DropUnreadableToken(new Readable(true)));
        Assert.True(d.SignedIn); Assert.False(d.ReauthNeeded);
    }

    [Fact]
    public void Token_of_another_client_is_dropped_and_flagged()
    {
        var d = Signed("old.apps.googleusercontent.com");
        Assert.True(d.ReconcileClient());
        Assert.False(d.SignedIn); Assert.True(d.ReauthNeeded); Assert.False(d.ReauthNoticed);
        Assert.Equal("", d.FolderId); Assert.Equal("", d.AccountHint);
    }

    [Fact]
    public void Token_without_client_id_belongs_to_the_old_built_in_client_or_the_own_one()
    {
        var own = Signed("", "mine.apps.googleusercontent.com");
        Assert.True(own.ReconcileClient() == false && own.SignedIn && own.TokenClientId == "mine.apps.googleusercontent.com");
        var builtIn = Signed("", "");   // built-in client in use (new one, if compiled in)
        if (builtIn.EffectiveClientId.Length > 0 && builtIn.EffectiveClientId != DriveSettings.LegacyBuiltInClientId)
        {
            Assert.True(builtIn.ReconcileClient());
            Assert.False(builtIn.SignedIn); Assert.True(builtIn.ReauthNeeded);
        }
    }

    [Fact]
    public void Expired_keeps_the_folder_and_signing_in_clears_the_flag()
    {
        var d = Signed("mine.apps.googleusercontent.com");
        d.MarkExpired();
        Assert.False(d.SignedIn); Assert.True(d.ReauthNeeded); Assert.Equal("f", d.FolderId);
        d.MarkSignedIn("mine.apps.googleusercontent.com");
        Assert.False(d.ReauthNeeded);
    }
}
