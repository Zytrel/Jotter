using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Jotter.Core;

public record DriveFile(string Id, string Name, string MimeType, long Size, string Md5, DateTime Created, DateTime Modified, bool Read = false)
{
    public string? AudioMark { get; init; }
    /// <summary>SHA-256 of the untouched original the edited file was made from (see <see cref="AudioEditHistory.OriginProperty"/>).</summary>
    public string? AudioOrigin { get; init; }
    /// <summary>The note this file belongs to (see <see cref="NoteIds"/>); null for a file uploaded before note ids existed.</summary>
    public string? NoteId { get; init; }
    /// <summary>What made this transcript (see <see cref="TranscriptSource.Property"/>).</summary>
    public string? Source { get; init; }
    /// <summary>What wrote the title in this transcript's name (see <see cref="TranscriptSource.TitleProperty"/>).</summary>
    public string? Titled { get; init; }
    /// <summary>The star of the note (see <see cref="Jotter.Core.Star.Property"/>).</summary>
    public string? Star { get; init; }
    /// <summary>On the folder of the Google Docs: the shared option (see <see cref="TranscriptDocs.FolderProperty"/>).</summary>
    public string? DocsMark { get; init; }
    /// <summary>On the folder of the Google Docs: whether they are to go (see <see cref="TranscriptDocs.TrashProperty"/>).</summary>
    public string? DocsTrash { get; init; }
    /// <summary>On a Google Doc made by Jotter: the transcript it was made from (see <see cref="TranscriptDocs.DocProperty"/>).</summary>
    public string? DocOf { get; init; }
    /// <summary>When the note was recorded, as fixed with the first upload (see <see cref="RecordedDate.Property"/>); as Drive has it, also when this version cannot read it.</summary>
    public string? Recorded { get; init; }
    /// <summary>SHA-256 of the content as Drive computed it (upper-case hex); "" when Drive gave none.</summary>
    public string Sha256 { get; init; } = "";
    /// <summary>Drive's id of the current content version; needed to keep it as the original before an edit replaces it.</summary>
    public string HeadRevision { get; init; } = "";
    /// <summary>The kept Drive version that holds the untouched original (see <see cref="OriginRevisionProperty"/>); null when none was kept.</summary>
    public string? OriginRevision { get; init; }
    /// <summary>The digest of the original that <see cref="OriginRevision"/> holds (<see cref="OriginShaProperty"/>); null when not recorded (older version).</summary>
    public string? OriginRevisionFor { get; init; }
    /// <summary>
    /// When this content was last changed on the device that uploaded it (see <see cref="EditedProperty"/>); null when the uploader did not record it.
    /// <see cref="Modified"/> is the time of the upload and also moves with every mark set on the file, so it says little about the age of the content.
    /// </summary>
    public DateTime? Edited { get; init; }
    /// <summary>Drive property written with every upload: "&lt;edit time, Unix ms&gt;|&lt;size&gt;". The size ties it to this content: an upload by an older version leaves the property behind, and it no longer counts.</summary>
    public const string EditedProperty = "jotterEdited";
    public static string EditedValue(DateTime editedUtc, long size) => $"{new DateTimeOffset(DateTime.SpecifyKind(editedUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds()}|{size}";
    /// <summary>Reads <see cref="EditedProperty"/>; null when it is missing, malformed or belongs to other content. Never later than the upload: a device clock that runs ahead cannot claim the future.</summary>
    public static DateTime? ParseEdited(string? value, long size, DateTime modified)
    {
        if (value == null) return null;
        var p = value.Split('|');
        if (p.Length != 2 || !long.TryParse(p[0], out var ms) || !long.TryParse(p[1], out var n) || n != size || ms <= 0 || ms > 253402300799999) return null;
        var at = DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
        return at > modified ? modified : at;
    }
    /// <summary>Drive property with the SHA-256 of the original in <see cref="OriginRevisionProperty"/>: a kept version only counts for that original.</summary>
    public const string OriginShaProperty = "jotterOriginSha";
    /// <summary>Drive property naming the version (kept forever) with the untouched original of an edited recording, so every device can restore it.</summary>
    public const string OriginRevisionProperty = "jotterOriginRev";
    public const string FolderMime = "application/vnd.google-apps.folder";
    public bool IsFolder => MimeType == FolderMime;
    public bool IsGoogleDoc => MimeType.StartsWith("application/vnd.google-apps.", StringComparison.Ordinal) && !IsFolder;
    /// <summary>Changes whenever the content changes (checksum when Drive has one).</summary>
    public string Fingerprint => $"{Md5}|{Size}|{Modified.Ticks}";

