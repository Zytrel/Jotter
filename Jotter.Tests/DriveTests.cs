using System.Net;
using System.Text;
using Jotter.Core;
using Xunit;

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

        public Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default) =>
            Task.FromResult(Items.Values.Where(i => !i.Trashed).Select(i => i.Meta).ToList());
        public Action? DuringDownload, AfterUpload;
        public Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default)
        {
            DuringDownload?.Invoke();
            File.WriteAllBytes(destPath, Items[fileId].Data);
            return Task.CompletedTask;
        }
        public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, CancellationToken ct = default)
        {
            var id = "id" + next++; Put(id, name, File.ReadAllText(localPath), DriveClient.MimeFor(localPath));
            Items[id] = Items[id] with { Meta = Items[id].Meta with { NoteId = noteId } };
            Mark(id, localPath);
            AfterUpload?.Invoke();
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
            AfterUpload?.Invoke();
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
        public IEnumerable<string> LiveNames => Items.Values.Where(i => !i.Trashed).Select(i => i.Meta.Name).OrderBy(n => n);
    }

    // Combined cases from the review of 1.1.2-Alpha1: a rename on one side together with a change on the other.
    const string Old = "2026-12-21 0503.m4a", Titled = "2026-12-21 0503 - Test.m4a";

    /// <summary>What another device does on Drive: new name and/or new content, at <paramref name="when"/>.</summary>
    static void ChangeOnDrive(FakeDrive d, string id, string? name = null, string? content = null, DateTime? when = null)
    {
        var item = d.Items[id];
        var data = content == null ? item.Data : Encoding.UTF8.GetBytes(content);
        var md5 = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(data)).ToLowerInvariant();
        d.Items[id] = (item.Meta with { Name = name ?? item.Meta.Name, Size = data.Length, Md5 = md5, Modified = when ?? item.Meta.Modified.AddSeconds(1) }, data, false);
    }

    [Fact] public async Task Edited_here_offline_while_retitled_and_edited_elsewhere_the_newer_version_wins_and_the_other_is_kept()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.WriteAllText(Path.Combine(dir, Old), "edited here");
        ChangeOnDrive(d, id, Titled, "edited on the phone", DateTime.UtcNow.AddHours(1));
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("edited on the phone", File.ReadAllText(Path.Combine(dir, Titled)));
        Assert.Equal("edited here", File.ReadAllText(Path.Combine(dir, ".replaced", Titled)));
        Assert.False(File.Exists(Path.Combine(dir, Old)));
    }

    [Fact] public async Task Edited_here_offline_while_only_retitled_elsewhere_the_edit_is_still_uploaded()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.WriteAllText(Path.Combine(dir, Old), "edited here");
        ChangeOnDrive(d, id, Titled);
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("edited here", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.Equal([Titled], d.LiveNames.ToList());
        Assert.False((await new DriveSync(d, "folder", dir, stateDir).SyncAsync()).Changed);
    }

    [Fact] public async Task Retitled_here_while_edited_elsewhere_one_note_remains_with_the_new_content()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.Move(Path.Combine(dir, Old), Path.Combine(dir, Titled));
        ChangeOnDrive(d, id, content: "edited on the phone");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal([Titled], d.LiveNames.ToList());
        Assert.Equal([Titled], Directory.GetFiles(dir).Select(Path.GetFileName).ToList());
        Assert.Equal("edited on the phone", File.ReadAllText(Path.Combine(dir, Titled)));
    }

    [Fact] public async Task Retitled_on_both_devices_one_note_remains_under_the_Drive_name()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.Move(Path.Combine(dir, Old), Path.Combine(dir, Titled));
        ChangeOnDrive(d, id, "2026-12-21 0503 - Other.m4a");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal(["2026-12-21 0503 - Other.m4a"], d.LiveNames.ToList());
        Assert.Equal(["2026-12-21 0503 - Other.m4a"], Directory.GetFiles(dir).Select(Path.GetFileName).ToList());
    }

    [Fact] public async Task The_transcript_follows_when_both_devices_title_a_new_recording_differently()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.Move(Path.Combine(dir, Old), Path.Combine(dir, "2026-12-21 0503 - Desktop.m4a"));
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503 - Desktop.txt"), "desktop transcript");
        ChangeOnDrive(d, id, "2026-12-21 0503 - Phone.m4a");
        d.Add("2026-12-21 0503 - Phone.txt", "phone transcript", "text/plain");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        string[] note = ["2026-12-21 0503 - Phone.m4a", "2026-12-21 0503 - Phone.txt"];
        Assert.Equal(note, Directory.GetFiles(dir).Select(Path.GetFileName).Order().ToArray());
        Assert.Equal(note, d.LiveNames.ToArray());
    }

    [Fact] public async Task A_Drive_rename_onto_a_name_that_another_local_recording_has_is_held_not_taken_over()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        const string Other = "2026-12-21 0504 - Other.m4a";
        File.WriteAllText(Path.Combine(dir, Other), "another recording");
        ChangeOnDrive(d, id, Other);
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("recorded", File.ReadAllText(Path.Combine(dir, Old)));
        Assert.Equal("another recording", File.ReadAllText(Path.Combine(dir, Other)));
        Assert.Equal("recorded", Encoding.UTF8.GetString(d.Items[id].Data));   // the other recording was not uploaded over it
        Assert.Single(d.LiveNames);
        Assert.Equal(0, d.Items.Values.Count(i => i.Trashed));
    }

    [Fact] public async Task A_transcript_made_here_follows_a_recording_renamed_on_Drive()
    {
        var d = new FakeDrive();
        var id = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503.txt"), "windows transcript");
        ChangeOnDrive(d, id, "2026-12-21 0503 - Desktop.m4a");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        string[] note = ["2026-12-21 0503 - Desktop.m4a", "2026-12-21 0503 - Desktop.txt"];
        Assert.Equal(note, Directory.GetFiles(dir).Select(Path.GetFileName).Order().ToArray());
        Assert.Equal(note, d.LiveNames.ToArray());
    }

    [Fact] public async Task A_file_of_the_same_size_but_other_content_is_not_taken_for_the_same()
    {
        var d = new FakeDrive();
        File.WriteAllText(Path.Combine(dir, "n.txt"), "11:00");
        var id = d.Add("n.txt", "10:00", "text/plain");
        ChangeOnDrive(d, id, when: DateTime.UtcNow.AddHours(1));   // newer on Drive
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("10:00", File.ReadAllText(Path.Combine(dir, "n.txt")));
        Assert.Equal("11:00", File.ReadAllText(Path.Combine(dir, ".replaced", "n.txt")));
    }

    [Fact] public async Task A_newer_local_file_of_the_same_size_replaces_the_Drive_content()
    {
        var d = new FakeDrive();
        var id = d.Add("n.txt", "10:00", "text/plain");   // older than the local file
        File.WriteAllText(Path.Combine(dir, "n.txt"), "11:00");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("11:00", Encoding.UTF8.GetString(d.Items[id].Data));
    }

    [Fact] public async Task A_recording_that_got_its_title_is_renamed_on_Drive_not_uploaded_again()
    {
        var d = new FakeDrive();
        var id = d.Add("2026-12-21 0503.m4a", "audio");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();

        // Titled and normalized here: new name, new content.
        File.Delete(Path.Combine(dir, "2026-12-21 0503.m4a"));
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503 - Test.m4a"), "audio, louder");
        var r = await new DriveSync(d, "folder", dir, stateDir).SyncAsync();

        Assert.Equal(["2026-12-21 0503.m4a -> 2026-12-21 0503 - Test.m4a"], d.Renames);
        Assert.Equal(0, r.Trashed);
        Assert.Equal(["2026-12-21 0503 - Test.m4a"], d.LiveNames.ToList());
        Assert.Equal(id, d.Items.Single(i => !i.Value.Trashed).Key);   // the same Drive file, so other devices follow the rename
        Assert.Equal("audio, louder", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.False((await new DriveSync(d, "folder", dir, stateDir).SyncAsync()).Changed);
    }

    [Fact] public async Task Two_new_files_of_one_minute_are_never_taken_for_a_rename()
    {
        var d = new FakeDrive();
        d.Add("2026-12-21 0503.m4a", "audio");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.Delete(Path.Combine(dir, "2026-12-21 0503.m4a"));
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503 - One.m4a"), "one");
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503 - Two.m4a"), "two");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Empty(d.Renames);
        Assert.Equal(["2026-12-21 0503 - One.m4a", "2026-12-21 0503 - Two.m4a"], d.LiveNames.ToList());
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
        var d = new FakeDrive(); var a = d.Add("n.m4a", "audio");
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

    [Fact] public async Task New_recordings_are_downloaded_with_drive_times()
    {
        var d = new FakeDrive(); d.Add("Recording 2026-12-03 05-05.m4a", "audio1");
        var r = await Sync(d).SyncAsync();
        Assert.Equal(1, r.Downloaded);
        var p = Path.Combine(dir, "Recording 2026-12-03 05-05.m4a");
        Assert.Equal("audio1", File.ReadAllText(p));
        Assert.Equal(new DateTime(2026, 12, 3, 5, 5, 1, DateTimeKind.Utc), File.GetLastWriteTimeUtc(p));
    }

    [Fact] public async Task Second_sync_without_changes_does_nothing()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        var r = await Sync(d).SyncAsync();
        Assert.False(r.Changed);
    }

    [Fact] public async Task Ignores_folders_google_docs_unsupported_and_unsafe_names()
    {
        var d = new FakeDrive();
        d.Add("sub", "", DriveFile.FolderMime); d.Add("doc.m4a", "x", "application/vnd.google-apps.document");
        d.Add("photo.jpg", "x"); d.Add("..\\evil.m4a", "x"); d.Add(".hidden.m4a", "x"); d.Add("ok.m4a", "x");
        await Sync(d).SyncAsync();
        Assert.Equal(["ok.m4a"], Directory.EnumerateFiles(dir).Select(Path.GetFileName).Where(n => !n!.StartsWith('.')).ToArray());
    }

    [Fact] public async Task Rename_normalize_and_transcript_are_uploaded_and_old_name_is_trashed_not_deleted()
    {
        var d = new FakeDrive(); var id = d.Add("Recording.m4a", "raw");
        await Sync(d).SyncAsync();
        // what the processor does: normalize in place, rename, write the transcript
        var old = Path.Combine(dir, "Recording.m4a");
        File.WriteAllText(old, "normalized");
        File.Move(old, Path.Combine(dir, "2026-12-03 0505 - Title.m4a"));
        File.WriteAllText(Path.Combine(dir, "2026-12-03 0505 - Title.txt"), "text");
        var r = await Sync(d).SyncAsync();
        Assert.Equal(2, r.Uploaded); Assert.Equal(1, r.Trashed);
        Assert.Equal(["2026-12-03 0505 - Title.m4a", "2026-12-03 0505 - Title.txt"], d.LiveNames);
        Assert.True(d.Items[id].Trashed);   // trash, never a permanent delete
        Assert.False((await Sync(d).SyncAsync()).Changed);
    }

    [Fact] public async Task Content_changed_locally_is_updated_on_drive()
    {
        var d = new FakeDrive(); var id = d.Add("a.m4a", "raw");
        await Sync(d).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "a.m4a"), "louder");
        var r = await Sync(d).SyncAsync();
        Assert.Equal(1, r.Uploaded);
        Assert.Equal("louder", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.Single(d.Items);   // updated in place, no duplicate
    }

    [Fact] public async Task Local_delete_trashes_the_drive_file()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x"); d.Add("a.txt", "t", "text/plain");
        await Sync(d).SyncAsync();
        File.Delete(Path.Combine(dir, "a.m4a")); File.Delete(Path.Combine(dir, "a.txt"));
        var r = await Sync(d).SyncAsync();
        Assert.Equal(2, r.Trashed);
        Assert.Empty(d.LiveNames);
    }

    [Fact] public async Task Changed_on_drive_is_downloaded_again()
    {
        var d = new FakeDrive(); var id = d.Add("a.txt", "old", "text/plain");
        await Sync(d).SyncAsync();
        d.Items[id] = (d.Items[id].Meta with { Md5 = "md5-new", Modified = d.Items[id].Meta.Modified.AddMinutes(1) }, Encoding.UTF8.GetBytes("new"), false);
        var r = await Sync(d).SyncAsync();
        Assert.Equal(1, r.Downloaded);
        Assert.Equal("new", File.ReadAllText(Path.Combine(dir, "a.txt")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Edits_after_Drive_reads_the_upload_are_still_pending(bool tracked)
    {
        var d = new FakeDrive();
        if (tracked) { d.Add("a.txt", "original", "text/plain"); await Sync(d).SyncAsync(); }
        var path = Path.Combine(dir, "a.txt");
        File.WriteAllText(path, "first edit");
        d.AfterUpload = () => { d.AfterUpload = null; File.WriteAllText(path, "second edit"); };
        await Sync(d).SyncAsync();
        await Sync(d).SyncAsync();
        Assert.Equal("second edit", Encoding.UTF8.GetString(Assert.Single(d.Items).Value.Data));
        Assert.False((await Sync(d).SyncAsync()).Changed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_local_edit_during_download_survives_and_is_resolved_on_retry(bool tracked)
    {
        var d = new FakeDrive();
        var id = d.Add("a.txt", "original", "text/plain");
        if (tracked) await Sync(d).SyncAsync();
        ChangeOnDrive(d, id, content: "remote", when: DateTime.UtcNow.AddDays(-1));
        var path = Path.Combine(dir, "a.txt");
        d.DuringDownload = () => File.WriteAllText(path, "new local edit");
        await Sync(d).SyncAsync();
        Assert.Equal("new local edit", File.ReadAllText(path));
        Assert.Equal("remote", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.Single(Directory.GetFiles(dir));
        d.DuringDownload = null;
        await Sync(d).SyncAsync();
        Assert.Equal("new local edit", Encoding.UTF8.GetString(Assert.Single(d.Items).Value.Data));
        Assert.False((await Sync(d).SyncAsync()).Changed);
    }

    [Fact] public async Task A_local_edit_that_keeps_size_and_time_is_kept_aside_before_a_download()
    {
        var d = new FakeDrive();
        var id = d.Add("a.txt", "10:00", "text/plain");
        await Sync(d).SyncAsync();
        var path = Path.Combine(dir, "a.txt");
        var time = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, "11:00");   // same length
        File.SetLastWriteTimeUtc(path, time);   // and the same time: looks unchanged
        ChangeOnDrive(d, id, content: "12:00", when: DateTime.UtcNow.AddHours(1));
        await Sync(d).SyncAsync();
        Assert.Equal("12:00", File.ReadAllText(path));
        Assert.Equal("11:00", File.ReadAllText(Path.Combine(dir, DriveSync.ReplacedFolder, "a.txt")));
        ChangeOnDrive(d, id, content: "13:00", when: DateTime.UtcNow.AddHours(2));
        await Sync(d).SyncAsync();   // an unchanged file is just replaced, no copy
        Assert.Equal("13:00", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Path.Combine(dir, DriveSync.ReplacedFolder)));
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

    [Fact] public async Task Changed_on_both_sides_newer_local_version_wins_and_is_uploaded()
    {
        var d = new FakeDrive(); var id = d.Add("a.txt", "old", "text/plain");
        await Sync(d).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "a.txt"), "mine");   // modified now: newer than the Drive version
        d.Items[id] = (d.Items[id].Meta with { Md5 = "md5-theirs", Modified = DateTime.UtcNow.AddDays(-1) }, Encoding.UTF8.GetBytes("theirs"), false);
        await Sync(d).SyncAsync();
        Assert.Equal("mine", File.ReadAllText(Path.Combine(dir, "a.txt")));
        Assert.Equal("mine", Encoding.UTF8.GetString(d.Items[id].Data));
    }

    [Fact] public async Task Changed_on_both_sides_newer_drive_version_wins_and_old_local_is_kept_aside()
    {
        var d = new FakeDrive(); var id = d.Add("a.txt", "old", "text/plain");
        await Sync(d).SyncAsync();
        var p = Path.Combine(dir, "a.txt");
        File.WriteAllText(p, "mine"); File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddDays(-1));
        d.Items[id] = (d.Items[id].Meta with { Md5 = "md5-theirs", Modified = DateTime.UtcNow }, Encoding.UTF8.GetBytes("theirs"), false);
        await Sync(d).SyncAsync();
        Assert.Equal("theirs", File.ReadAllText(p));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(dir, ".replaced", "a.txt")));
        Assert.False((await Sync(d).SyncAsync()).Changed);
    }

    [Fact] public async Task File_deleted_on_drive_is_removed_here_when_unchanged()
    {
        var d = new FakeDrive(); var id = d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        d.Items[id] = d.Items[id] with { Trashed = true };
        d.Add("keep.m4a", "k");
        var r = await Sync(d).SyncAsync();
        Assert.False(File.Exists(Path.Combine(dir, "a.m4a")));
        Assert.Equal(1, r.RemovedLocally);
        Assert.Equal(["keep.m4a"], d.LiveNames);
        Assert.False((await Sync(d).SyncAsync()).Changed);   // no ping-pong
    }

    [Fact] public async Task File_deleted_on_drive_but_changed_here_stays_and_is_uploaded_again()
    {
        var d = new FakeDrive(); var id = d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "a.m4a"), "edited here, longer");
        d.Items.Remove(id);
        await Sync(d).SyncAsync();
        Assert.Equal("edited here, longer", File.ReadAllText(Path.Combine(dir, "a.m4a")));
        Assert.Equal(["a.m4a"], d.LiveNames);
    }

    [Fact] public async Task Empty_drive_listing_does_not_remove_local_files()
    {
        var d = new FakeDrive(); var id = d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        d.Items.Remove(id);
        await Sync(d).SyncAsync();
        Assert.True(File.Exists(Path.Combine(dir, "a.m4a")));
        Assert.Equal(["a.m4a"], d.LiveNames);
    }

    [Fact] public async Task Drive_rename_moves_the_local_file_and_does_not_delete_it()
    {
        var d = new FakeDrive(); var id = d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        d.Items[id] = d.Items[id] with { Meta = d.Items[id].Meta with { Name = "b.m4a", Modified = DateTime.UtcNow } };
        await Sync(d).SyncAsync();
        Assert.True(File.Exists(Path.Combine(dir, "b.m4a")));
        Assert.False(File.Exists(Path.Combine(dir, "a.m4a")));
        Assert.Equal(["b.m4a"], d.LiveNames);
    }

    [Fact] public async Task Local_rename_is_uploaded_and_old_one_trashed_not_removed_back()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        File.Move(Path.Combine(dir, "a.m4a"), Path.Combine(dir, "b.m4a"));
        await Sync(d).SyncAsync();
        Assert.Equal(["b.m4a"], d.LiveNames);
        Assert.True(File.Exists(Path.Combine(dir, "b.m4a")));
    }

    [Fact] public async Task Different_untracked_local_file_newer_than_drive_replaces_the_drive_content_without_duplicate()
    {
        File.WriteAllText(Path.Combine(dir, "a.m4a"), "local-only content");
        var d = new FakeDrive(); var id = d.Add("a.m4a", "x");
        await Sync(d).SyncAsync();
        Assert.Equal("local-only content", File.ReadAllText(Path.Combine(dir, "a.m4a")));
        Assert.Equal("local-only content", Encoding.UTF8.GetString(d.Items[id].Data));
        Assert.Single(d.Items);
    }

    [Fact] public async Task Different_untracked_local_file_older_than_drive_is_replaced_but_kept_aside()
    {
        var p = Path.Combine(dir, "a.m4a");
        File.WriteAllText(p, "old local"); File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddDays(-5));
        var d = new FakeDrive(); var id = d.Add("a.m4a", "x");
        d.Items[id] = (d.Items[id].Meta with { Modified = DateTime.UtcNow }, d.Items[id].Data, false);
        await Sync(d).SyncAsync();
        Assert.Equal("x", File.ReadAllText(p));
        Assert.Equal("old local", File.ReadAllText(Path.Combine(dir, ".replaced", "a.m4a")));
    }

    [Fact] public async Task Lost_state_links_identical_files_instead_of_duplicating()
    {
        var d = new FakeDrive(); d.Add("a.m4a", "same");
        await Sync(d).SyncAsync();
        foreach (var f in Directory.GetFiles(stateDir)) File.Delete(f);   // state lost
        var r = await Sync(d).SyncAsync();
        Assert.False(r.Changed);
        Assert.Single(d.Items);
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

    [Fact] public async Task A_transcript_made_later_joins_the_note_of_its_recording()
    {
        var d = new FakeDrive();
        d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503.txt"), "transcript");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal(d.NoteOf(Old), d.NoteOf("2026-12-21 0503.txt"));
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

    [Fact] public async Task A_copy_made_on_Drive_becomes_a_note_of_its_own()
    {
        var d = new FakeDrive();
        d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        var copy = d.Add("Copy of " + Old, "recorded");
        SetNote(d, copy, d.NoteOf(Old)!);   // Drive's "Make a copy" keeps the properties
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.NotEqual(d.NoteOf(Old), d.NoteOf("Copy of " + Old));
        Assert.True(File.Exists(Path.Combine(dir, "Copy of " + Old)));
        Assert.Equal(d.NoteOf(Old), Assert.Single(d.Items.Values.Where(i => i.Meta.Name == Old)).Meta.NoteId);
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

    [Theory]
    [InlineData("audio B", "second")]
    [InlineData("audio B", "first")]
    [InlineData("audio A", "second")]
    public async Task Duplicate_names_keep_each_transcript_with_its_recording_whatever_the_order_or_content(string audioB, string textB)
    {
        var d = new FakeDrive();
        var dir = Path.Combine(stateDir, "dup"); Directory.CreateDirectory(dir);
        void Put(string name, string content, string mime, int created, string note)
        {
            var id = d.Add(name, content, mime);
            d.Items[id] = d.Items[id] with { Meta = d.Items[id].Meta with { Created = new DateTime(2026, 12, 1, 0, 0, created, DateTimeKind.Utc), NoteId = note } };
        }
        const string A = "11111111-1111-1111-1111-111111111111", B = "22222222-2222-2222-2222-222222222222";
        Put("dup.m4a", "audio A", "audio/mp4", 1, A);
        Put("dup.m4a", audioB, "audio/mp4", 2, B);
        Put("dup.txt", textB, "text/plain", 3, B);   // B's transcript is older than A's
        Put("dup.txt", "first", "text/plain", 4, A);
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal(A, d.NoteOf("dup.txt"));
        Assert.Equal(B, d.NoteOf("dup (2).txt"));
        Assert.Equal("first", File.ReadAllText(Path.Combine(dir, "dup.txt")));
        Assert.Equal(textB, File.ReadAllText(Path.Combine(dir, "dup (2).txt")));
        Assert.Equal(new DriveSyncReport(0, 0, 0, 0, 0, 0, 0, 0), await new DriveSync(d, "folder", dir, stateDir).SyncAsync());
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

    [Fact] public async Task Two_notes_of_one_name_on_Drive_both_come_down_under_their_own_names()
    {
        var d = new FakeDrive();
        const string Name = "2026-12-21 0503 - Test";
        var a1 = d.Add(Name + ".m4a", "first recording"); var t1 = d.Add(Name + ".txt", "first transcript", "text/plain");
        var a2 = d.Add(Name + ".m4a", "second recording"); var t2 = d.Add(Name + ".txt", "second transcript", "text/plain");
        foreach (var (i, m) in new[] { (a2, 1), (t2, 1) }) d.Items[i] = d.Items[i] with { Meta = d.Items[i].Meta with { Created = d.Items[i].Meta.Created.AddMinutes(m) } };
        SetNote(d, a1, "N1"); SetNote(d, t1, "N1"); SetNote(d, a2, "N2"); SetNote(d, t2, "N2");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        string[] all = [Name + ".m4a", Name + ".txt", "2026-12-21 0503 (2) - Test.m4a", "2026-12-21 0503 (2) - Test.txt"];
        Assert.Equal(all.Order().ToArray(), LocalNames);
        Assert.Equal("second recording", File.ReadAllText(Path.Combine(dir, "2026-12-21 0503 (2) - Test.m4a")));
        Assert.Equal("second transcript", File.ReadAllText(Path.Combine(dir, "2026-12-21 0503 (2) - Test.txt")));
        Assert.Equal(all.Order().ToArray(), d.LiveNames.ToArray());
        Assert.False((await new DriveSync(d, "folder", dir, stateDir).SyncAsync()).Changed);
    }

    [Fact] public async Task A_note_uploaded_here_under_a_name_another_device_used_first_stays_here()
    {
        var d = new FakeDrive();
        File.WriteAllText(Path.Combine(dir, Titled), "recorded here");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        var other = d.Add(Titled, "recorded on the phone");
        d.Items[other] = d.Items[other] with { Meta = d.Items[other].Meta with { Created = d.Items[other].Meta.Created.AddDays(-1) } };   // the older one
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal([Titled, "2026-12-21 0503 (2) - Test.m4a"], LocalNames);
        Assert.Equal("recorded on the phone", File.ReadAllText(Path.Combine(dir, Titled)));
        Assert.Equal("recorded here", File.ReadAllText(Path.Combine(dir, "2026-12-21 0503 (2) - Test.m4a")));
        Assert.Equal(0, d.Items.Values.Count(i => i.Trashed));
    }

    [Fact] public async Task The_same_file_twice_on_Drive_is_still_taken_once()
    {
        var d = new FakeDrive();
        d.Add(Old, "recorded"); d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal([Old], LocalNames);
        Assert.Empty(d.Renames);
    }

    [Theory]
    [InlineData("audio B", "second")]
    [InlineData("audio B", "first")]
    [InlineData("audio A", "second")]
    public async Task Duplicate_names_keep_the_right_pair_when_the_second_transcript_arrived_first(string audio, string text)
    {
        var d = new FakeDrive();
        var a = d.Add("note.m4a", "audio A");
        var b = d.Add("note.m4a", audio);
        var tb = d.Add("note.txt", text, "text/plain");
        var ta = d.Add("note.txt", "first", "text/plain");
        SetNote(d, a, "A"); SetNote(d, ta, "A");
        SetNote(d, b, "B"); SetNote(d, tb, "B");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal("A", d.NoteOf("note.txt"));
        Assert.Equal("B", d.NoteOf("note (2).txt"));
        Assert.Equal("first", File.ReadAllText(Path.Combine(dir, "note.txt")));
        Assert.Equal(text, File.ReadAllText(Path.Combine(dir, "note (2).txt")));
        Assert.False((await new DriveSync(d, "folder", dir, stateDir).SyncAsync()).Changed);
    }

    [Fact] public async Task A_new_Drive_transcript_waits_for_a_blocked_recording_before_resolving_a_local_text_conflict()
    {
        var d = new FakeDrive();
        var audio = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.WriteAllText(Path.Combine(dir, Titled), "unrelated");
        var local = Path.Combine(dir, Path.ChangeExtension(Old, ".txt"));
        var target = Path.ChangeExtension(Titled, ".txt");
        File.WriteAllText(local, "local text");
        ChangeOnDrive(d, audio, Titled);
        var text = d.Add(target, "other text", "text/plain");
        File.SetLastWriteTimeUtc(local, d.Items[text].Meta.Modified.AddMinutes(1));
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.False(File.Exists(Path.Combine(dir, target)));
        File.Move(Path.Combine(dir, Titled), Path.Combine(stateDir, "unrelated.m4a"));
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal([Titled, target], LocalNames);
        Assert.Equal([Titled, target], d.LiveNames.ToArray());
        Assert.Equal("local text", Encoding.UTF8.GetString(d.Items[text].Data));
        Assert.False((await new DriveSync(d, "folder", dir, stateDir).SyncAsync()).Changed);
    }

    [Fact] public async Task A_transcript_made_for_a_held_recording_waits_and_then_follows_it()
    {
        var d = new FakeDrive();
        var audio = d.Add(Old, "recorded");
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        File.WriteAllText(Path.Combine(dir, Titled), "another recording");   // the Drive name is taken here
        File.WriteAllText(Path.Combine(dir, "2026-12-21 0503.txt"), "transcript");
        ChangeOnDrive(d, audio, Titled);
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        Assert.Equal([Titled], d.LiveNames.ToArray());   // nothing uploaded meanwhile
        File.Move(Path.Combine(dir, Titled), Path.Combine(stateDir, "moved away.m4a"));
        await new DriveSync(d, "folder", dir, stateDir).SyncAsync();
        string[] note = [Titled, "2026-12-21 0503 - Test.txt"];
        Assert.Equal(note, LocalNames);
        Assert.Equal(note, d.LiveNames.ToArray());
        Assert.Equal("recorded", File.ReadAllText(Path.Combine(dir, Titled)));
    }
}

public class DriveClientTests
{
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
            var mark = history.Export(path);
            var properties = new List<string?>();
            var origins = new List<string?>();
            var h = new Handler(req =>
            {
                if (req.Method == HttpMethod.Put) return Json("""{"id":"f","name":"note.wav","properties":{"jotterRead":"1"}}""");
                var json = System.Text.Json.JsonDocument.Parse(req.Content!.ReadAsStream());
                var sent = json.RootElement.GetProperty("properties");
                Assert.Equal(new[] { "jotterAudio", "jotterOrigin" }, sent.EnumerateObject().Select(p => p.Name).Order());   // never the read mark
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
            Assert.Equal("N-1", (await client.CreateAsync("folder", "note.txt", path, "N-1")).NoteId);
            Assert.Contains("\"properties\":{\"jotterNote\":\"N-1\"}", bodies[0]);
            await client.SetNoteIdAsync("f", "N-2");
            Assert.Equal("""{"properties":{"jotterNote":"N-2"}}""", bodies[1]);   // only the id, never the other properties
        }
        finally { dir.Delete(true); }
        var parsed = DriveClient.Parse(System.Text.Json.JsonDocument.Parse("""{"id":"x","name":"a.m4a","properties":{"jotterNote":"bad id!"}}""").RootElement);
        Assert.Null(parsed.NoteId);   // an id that is not plain is ignored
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

    [Fact] public async Task Download_never_leaves_a_partial_file_under_the_real_name()
    {
        var dir = Directory.CreateTempSubdirectory("jotter-dl").FullName;
        try
        {
            var h = new Handler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}") });
            var c = new DriveClient(_ => Task.FromResult("tok"), new HttpClient(h));
            await Assert.ThrowsAsync<IOException>(() => c.DownloadAsync("1", Path.Combine(dir, "a.m4a")));
            Assert.Empty(Directory.EnumerateFiles(dir));
        }
        finally { Directory.Delete(dir, true); }
    }
}

public class GoogleAuthTests
{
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
        public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, CancellationToken ct = default)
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
