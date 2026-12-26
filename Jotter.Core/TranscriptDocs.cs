using System.Globalization;
using System.Text;

namespace Jotter.Core;

/// <summary>
/// The option "Save transcripts as Google Docs" as the devices share it: a property of the Drive folder that holds the docs, so it
/// comes with the listing of the "Jotter" folder and costs no request of its own. <paramref name="At"/> is when the user last
/// changed it (Unix milliseconds, 0 = never on this device); between devices the last change wins. android/core DocsRule does the same.
/// </summary>
/// <param name="Trash">Switched off here with the wish that the docs go to the Drive trash (see <see cref="TranscriptDocs.TrashProperty"/>). Never read from Drive.</param>
public sealed record DocsRule(bool On, long At, bool Trash = false)
{
    public string Encode() => (On ? "1|" : "0|") + At.ToString(CultureInfo.InvariantCulture);

    /// <summary>Null for anything this version does not understand; such a value is neither followed nor written over.</summary>
    public static DocsRule? Decode(string? text) =>
        text?.Split('|') is [var on, var at] && on is "0" or "1"
        && long.TryParse(at, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) && ms > 0 ? new(on == "1", ms) : null;
}

/// <summary>What <see cref="TranscriptDocs"/> needs from Google Drive on top of the sync.</summary>
public interface IDriveDocs : IDriveApi
{
    /// <summary>A new folder with one custom property.</summary>
    Task<DriveFile> CreateMarkedFolderAsync(string parentId, string name, string key, string value, CancellationToken ct = default);
    /// <summary>
    /// Makes a Google Doc from the HTML (<paramref name="docId"/> null), or replaces name and content of that doc; its address stays.
    /// <paramref name="noteId"/> goes into <see cref="NoteIds.Property"/>, <paramref name="docOf"/> into <see cref="TranscriptDocs.DocProperty"/>.
    /// </summary>
    Task<DriveFile> WriteDocAsync(string? docId, string folderId, string name, string html, string noteId, string docOf, CancellationToken ct = default);
}

/// <summary>
/// Optional: every transcript also as a Google Doc, in the folder "Transcripts" inside the Drive folder "Jotter". One way only:
/// the doc follows the transcript on Drive, whichever device wrote that, and an edit in the doc is written over by the next
/// change of the transcript. Same rules as the Android app (TranscriptDocs.kt), so it does not matter which device does it:
/// <list type="bullet">
/// <item>One doc per note, found by the note id. It remembers the checksum of the transcript it was made from; only another
/// checksum writes it again, only another name renames it.</item>
/// <item>Two devices at the same moment can make two: the older one stays, the other goes to the Drive trash.</item>
/// <item>The note is gone from Drive: the doc goes to the Drive trash.</item>
/// <item>Switched off, the docs stay, unless the user asked to delete them. That wish is kept on Drive until it is done, so that
/// any device can finish it, and only until then: a doc the user takes back out of the trash stays. The folder goes too when
/// nothing else is in it; the option then stands on the "Jotter" folder, where a device that still has it on looks before it makes a new one.</item>
/// <item>Files in the folder that carry no note id are not Jotter's and are never touched. A doc that was moved out of the
/// folder is the user's own.</item>
/// </list>
/// The docs lie in a sub-folder because the sync lists only the files directly in "Jotter": no version of Jotter takes them for notes.
/// Keep one instance per app run: with the same transcripts as after the last pass it asks Drive nothing.
/// </summary>
public sealed class TranscriptDocs(Func<DateTime>? utcNow = null)
{
    public const string FolderName = "Transcripts";
    /// <summary>On the folder of the docs: marks it (the user may rename it) and holds the <see cref="DocsRule"/>. On the "Jotter" folder: the rule that sent the folder of the docs to the trash.</summary>
    public const string FolderProperty = "jotterDocs";
    /// <summary>On the folder of the docs: the time of the <see cref="DocsRule"/> that switched the option off and wants the docs gone, then "|1" (to do) or "|0" (done).</summary>
    public const string TrashProperty = "jotterDocsTrash";
    /// <summary>On a doc: the MD5 checksum of the transcript file it was made from.</summary>
    public const string DocProperty = "jotterDocOf";
    public const string DocMime = "application/vnd.google-apps.document";
    /// <summary>The most docs one sync writes: with many old transcripts the rest follows with the next syncs, and new recordings need not wait.</summary>
    public const int MaxWrites = 25;
    /// <summary>After a failure Drive is left alone for this long, so that a doc that cannot be written does not cause traffic with every sync.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(10);
    const int MaxFailures = 3;