    /// <summary>
    /// True when <paramref name="stored"/> (a fingerprint from an earlier sync) still describes this file. With a checksum, the content decides:
    /// a metadata-only change (such as the read mark) moves the modified time but is no content change.
    /// </summary>
    public bool SameAs(string stored)
    {
        if (stored == Fingerprint) return true;
        if (Md5.Length == 0) return false;
        var p = stored.Split('|');
        return p.Length >= 2 && p[0] == Md5 && p[1] == Size.ToString();
    }
}

/// <summary>What the sync needs from Google Drive; a fake in the tests.</summary>
public interface IDriveApi
{
    /// <summary>All non-trashed items directly inside the folder.</summary>
    Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default);
    Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default);
    /// <summary>Uploads a new file; <paramref name="noteId"/> goes into its <see cref="NoteIds.Property"/>, <paramref name="recorded"/> into <see cref="RecordedDate.Property"/>.</summary>
    Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, string? recorded = null, CancellationToken ct = default);
    Task<DriveFile> UpdateContentAsync(string fileId, string localPath, CancellationToken ct = default);
    /// <summary>Gives the file another name (same id, same content), so devices that know it follow the rename instead of getting a second file.</summary>
    Task<DriveFile> RenameAsync(string fileId, string newName, CancellationToken ct = default);
    /// <summary>Moves the file to the Drive trash (recoverable), never deletes it for good.</summary>
    Task TrashAsync(string fileId, CancellationToken ct = default);
    /// <summary>Sets the note id of an existing file (only this property; content, name and the other properties stay).</summary>
    Task SetNoteIdAsync(string fileId, string noteId, CancellationToken ct = default);
    /// <summary>Keeps the version <paramref name="revisionId"/> forever (Drive would drop older versions after 30 days) and names it, with the
    /// digest of the original it holds, in <see cref="DriveFile.OriginRevisionProperty"/> and <see cref="DriveFile.OriginShaProperty"/>.</summary>
    Task KeepOriginalAsync(string fileId, string revisionId, string originSha256, CancellationToken ct = default);
    /// <summary>Downloads one stored version of the file.</summary>
    Task DownloadRevisionAsync(string fileId, string revisionId, string destPath, CancellationToken ct = default);
    /// <summary>Marks the file as read (the note was opened on some device); see <see cref="ReadMarks"/>.</summary>
    Task MarkReadAsync(string fileId, CancellationToken ct = default);
    /// <summary>Sets what made a transcript (only this property).</summary>
    Task SetSourceAsync(string fileId, string value, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>Sets the star of a note (only this property).</summary>
    Task SetStarAsync(string fileId, string value, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>The star a file has, also one in the Drive trash (which no listing shows); null when it has none or is gone.</summary>
    Task<string?> GetStarAsync(string fileId, CancellationToken ct = default) => Task.FromResult<string?>(null);
    /// <summary>One custom property of a file or folder; null when it has none.</summary>
    Task<string?> GetPropertyAsync(string fileId, string key, CancellationToken ct = default) => Task.FromResult<string?>(null);
    /// <summary>Sets one custom property of a file or folder (only this property).</summary>
    Task SetPropertyAsync(string fileId, string key, string value, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>Google Drive REST API v3 over plain HttpClient (no extra packages).</summary>
public class DriveClient(Func<CancellationToken, Task<string>> accessToken, HttpClient? http = null, string baseUrl = "https://www.googleapis.com") : IDriveDocs, IDriveChanges
{
    public AudioEditHistory? AudioHistory { get; init; }
    const string Fields = "id,name,mimeType,size,md5Checksum,sha256Checksum,headRevisionId,createdTime,modifiedTime,properties";
    /// <summary>One set of connections for all Drive requests of the app: a client of its own per sync opened new ones every two minutes.</summary>
    static readonly HttpClient Shared = new() { Timeout = TimeSpan.FromMinutes(10) };
    /// <summary>For sending a file's content: how long that may take depends on its size (<see cref="UploadLimit"/>), not on one fixed time.</summary>
    static readonly HttpClient SharedTransfers = new() { Timeout = Timeout.InfiniteTimeSpan };
    readonly HttpClient http = http ?? Shared;
    readonly HttpClient transfers = http ?? SharedTransfers;

    /// <summary>A download ends when no data came for this long (see <see cref="CopyAsync"/>).</summary>
    public TimeSpan StallLimit { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>The wait before a refused request is sent again; each further one is twice as long.</summary>
    public TimeSpan RetryPause { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the upload of a file of this size may take: ten minutes, and a minute more for every 2 MB (about 270 kbit/s still
    /// gets through). One fixed time cut a long recording off on a slow line, and every sync after it started over from the beginning.
    /// </summary>
    public static TimeSpan UploadLimit(long bytes) => TimeSpan.FromMinutes(10 + Math.Ceiling(Math.Max(0, bytes) / (2.0 * 1024 * 1024)));

    /// <summary>The same kind of failure as a request that ran into the client's time limit, so everything that handles that one handles this too.</summary>
    static TaskCanceledException TimedOut(string message) => new(message, new TimeoutException(message));

    public DriveClient(GoogleAuth auth) : this(auth.GetAccessTokenAsync) => TokenRejected = auth.Forget;

    /// <summary>Told the access token that Drive refused, so that the next request gets a new one (<see cref="GoogleAuth.Forget"/>).</summary>
    public Action<string>? TokenRejected { get; init; }

    /// <summary>How many requests of this client changed something on Drive (or tried to); 0 means Drive is as it was listed.</summary>
    public int Writes { get; private set; }

    async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct, HttpCompletionOption option = HttpCompletionOption.ResponseContentRead)
    {
        if (method != HttpMethod.Get) Writes++;   // counted when it starts: a request that failed may have arrived all the same
        // Retries rate limits and short server hiccups a few times, with growing pauses.
        var renewed = false;
        for (var attempt = 0; ; attempt++)
        {
            var token = await accessToken(ct);
            using var req = new HttpRequestMessage(method, url) { Content = content };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var resp = await http.SendAsync(req, option, ct);
            var code = (int)resp.StatusCode;
            if (resp.IsSuccessStatusCode) return resp;
            var body = await resp.Content.ReadAsStringAsync(ct);
            resp.Dispose();
            // The access token is kept for about an hour and can stop working before that (the PC clock was set back, Google
            // withdrew it): one try with a new one before this counts as "signed out", which the user would have to repair by hand.
            if (code == 401 && !renewed && content == null && TokenRejected is { } forget)
            {
                renewed = true; attempt--;
                forget(token);
                continue;
            }
            var retry = (code == 429 || code >= 500) && attempt < 3 && content == null;   // only requests without a body: a used body cannot be sent twice
            if (!retry) throw Error(code, body);
            await Task.Delay(RetryPause * Math.Pow(2, attempt), ct);
        }
    }

    static Exception Error(int code, string body)
    {
        string msg = body;
        try { msg = JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("message").GetString() ?? body; } catch { }
        if (code == 401) return new DriveAuthException("Google Drive refused the sign-in: " + msg, signInExpired: true);
        if (code == 403 && body.Contains("accessNotConfigured")) return new DriveAuthException("The Google Drive API is not switched on for your Google Cloud project (APIs & Services > Library > Google Drive API > Enable).");
        return new IOException($"Google Drive error {code}: {msg}");
    }

    static string Q(string s) => Uri.EscapeDataString(s);

    async Task<JsonElement> GetJsonAsync(string url, CancellationToken ct)
    {
        using var r = await SendAsync(HttpMethod.Get, url, null, ct);
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement.Clone();
    }

    public static DriveFile Parse(JsonElement f) => new(
        f.GetProperty("id").GetString()!, f.GetProperty("name").GetString() ?? "", f.TryGetProperty("mimeType", out var m) ? m.GetString() ?? "" : "",
        f.TryGetProperty("size", out var s) && long.TryParse(s.GetString(), out var n) ? n : 0,
        f.TryGetProperty("md5Checksum", out var md) ? md.GetString() ?? "" : "",
        f.TryGetProperty("createdTime", out var c) ? c.GetDateTime().ToUniversalTime() : DateTime.UtcNow,
        f.TryGetProperty("modifiedTime", out var mt) ? mt.GetDateTime().ToUniversalTime() : DateTime.UtcNow,
        f.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object && props.TryGetProperty(ReadMarks.Key, out var rv) && rv.GetString() == ReadMarks.Value)
    {
        AudioMark = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(AudioEditHistory.Property, out var mark)
            && mark.ValueKind == JsonValueKind.String ? mark.GetString() : null,
        AudioOrigin = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(AudioEditHistory.OriginProperty, out var origin)
            && origin.ValueKind == JsonValueKind.String ? origin.GetString() : null,
        NoteId = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(NoteIds.Property, out var note)
            && note.ValueKind == JsonValueKind.String && NoteIds.Valid(note.GetString()) ? note.GetString() : null,
        Source = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(TranscriptSource.Property, out var source)
            && source.ValueKind == JsonValueKind.String ? source.GetString() : null,
        Titled = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(TranscriptSource.TitleProperty, out var titled)
            && titled.ValueKind == JsonValueKind.String ? titled.GetString() : null,
        Star = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(Jotter.Core.Star.Property, out var star)
            && star.ValueKind == JsonValueKind.String ? star.GetString() : null,
        DocsMark = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(TranscriptDocs.FolderProperty, out var docsMark)
            && docsMark.ValueKind == JsonValueKind.String ? docsMark.GetString() : null,
        DocsTrash = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(TranscriptDocs.TrashProperty, out var docsTrash)
            && docsTrash.ValueKind == JsonValueKind.String ? docsTrash.GetString() : null,
        DocOf = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(TranscriptDocs.DocProperty, out var docOf)
            && docOf.ValueKind == JsonValueKind.String ? docOf.GetString() : null,
        Recorded = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(RecordedDate.Property, out var recorded)
            && recorded.ValueKind == JsonValueKind.String ? recorded.GetString() : null,
        Sha256 = f.TryGetProperty("sha256Checksum", out var sha) ? (sha.GetString() ?? "").ToUpperInvariant() : "",
        HeadRevision = f.TryGetProperty("headRevisionId", out var head) ? head.GetString() ?? "" : "",
        OriginRevision = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(DriveFile.OriginRevisionProperty, out var rev)
            && rev.ValueKind == JsonValueKind.String && IsRevisionId(rev.GetString()) ? rev.GetString() : null,
        OriginRevisionFor = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(DriveFile.OriginShaProperty, out var revSha)
            && revSha.ValueKind == JsonValueKind.String && revSha.GetString() is { Length: 64 } h && h.All(char.IsAsciiHexDigit) ? h.ToUpperInvariant() : null,
        Edited = props.ValueKind == JsonValueKind.Object && props.TryGetProperty(DriveFile.EditedProperty, out var edited) && edited.ValueKind == JsonValueKind.String
            ? DriveFile.ParseEdited(edited.GetString(), f.TryGetProperty("size", out var es) && long.TryParse(es.GetString(), out var en) ? en : 0,
                f.TryGetProperty("modifiedTime", out var em) ? em.GetDateTime().ToUniversalTime() : DateTime.UtcNow)
            : null
    };

    /// <summary>Drive's version ids are plain tokens; anything else in the property is ignored (it goes into a URL).</summary>
    public static bool IsRevisionId(string? id) => !string.IsNullOrEmpty(id) && id.Length <= 100 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public async Task<List<DriveFile>> ListAsync(string folderId, CancellationToken ct = default) => await ListAsync(folderId, null, ct);

    /// <summary>Lists the items of a folder; with <paramref name="onlyFolders"/> only sub-folders (for the folder picker).</summary>
    public async Task<List<DriveFile>> ListAsync(string folderId, bool? onlyFolders, CancellationToken ct = default)
    {
        var q = $"'{folderId.Replace("'", "\\'")}' in parents and trashed = false";
        if (onlyFolders == true) q += $" and mimeType = '{DriveFile.FolderMime}'";
        var result = new List<DriveFile>();
        string? page = null;
        do
        {
            var url = $"{baseUrl}/drive/v3/files?q={Q(q)}&fields={Q($"nextPageToken,files({Fields})")}&pageSize=1000&orderBy=name&supportsAllDrives=true&includeItemsFromAllDrives=true"
                      + (page != null ? "&pageToken=" + Q(page) : "");
            var j = await GetJsonAsync(url, ct);
            foreach (var f in j.GetProperty("files").EnumerateArray()) result.Add(Parse(f));
            page = j.TryGetProperty("nextPageToken", out var t) ? t.GetString() : null;
        } while (page != null);
        return result;
    }

    public async Task<string> StartPageTokenAsync(CancellationToken ct = default)
    {
        var j = await GetJsonAsync($"{baseUrl}/drive/v3/changes/startPageToken?supportsAllDrives=true", ct);
        return j.TryGetProperty("startPageToken", out var t) && t.GetString() is { Length: > 0 } token ? token : throw new IOException("Google Drive did not return a marker for its changes.");
    }

    /// <summary>One small request: only whether there is a change, not which. More pages or a missing new marker count as "changed".</summary>
    public async Task<(bool Changed, string? Next)> ChangedSinceAsync(string pageToken, CancellationToken ct = default)
    {
        var j = await GetJsonAsync($"{baseUrl}/drive/v3/changes?pageToken={Q(pageToken)}&pageSize=1&fields={Q("nextPageToken,newStartPageToken,changes(fileId)")}" +
                                   "&includeRemoved=true&supportsAllDrives=true&includeItemsFromAllDrives=true", ct);
        var any = j.TryGetProperty("changes", out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() > 0;
        var more = j.TryGetProperty("nextPageToken", out var n) && n.GetString() is { Length: > 0 };
        var next = j.TryGetProperty("newStartPageToken", out var s) ? s.GetString() : null;
        return any || more || string.IsNullOrEmpty(next) ? (true, null) : (false, next);
    }

    /// <summary>Name and type of one item ("root" is My Drive); used to check a pasted folder id/link.</summary>
    public async Task<DriveFile> GetAsync(string id, CancellationToken ct = default) =>
        Parse(await GetJsonAsync($"{baseUrl}/drive/v3/files/{Q(id)}?fields={Q(Fields)}&supportsAllDrives=true", ct));

    /// <summary>E-mail address of the signed-in account (shown in the settings).</summary>
    public async Task<string> AccountEmailAsync(CancellationToken ct = default)
    {
        var j = await GetJsonAsync($"{baseUrl}/drive/v3/about?fields=user(emailAddress)", ct);
        return j.TryGetProperty("user", out var u) && u.TryGetProperty("emailAddress", out var e) ? e.GetString() ?? "" : "";
    }

    /// <summary>The folder with this name directly in My Drive (the oldest one if there are several), created when missing. Same layout as the Android app.</summary>
    public async Task<DriveFile> FindOrCreateRootFolderAsync(string name, CancellationToken ct = default)
    {
        var q = $"name = '{name.Replace("\\", "\\\\").Replace("'", "\\'")}' and mimeType = '{DriveFile.FolderMime}' and 'root' in parents and trashed = false";
        var j = await GetJsonAsync($"{baseUrl}/drive/v3/files?q={Q(q)}&fields={Q($"files({Fields})")}&orderBy=createdTime", ct);
        var first = j.GetProperty("files").EnumerateArray().Select(Parse).FirstOrDefault();
        return first ?? await CreateFolderAsync("root", name, ct);
    }

    public async Task<DriveFile> CreateFolderAsync(string parentId, string name, CancellationToken ct = default)
    {
        var meta = JsonSerializer.Serialize(new { name, mimeType = DriveFile.FolderMime, parents = new[] { parentId } });
        using var r = await SendAsync(HttpMethod.Post, $"{baseUrl}/drive/v3/files?fields={Q(Fields)}&supportsAllDrives=true", new StringContent(meta, Encoding.UTF8, "application/json"), ct);
        return Parse(JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement);
    }

    public async Task<DriveFile> CreateMarkedFolderAsync(string parentId, string name, string key, string value, CancellationToken ct = default)
    {
        var meta = JsonSerializer.Serialize(new { name, mimeType = DriveFile.FolderMime, parents = new[] { parentId }, properties = new Dictionary<string, string> { [key] = value } });
        using var r = await SendAsync(HttpMethod.Post, $"{baseUrl}/drive/v3/files?fields={Q(Fields)}&supportsAllDrives=true", new StringContent(meta, Encoding.UTF8, "application/json"), ct);
        return Parse(JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement);
    }

    /// <summary>Sends HTML with the type of a Google Doc: Drive converts it (allowed with drive.file, like any file of the app).</summary>
    public async Task<DriveFile> WriteDocAsync(string? docId, string folderId, string name, string html, string noteId, string docOf, CancellationToken ct = default)
    {
        var meta = new Dictionary<string, object>
        {
            ["name"] = name, ["mimeType"] = TranscriptDocs.DocMime,
            ["properties"] = new Dictionary<string, string> { [NoteIds.Property] = noteId, [TranscriptDocs.DocProperty] = docOf },
        };
        if (docId == null) meta["parents"] = new[] { folderId };
        var body = new MultipartContent("related")
        {
            new StringContent(JsonSerializer.Serialize(meta), Encoding.UTF8, "application/json"),
            new StringContent(html, Encoding.UTF8, "text/html"),
        };
        using var r = await SendAsync(docId == null ? HttpMethod.Post : HttpMethod.Patch,
            $"{baseUrl}/upload/drive/v3/files{(docId == null ? "" : "/" + Q(docId))}?uploadType=multipart&fields={Q(Fields)}&supportsAllDrives=true", body, ct);
        return Parse(JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement);
    }

    public Task DownloadAsync(string fileId, string destPath, CancellationToken ct = default) =>
        DownloadUrlAsync($"{baseUrl}/drive/v3/files/{Q(fileId)}?alt=media&supportsAllDrives=true", destPath, ct);

    public Task DownloadRevisionAsync(string fileId, string revisionId, string destPath, CancellationToken ct = default) =>
        DownloadUrlAsync($"{baseUrl}/drive/v3/files/{Q(fileId)}/revisions/{Q(revisionId)}?alt=media&supportsAllDrives=true", destPath, ct);

    public async Task KeepOriginalAsync(string fileId, string revisionId, string originSha256, CancellationToken ct = default)
    {
        using (await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}/revisions/{Q(revisionId)}?fields=id",
            new StringContent("{\"keepForever\":true}", Encoding.UTF8, "application/json"), ct)) { }
        var body = JsonSerializer.Serialize(new { properties = new Dictionary<string, string> { [DriveFile.OriginRevisionProperty] = revisionId, [DriveFile.OriginShaProperty] = originSha256.ToUpperInvariant() } });
        using (await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields=id",
            new StringContent(body, Encoding.UTF8, "application/json"), ct)) { }
    }

    async Task DownloadUrlAsync(string url, string destPath, CancellationToken ct)
    {
        var tmp = destPath + ".download";
        try
        {
            using (var r = await SendAsync(HttpMethod.Get, url, null, ct, HttpCompletionOption.ResponseHeadersRead))
            await using (var src = await r.Content.ReadAsStreamAsync(ct))
            await using (var dst = File.Create(tmp))
                await CopyAsync(src, dst, ct);
            File.Move(tmp, destPath, overwrite: true);   // never a half-downloaded file under the real name
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    /// <summary>
    /// Copies a download. The time limit of a request only covers the wait for the start of the answer, so a line that went quiet
    /// in the middle (Wi-Fi gone, VPN stuck) held the sync, and every run after it, until the app was closed: now it ends after
    /// <see cref="StallLimit"/> without data, and the next sync tries again.
    /// </summary>
    async Task CopyAsync(Stream src, Stream dst, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buffer = new byte[81920];
        while (true)
        {
            stall.CancelAfter(StallLimit);
            int n;
            try { n = await src.ReadAsync(buffer, stall.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw TimedOut("Google Drive stopped sending data."); }
            if (n == 0) return;
            await dst.WriteAsync(buffer.AsMemory(0, n), ct);
        }
    }

    public Task<DriveFile> CreateAsync(string folderId, string name, string localPath, string? noteId = null, string? recorded = null, CancellationToken ct = default)
    {
        var metadata = new Dictionary<string, object> { ["name"] = name, ["parents"] = new[] { folderId } };
        var properties = new Dictionary<string, string>();
        if (noteId != null) properties[NoteIds.Property] = noteId;
        if (recorded != null) properties[RecordedDate.Property] = recorded;
        if (AudioHistory?.ExportMark(localPath) is { } mark)
        {
            properties[AudioEditHistory.Property] = mark.Mark;
            if (mark.Origin != null) properties[AudioEditHistory.OriginProperty] = mark.Origin;
        }
        if (EditedOf(localPath) is { } edited) properties[DriveFile.EditedProperty] = edited;
        if (properties.Count > 0) metadata["properties"] = properties;
        return UploadAsync(HttpMethod.Post, $"{baseUrl}/upload/drive/v3/files?uploadType=resumable&fields={Q(Fields)}&supportsAllDrives=true",
            JsonSerializer.Serialize(metadata), localPath, ct);
    }

    public Task<DriveFile> UpdateContentAsync(string fileId, string localPath, CancellationToken ct = default)
    {
        // A null property removes the mark on restore. Do not touch the read mark.
        var properties = new Dictionary<string, string?>();
        if (AudioHistory != null && Loudness.CanNormalize(localPath))
        {
            var mark = AudioHistory.ExportMark(localPath);
            properties[AudioEditHistory.Property] = mark?.Mark;
            properties[AudioEditHistory.OriginProperty] = mark?.Origin;
        }
        if (EditedOf(localPath) is { } edited) properties[DriveFile.EditedProperty] = edited;
        var metadata = properties.Count > 0 ? JsonSerializer.Serialize(new { properties }) : "{}";
        return UploadAsync(HttpMethod.Patch, $"{baseUrl}/upload/drive/v3/files/{Q(fileId)}?uploadType=resumable&fields={Q(Fields)}&supportsAllDrives=true", metadata, localPath, ct);
    }

    /// <summary>The edit time of the file about to go up, for <see cref="DriveFile.EditedProperty"/>; null when it cannot be read (the upload then fails by itself).</summary>
    static string? EditedOf(string localPath)
    {
        try { var info = new FileInfo(localPath); return info.Exists ? DriveFile.EditedValue(info.LastWriteTimeUtc, info.Length) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Resumable upload in two steps (start, then send the whole content); works for any file size.</summary>
    async Task<DriveFile> UploadAsync(HttpMethod method, string url, string metadata, string localPath, CancellationToken ct)
    {
        var mime = MimeFor(localPath);
        var start = new StringContent(metadata, Encoding.UTF8, "application/json");
        start.Headers.Add("X-Upload-Content-Type", mime);
        using var init = await SendAsync(method, url, start, ct);
        var session = init.Headers.Location ?? throw new IOException("Google Drive did not return an upload address.");
        // A transcript is read at once: open for the whole upload, it could not be replaced by an edit the user saves meanwhile.
        await using Stream file = NoteIds.IsTranscript(localPath) ? new MemoryStream(await File.ReadAllBytesAsync(localPath, ct)) : File.OpenRead(localPath);
        var content = new StreamContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue(mime);
        // The session URL carries its own authorization; a plain PUT, no retry of the stream.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(UploadLimit(file.Length));
        HttpResponseMessage sent;
        try { sent = await transfers.PutAsync(session, content, limit.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw TimedOut("The upload to Google Drive took too long."); }
        using var put = sent;
        var body = await put.Content.ReadAsStringAsync(ct);
        if (!put.IsSuccessStatusCode) throw Error((int)put.StatusCode, body);
        return Parse(JsonDocument.Parse(body).RootElement);
    }

    public async Task<DriveFile> RenameAsync(string fileId, string newName, CancellationToken ct = default)
    {
        using var r = await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields={Q(Fields)}",
            new StringContent(JsonSerializer.Serialize(new { name = newName }), Encoding.UTF8, "application/json"), ct);
        return Parse(JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement);
    }

    public async Task TrashAsync(string fileId, CancellationToken ct = default)
    {
        using var r = await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields=id",
            new StringContent("{\"trashed\":true}", Encoding.UTF8, "application/json"), ct);
    }

    public async Task SetNoteIdAsync(string fileId, string noteId, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { properties = new Dictionary<string, string> { [NoteIds.Property] = noteId } });
        using var r = await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields=id",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);
    }

    public async Task SetSourceAsync(string fileId, string value, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { properties = new Dictionary<string, string> { [TranscriptSource.Property] = value } });
        using var r = await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields=id",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);
    }

    public async Task SetStarAsync(string fileId, string value, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { properties = new Dictionary<string, string> { [Star.Property] = value } });
        using var r = await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields=id",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);
    }

    public async Task<string?> GetStarAsync(string fileId, CancellationToken ct = default) => (await GetAsync(fileId, ct)).Star;

    public async Task<string?> GetPropertyAsync(string fileId, string key, CancellationToken ct = default)
    {
        var j = await GetJsonAsync($"{baseUrl}/drive/v3/files/{Q(fileId)}?fields=properties&supportsAllDrives=true", ct);
        return j.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object
            && props.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    public async Task SetPropertyAsync(string fileId, string key, string value, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { properties = new Dictionary<string, string> { [key] = value } });
        using var r = await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields=id",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);
    }

    /// <summary>Sets the read mark as a public custom property (not appProperties: those are private to one OAuth client, and the apps use different ones).</summary>
    public async Task MarkReadAsync(string fileId, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new { properties = new Dictionary<string, string> { [ReadMarks.Key] = ReadMarks.Value } });
        using var r = await SendAsync(HttpMethod.Patch, $"{baseUrl}/drive/v3/files/{Q(fileId)}?supportsAllDrives=true&fields=id",
            new StringContent(body, Encoding.UTF8, "application/json"), ct);
    }

    public static string MimeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".m4a" => "audio/mp4", ".mp3" => "audio/mpeg", ".wav" => "audio/wav", ".aac" => "audio/aac", ".ogg" => "audio/ogg", ".flac" => "audio/flac",
        ".txt" => "text/plain", _ => "application/octet-stream"
    };
}
