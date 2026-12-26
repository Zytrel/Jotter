using System.Text;
using System.Text.Json.Nodes;
using Jotter.Core;

namespace Jotter.Tests;

/// <summary>The rules for transcripts as Google Docs, from testdata/shared/transcript-docs.json (the Android tests run the same file).</summary>
public class SharedDocsTests
{
    static string? Str(JsonNode? n) => n?.GetValue<string>();

    [Fact] public void Option_and_html()
    {
        var all = SharedCases.Load("transcript-docs.json");
        foreach (var c in all["decode"]!.AsArray()) Assert.Equal(Str(c!["expect"]), DocsRule.Decode(Str(c["value"]))?.Encode());
        foreach (var c in all["html"]!.AsArray()) Assert.Equal(Str(c!["expect"]), TranscriptDocs.Html(Str(c["text"])!));
    }

    public static TheoryData<string, int, string> Passes => SharedCases.Of("transcript-docs.json", "passes");

    [Theory, MemberData(nameof(Passes))]
    public async Task Passes_like_Android(string section, int index, string label)
    {
        _ = label;
        var c = SharedCases.Case("transcript-docs.json", section, index);
        var local = Str(c["local"])!.Split('|');
        var rule = new DocsRule(local[0] == "1", long.Parse(local[1]), local.Length > 2);
        var drive = new FakeDocs { Fail = Str(c["fail"]), Option = Str(c["main"]) };
        foreach (var f in c["files"]!.AsArray()) drive.Main.Add(drive.File(f!));
        if (Str(c["folder"]) is { } mark) drive.Main.Add(drive.Folder("DOCS", "Transcripts", mark) with { DocsTrash = Str(c["trash"]) });
        foreach (var d in c["docs"]!.AsArray()) drive.Docs.Add(drive.Doc(d!));
        if (c["other"] is { } other) drive.OnWrite = () => drive.Docs.Insert(0, drive.Doc(other) with { Created = DateTime.UnixEpoch });
        if (c["offMeanwhile"] is { } off) drive.OnWrite = () => drive.Main[^1] = drive.Main[^1] with { DocsMark = Str(off[0]), DocsTrash = Str(off[1]) };
        if (c.ContainsKey("offMeanwhile") && c["offMeanwhile"] == null) drive.OnWrite = () => { drive.Trashed = drive.Main[^1] with { DocsMark = "0|7", DocsTrash = "7|1" }; drive.Main.RemoveAt(drive.Main.Count - 1); drive.Option = "0|7"; };
        var listing = drive.Main.ToList();
        if (c["early"] != null) { drive.OnWrite!(); drive.OnWrite = null; }
        if (c["newer"] is { } newer) drive.Main.Add(drive.File(newer));

        var docs = new TranscriptDocs();
        rule = await docs.SyncAsync(drive, "MAIN", listing, rule);
        Assert.Equal(SharedCases.Strings(c["expect"]), drive.Calls);
        Assert.Equal(Str(c["option"]), rule.Encode());
        if (Str(c["removeBeforeAgain"]) is { } removed) Assert.Equal(1, drive.Main.RemoveAll(f => f.Id == removed));
        drive.Calls.Clear();
        rule = await docs.SyncAsync(drive, "MAIN", c["newer"] == null ? drive.Main.ToList() : listing, rule);
        Assert.Equal(SharedCases.Strings(c["again"]), drive.Calls);
        Assert.Equal(Str(c["optionAgain"] ?? c["option"]), rule.Encode());
    }

    [Fact] public async Task Many_transcripts_follow_over_several_syncs()
    {
        var drive = new FakeDocs();
        for (var i = 0; i < 60; i++) drive.Main.Add(drive.File(new JsonArray("T" + i, $"2026-12-03 {i:0000} - Note.txt", "n" + i, "m" + i)));
        var docs = new TranscriptDocs();
        var rule = new DocsRule(true, 5);
        var made = new List<int>();
        for (var i = 0; i < 4; i++) { await docs.SyncAsync(drive, "MAIN", drive.Main.ToList(), rule); made.Add(drive.Docs.Count); }
        Assert.Equal([25, 50, 60, 60], made);
    }

    [Fact] public async Task After_a_failure_it_is_tried_again_later()
    {
        var time = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        var drive = new FakeDocs { Fail = "Milk" };
        drive.Main.Add(drive.File(new JsonArray("T1", "Milk.txt", "n1", "aa")));
        var docs = new TranscriptDocs(() => time);
        var rule = new DocsRule(true, 5);
        await docs.SyncAsync(drive, "MAIN", drive.Main.ToList(), rule);
        drive.Fail = null; drive.Calls.Clear();
        time += TimeSpan.FromMinutes(9);
        await docs.SyncAsync(drive, "MAIN", drive.Main.ToList(), rule);
        Assert.Empty(drive.Calls);
        time += TimeSpan.FromMinutes(1);
        await docs.SyncAsync(drive, "MAIN", drive.Main.ToList(), rule);
        Assert.Single(drive.Docs);
    }