    readonly Func<DateTime> now = utcNow ?? (() => DateTime.UtcNow);
    Snapshot? done;
    sealed record Snapshot(string FolderId, long At, List<Wanted> Wanted, HashSet<string?> Notes);
    DateTime pausedUntil;
    string? noted;           // the "off" that is known to stand on the "Jotter" folder (see NoteOffAsync)

    sealed record Wanted(string FileId, string NoteId, string Name, string Md5);

    /// <summary>
    /// Call after the file sync, with its listing. Returns the option as it counts now (maybe taken over from another device).
    /// A failure is logged and tried again later; it never makes the sync fail.
    /// </summary>
    public async Task<DocsRule> SyncAsync(IDriveDocs api, string folderId, IReadOnlyList<DriveFile> listing, DocsRule local, CancellationToken ct = default)
    {
        var folder = FolderIn(listing);
        var shared = DocsRule.Decode(folder?.DocsMark);
        if (folder != null && shared == null) return local;   // written by a newer version
        var rule = shared != null && shared.At > local.At ? shared : local;
        if (now() < pausedUntil) return rule;
        try
        {
            if (folder != null && rule.At > shared!.At)
            {
                // The wish first: with the option alone on Drive, a failure in between would leave the docs for good.
                var trash = !rule.On && rule.Trash;
                if (trash) await api.SetPropertyAsync(folder.Id, TrashProperty, TrashMark(rule, true), ct);
                await api.SetPropertyAsync(folder.Id, FolderProperty, rule.Encode(), ct);
                if (trash) await TrashAllAsync(api, folderId, folder.Id, rule, ct);
            }
            else if (folder != null && !rule.On && folder.DocsTrash == TrashMark(rule, true))
            {
                // Begun here or on another device. The option may have been switched on again after this sync read the folder.
                var latest = FolderIn(await api.ListAsync(folderId, ct));
                if (latest?.Id == folder.Id && latest.DocsMark == folder.DocsMark && latest.DocsTrash == folder.DocsTrash) await TrashAllAsync(api, folderId, folder.Id, rule, ct);
            }
            if (rule.On)
            {
                var wanted = WantedIn(listing);
                if (folder == null)
                {
                    if (wanted.Count == 0) return rule;
                    // No folder: never made, or another device deleted it with the docs. Only this case costs the extra request.
                    if (await api.GetPropertyAsync(folderId, FolderProperty, ct) is { } text)
                    {
                        if (DocsRule.Decode(text) is not { } last) return local;   // written by a newer version
                        if (last.At > rule.At) rule = last;
                        if (!rule.On) { noted = folderId + "|" + rule.At; return rule; }
                    }
                }
                rule = await WriteAsync(api, folderId, folder, wanted, NotesIn(listing), rule, ct);
            }
            else if (folder == null) await NoteOffAsync(api, folderId, rule, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (DriveAuthException) { throw; }
        catch (Exception ex) { Failed("the docs could not be brought up to date", ex); }
        return rule;
    }

    /// <summary>
    /// Switched off, and there is no folder of the docs that says so: the user may have deleted it by hand. Then the option goes on
    /// the "Jotter" folder. Otherwise a device that was away since before would make folder and docs again with its old "on", and
    /// where the option was never touched that would count. Asked once per app run.
    /// </summary>
    async Task NoteOffAsync(IDriveDocs api, string folderId, DocsRule rule, CancellationToken ct)
    {
        var key = folderId + "|" + rule.At;
        if (rule.At == 0 || noted == key) return;
        var text = await api.GetPropertyAsync(folderId, FolderProperty, ct);
        if (text == null || DocsRule.Decode(text) is { } there && there.At < rule.At) await api.SetPropertyAsync(folderId, FolderProperty, rule.Encode(), ct);
        noted = key;
    }

    /// <summary>The folder of the docs; the oldest when there are several.</summary>
    static DriveFile? FolderIn(IEnumerable<DriveFile> listing) =>
        listing.Where(f => f.IsFolder && f.DocsMark != null).OrderBy(f => f.Created).ThenBy(f => f.Id, StringComparer.Ordinal).FirstOrDefault();

    static string TrashMark(DocsRule rule, bool toDo) => rule.At.ToString(CultureInfo.InvariantCulture) + (toDo ? "|1" : "|0");

    static bool IsOurs(DriveFile f) => f.MimeType == DocMime && f.NoteId != null && f.DocOf != null;

    /// <summary>
    /// Every doc of Jotter in the folder goes to the Drive trash, and then the folder, if nothing else is in it. What does not work
    /// stays to do, for this or another device. Drive shows an app only its own files (drive.file): one the user put there by hand
    /// is not seen and goes along with the folder, which the question before it says; the trash gives both back.
    /// </summary>
    async Task TrashAllAsync(IDriveDocs api, string folderId, string docsFolderId, DocsRule rule, CancellationToken ct)
    {
        var gone = new HashSet<string>();
        var failures = 0;
        foreach (var d in (await api.ListAsync(docsFolderId, ct)).Where(IsOurs))
        {
            ct.ThrowIfCancellationRequested();
            try { await api.TrashAsync(d.Id, ct); gone.Add(d.Id); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (DriveAuthException) { throw; }
            catch (Exception ex)
            {
                Failed(d.Name + " could not be moved to the Drive trash", ex);
                if (++failures == MaxFailures) break;
            }
        }
        Log.Info($"Google Docs: switched off, {gone.Count} moved to the Drive trash{(failures == 0 ? "" : ", more to do")}");
        if (failures > 0) return;
        var rest = (await api.ListAsync(docsFolderId, ct)).Where(f => !gone.Contains(f.Id)).ToList();
        if (rest.Any(IsOurs)) return;   // another device wrote one meanwhile: the next sync takes it
        if (rest.Count > 0) { await api.SetPropertyAsync(docsFolderId, TrashProperty, TrashMark(rule, false), ct); return; }
        // The option first: a device that still has it on finds it there, instead of making folder and docs again.
        await api.SetPropertyAsync(folderId, FolderProperty, rule.Encode(), ct);
        noted = folderId + "|" + rule.At;
        await api.TrashAsync(docsFolderId, ct);
        Log.Info("Google Docs: the empty folder went to the Drive trash too");
    }

    void Failed(string what, Exception ex)
    {
        pausedUntil = now() + RetryAfter;
        Log.Error("Google Docs: " + what, ex);
    }

    // A recording can keep its document alive even after the transcript is gone.
    static HashSet<string?> NotesIn(IEnumerable<DriveFile> listing) =>
        listing.Where(f => !f.IsFolder && !f.IsGoogleDoc && DriveSync.IsSupported(f.Name)).Select(f => f.NoteId).ToHashSet();

    /// <summary>The transcripts in the listing that get a doc, one per note.</summary>
    static List<Wanted> WantedIn(IEnumerable<DriveFile> listing) =>
        listing.Where(f => !f.IsFolder && !f.IsGoogleDoc && NoteIds.IsTranscript(f.Name) && f.NoteId != null && f.Md5.Length > 0)
            .GroupBy(f => f.NoteId!).Select(g => g.OrderBy(f => f.Created).ThenBy(f => f.Id, StringComparer.Ordinal).First())
            .Select(f => new Wanted(f.Id, f.NoteId!, Path.GetFileNameWithoutExtension(f.Name), f.Md5)).OrderBy(w => w.Name, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Returns the option as it counts now. The listing of this sync can be minutes old, and another device may be deleting the docs
    /// right now: Drive is asked for the option itself before every write (also when the folder is in the trash already).
    /// </summary>
    async Task<DocsRule> WriteAsync(IDriveDocs api, string folderId, DriveFile? folder, List<Wanted> wanted, HashSet<string?> notes, DocsRule rule, CancellationToken ct)
    {
        if (folder == null)
        {
            var made = await api.CreateMarkedFolderAsync(folderId, FolderName, FolderProperty, rule.Encode(), ct);
            // Another device may have made one at the same moment: both look again, and the older one counts for both.
            folder = FolderIn(await api.ListAsync(folderId, ct)) ?? made;
            if (folder.Id != made.Id) await api.TrashAsync(made.Id, ct);
        }
        if (done != null && done.FolderId == folder.Id && done.At == rule.At &&
            done.Wanted.SequenceEqual(wanted) && done.Notes.SetEquals(notes)) return rule;
        done = null; // A partial write also invalidates the previous successful snapshot.

        int writes = 0, failures = 0;
        var created = new List<string>();
        var complete = true;
        DocsRule? current = rule;
        async Task<bool> StillOnAsync() => (current = DocsRule.Decode(await api.GetPropertyAsync(folder.Id, FolderProperty, ct))) is { On: true };
        // A device may have switched off mirroring and chosen to keep the docs since the listing was read.
        async Task TrashIfOnAsync(string id)
        {
            if (current is { On: true } && await StillOnAsync()) await api.TrashAsync(id, ct);
        }
        var docs = await OneEachAsync(api, folder.Id, TrashIfOnAsync, ct);
        if (current is { On: true }) await TrashOrphansAsync(api, folderId, docs, wanted, TrashIfOnAsync, ct);
        foreach (var w in wanted)
        {
            if (current is not { On: true }) break;
            ct.ThrowIfCancellationRequested();
            docs.TryGetValue(w.NoteId, out var doc);
            if (doc != null && doc.DocOf == w.Md5 && doc.Name == w.Name) continue;
            if (writes == MaxWrites) { complete = false; break; }
            if (!await StillOnAsync()) break;
            writes++;
            try
            {
                if (doc != null && doc.DocOf == w.Md5) { await api.RenameAsync(doc.Id, w.Name, ct); continue; }
                var written = await api.WriteDocAsync(doc?.Id, folder.Id, w.Name, Html(await ReadAsync(api, w.FileId, ct)), w.NoteId, w.Md5, ct);
                if (doc == null) created.Add(written.Id);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (DriveAuthException) { throw; }
            catch (Exception ex)
            {
                complete = false;
                Failed(w.Name + " could not be written", ex);
                if (++failures == MaxFailures) break;
            }
        }
        if (current is { On: true } && created.Count > 0) await StillOnAsync();   // switched off during the last write
        if (current is not { On: true })
        {
            // Where the other device deletes the docs, the ones made here a moment ago go as well.
            if (current != null && created.Count > 0 && await api.GetPropertyAsync(folder.Id, TrashProperty, ct) is { } mark
                && (mark == TrashMark(current, true) || mark == TrashMark(current, false)))
                foreach (var id in created) await api.TrashAsync(id, ct);
            Log.Info("Google Docs: switched off on another device meanwhile, stopped");
            return current != null && current.At > rule.At ? current : rule;
        }
        if (created.Count > 0) await OneEachAsync(api, folder.Id, TrashIfOnAsync, ct);   // another device may have made the same ones meanwhile
        if (current is not { On: true }) return current != null && current.At > rule.At ? current : rule;
        if (writes > 0) Log.Info($"Google Docs: {writes - failures} brought up to date{(complete ? "" : ", more to do")}");
        if (complete) done = new Snapshot(folder.Id, rule.At, wanted, notes);
        return rule;
    }

    /// <summary>Jotter's docs in the folder by note id. A second doc of a note goes to the trash; every device keeps the same one, the oldest.</summary>
    static async Task<Dictionary<string, DriveFile>> OneEachAsync(IDriveDocs api, string docsFolderId, Func<string, Task> trash, CancellationToken ct)
    {
        var docs = new Dictionary<string, DriveFile>();
        foreach (var d in (await api.ListAsync(docsFolderId, ct)).Where(IsOurs)
                     .OrderBy(f => f.Created).ThenBy(f => f.Id, StringComparer.Ordinal))
            if (!docs.TryAdd(d.NoteId!, d)) await trash(d.Id);
        return docs;
    }

    /// <summary>
    /// Docs whose note is gone go to the Drive trash. The folder is read again first: the note may have come from another device
    /// after this sync read it. A note that only has no transcript right now keeps its doc, and an empty folder looks more like a
    /// read problem than like "everything was deleted" (the rule of the sync).
    /// </summary>
    static async Task TrashOrphansAsync(IDriveDocs api, string folderId, Dictionary<string, DriveFile> docs, List<Wanted> wanted, Func<string, Task> trash, CancellationToken ct)
    {
        var known = wanted.Select(w => w.NoteId).ToHashSet();
        var orphans = docs.Values.Where(d => !known.Contains(d.NoteId!)).ToList();
        if (orphans.Count == 0) return;
        var notes = NotesIn(await api.ListAsync(folderId, ct));
        if (notes.Count == 0) return;
        foreach (var d in orphans.Where(d => !notes.Contains(d.NoteId))) await trash(d.Id);
    }

    /// <summary>The transcript as it is on Drive, not the local file: that one may already be changed again.</summary>
    static async Task<string> ReadAsync(IDriveDocs api, string fileId, CancellationToken ct)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "jotter-doc-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await api.DownloadAsync(fileId, tmp, ct);
            return await File.ReadAllTextAsync(tmp, ct);
        }
        finally { try { File.Delete(tmp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>
    /// The transcript as HTML for Drive's conversion: one paragraph per line. Everything outside ASCII is written as a character
    /// reference, so that no guess about the encoding can spoil an umlaut.
    /// </summary>
    public static string Html(string text)
    {
        var html = new StringBuilder("<html><body style=\"font-family:Arial;font-size:11pt\">");
        foreach (var line in text.TrimStart('\uFEFF').ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'))
        {
            html.Append("<p>");
            if (line.Trim().Length == 0) html.Append("<br>");
            else foreach (var r in line.EnumerateRunes())
                switch (r.Value)
                {
                    case '&': html.Append("&amp;"); break;
                    case '<': html.Append("&lt;"); break;
                    case '>': html.Append("&gt;"); break;
                    case < 128: html.Append((char)r.Value); break;
                    default: html.Append("&#").Append(r.Value.ToString(CultureInfo.InvariantCulture)).Append(';'); break;
                }
            html.Append("</p>");
        }
        return html.Append("</body></html>").ToString();
    }
}
