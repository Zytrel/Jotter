using System.Net;

namespace Jotter.Core;

/// <summary>A newer version of a downloaded model is available on the server.</summary>
public sealed record ModelUpdate(string Name, string Url, string Path, string RemoteTag, long RemoteBytes);

/// <summary>
/// Looks (with a cheap HEAD request, no download) whether a model file on the server differs from the local copy.
/// A change of the file size is always an update; otherwise the ETag is compared with the one remembered in a small
/// ".etag" file next to the model. Offline or any error means "no update" (logged only). Never downloads or deletes anything.
/// </summary>
public static class ModelUpdates
{
    /// <summary>
    /// Which local models take part in the startup update check. A model is skipped when the user chose an API backend
    /// for that task (or switched the local AI off): it is then neither checked, offered nor downloaded.
    /// </summary>
    public static (bool Whisper, bool Llm) Wanted(bool checkSetting, bool apiTranscribe, bool apiText, bool useLlm)
        => (checkSetting && !apiTranscribe, checkSetting && !apiText && useLlm);

    public static async Task<ModelUpdate?> CheckAsync(string name, string url, string path, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        try
        {
            if (!File.Exists(path)) return null;   // not downloaded yet: the normal download fetches the current version
            using var http = handler == null ? new HttpClient() : new HttpClient(handler, false);
            http.Timeout = TimeSpan.FromSeconds(20);
            using var resp = await http.SendAsync(new HttpRequestMessage(HttpMethod.Head, url), ct);
            if (!resp.IsSuccessStatusCode) { Log.Info($"Model update check for {name}: HTTP {(int)resp.StatusCode}"); return null; }
            var bytes = resp.Content.Headers.ContentLength ?? -1;
            var tag = resp.Headers.ETag?.Tag ?? "";
            var tagFile = path + ".etag";
            var known = File.Exists(tagFile) ? File.ReadAllText(tagFile).Trim() : "";
            var local = new FileInfo(path).Length;
            if (bytes > 0 && bytes != local) return new ModelUpdate(name, url, path, tag, bytes);
            if (tag != "" && known != "" && known != tag) return new ModelUpdate(name, url, path, tag, bytes);
            if (tag != "" && known == "") File.WriteAllText(tagFile, tag);   // first check: remember the current version as baseline
            return null;
        }
        catch (Exception ex) { Log.Info($"Model update check for {name} skipped: {ex.Message}"); return null; }
    }

    /// <summary>Downloads the new version next to the old one and swaps it in only when complete (the old file stays usable until then).</summary>
    public static async Task ApplyAsync(ModelUpdate u, ProgressKind kind, Action<ProgressInfo>? report, CancellationToken ct)
    {
        await ModelDownloader.EnsureAsync(u.Url, u.Path, kind, report, ct, replace: true);
        if (u.RemoteTag != "") File.WriteAllText(u.Path + ".etag", u.RemoteTag);
    }
}