    [Fact] public async Task The_folder_of_the_docs_is_no_note_for_the_sync()
    {
        var root = Directory.CreateTempSubdirectory("jotter-docs-").FullName;
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "audio")).FullName;
            var drive = new FakeDocs();
            drive.Main.Add(drive.Folder("DOCS", "Transcripts", "1|5"));
            var report = await new DriveSync(drive, "MAIN", dir, Path.Combine(root, "state")).SyncAsync();
            Assert.False(report.Changed);
            Assert.Equal(["list folder"], drive.Calls);
            Assert.Empty(Directory.GetFileSystemEntries(dir));
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>The Jotter folder and the docs folder; writes down every request.</summary>
    sealed class FakeDocs : IDriveDocs
    {
        public readonly List<DriveFile> Main = [], Docs = [];
        public readonly List<string> Calls = [];
        public Action? OnWrite;
        public string? Fail;
        public string? Option;   // on the Jotter folder
        public DriveFile? Trashed;   // the docs folder in the trash: Drive still gives its properties
        int clock, next = 100;

        DateTime Tick() => DateTime.UnixEpoch.AddSeconds(++clock);
        DriveFile New(string id, string name, string mime, string md5) => new(id, name, mime, 1, md5, Tick(), Tick());
        public DriveFile File(JsonNode f) => New(Str(f[0])!, Str(f[1])!, "text/plain", Str(f[3])!) with { NoteId = Str(f[2]) };
        public DriveFile Doc(JsonNode d) => New(Str(d[0])!, Str(d[1])!, TranscriptDocs.DocMime, "") with { NoteId = Str(d[2]), DocOf = Str(d[3]) };
        public DriveFile Folder(string id, string name, string mark) => New(id, name, DriveFile.FolderMime, "") with { DocsMark = mark };

        public Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default)
        {
            Calls.Add(folderId == "MAIN" ? "list folder" : "list docs");
            return Task.FromResult((folderId == "MAIN" ? Main : Docs).ToList());
        }
        public Task<DriveFile> CreateMarkedFolderAsync(string parentId, string name, string key, string value, CancellationToken ct = default)
        {
            Assert.Equal(("MAIN", TranscriptDocs.FolderProperty), (parentId, key));
            Calls.Add($"make folder {name} {value}");
            Main.Add(Folder("DOCS", name, value));
            return Task.FromResult(Main[^1]);
        }
        public Task<DriveFile> WriteDocAsync(string? docId, string folderId, string name, string html, string noteId, string docOf, CancellationToken ct = default)
        {
            Calls.Add($"write {docId ?? "new"} {name}");
            Assert.Equal("DOCS", folderId);
            Assert.Contains("<p>text of ", html);
            if (name == Fail) throw new IOException("refused");
            OnWrite?.Invoke(); OnWrite = null;
            var doc = New(docId ?? "D" + next++, name, TranscriptDocs.DocMime, "") with { NoteId = noteId, DocOf = docOf };
            var at = Docs.FindIndex(d => d.Id == docId);
            if (at >= 0) Docs[at] = doc with { Created = Docs[at].Created }; else Docs.Add(doc);
            return Task.FromResult(doc);
        }
        public Task<DriveFile> RenameAsync(string fileId, string newName, CancellationToken ct = default)
        {
            Calls.Add($"rename {fileId} {newName}");
            var at = Docs.FindIndex(d => d.Id == fileId);
            return Task.FromResult(Docs[at] = Docs[at] with { Name = newName });
        }
        public Task TrashAsync(string fileId, CancellationToken ct = default) { Calls.Add("trash " + fileId); if (fileId == Fail) throw new IOException("refused"); Assert.Equal(1, (fileId == "DOCS" ? Main : Docs).RemoveAll(d => d.Id == fileId)); return Task.CompletedTask; }
        public Task<string?> GetPropertyAsync(string fileId, string key, CancellationToken ct = default)
        {
            if (fileId == "DOCS")
            {
                var folder = Main.FirstOrDefault(f => f.Id == fileId) ?? Trashed!;
                Calls.Add(key == TranscriptDocs.TrashProperty ? "check trash mark" : "check option");
                return Task.FromResult(key == TranscriptDocs.TrashProperty ? folder.DocsTrash : folder.DocsMark);
            }
            Assert.Equal(("MAIN", TranscriptDocs.FolderProperty), (fileId, key));
            Calls.Add("read option");
            return Task.FromResult(Option);
        }
        public Task SetPropertyAsync(string fileId, string key, string value, CancellationToken ct = default)
        {
            if ((fileId, key) == ("MAIN", TranscriptDocs.FolderProperty)) { Calls.Add("set main " + value); Option = value; return Task.CompletedTask; }
            Assert.Equal("DOCS", fileId);
            var at = Main.FindIndex(f => f.Id == fileId);
            if (key == TranscriptDocs.TrashProperty) { Calls.Add("trash mark " + value); Main[at] = Main[at] with { DocsTrash = value }; return Task.CompletedTask; }
            Assert.Equal(TranscriptDocs.FolderProperty, key);
            Calls.Add("set " + value);
            Main[at] = Main[at] with { DocsMark = value };
            return Task.CompletedTask;
        }
        public Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default) { System.IO.File.WriteAllText(destPath, "text of " + fileId, Encoding.UTF8); return Task.CompletedTask; }

        public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, string? recorded = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<DriveFile> UpdateContentAsync(string fileId, string localPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task SetNoteIdAsync(string fileId, string noteId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task KeepOriginalAsync(string fileId, string revisionId, string originSha256, CancellationToken ct = default) => throw new NotSupportedException();
        public Task DownloadRevisionAsync(string fileId, string revisionId, string destPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task MarkReadAsync(string fileId, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
