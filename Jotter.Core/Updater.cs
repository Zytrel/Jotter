using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jotter.Core;

/// <summary>A version such as "1.0.0-Alpha3" (an optional leading "v" is ignored). Ordered like semantic versioning: a release is newer than its pre-releases.</summary>
public sealed class AppVersion : IComparable<AppVersion>
{
    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    /// <summary>Pre-release tag ("Alpha3"); empty for a stable release.</summary>
    public string Pre { get; }
    public bool IsPrerelease => Pre.Length > 0;

    AppVersion(int major, int minor, int patch, string pre) { Major = major; Minor = minor; Patch = patch; Pre = pre; }

    static readonly Regex Pattern = new(@"^v?(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:-([0-9A-Za-z.\-]+))?(?:\+[0-9A-Za-z.\-]+)?$", RegexOptions.Compiled);

    public static AppVersion? TryParse(string? text)
    {
        if (text == null) return null;
        var m = Pattern.Match(text.Trim());
        if (!m.Success) return null;
        static int N(Group g) => g.Success ? int.Parse(g.Value) : 0;
        try { return new AppVersion(N(m.Groups[1]), N(m.Groups[2]), N(m.Groups[3]), m.Groups[4].Success ? m.Groups[4].Value : ""); }
        catch (OverflowException) { return null; }
    }

    public int CompareTo(AppVersion? o)
    {
        if (o == null) return 1;
        var c = Major.CompareTo(o.Major);
        if (c == 0) c = Minor.CompareTo(o.Minor);
        if (c == 0) c = Patch.CompareTo(o.Patch);
        if (c != 0) return c;
        if (Pre.Length == 0 && o.Pre.Length == 0) return 0;
        if (Pre.Length == 0) return 1;     // stable beats pre-release
        if (o.Pre.Length == 0) return -1;
        return ComparePre(Pre, o.Pre);
    }

    /// <summary>Dot separated identifiers; numbers compare as numbers, others as text, and "Alpha10" counts after "Alpha9" (trailing digits are numeric).</summary>
    static int ComparePre(string a, string b)
    {
        var x = a.Split('.'); var y = b.Split('.');
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var c = CompareId(x[i], y[i]);
            if (c != 0) return c;
        }
        return x.Length.CompareTo(y.Length);
    }

    static int CompareId(string a, string b)
    {
        var (pa, na) = Split(a); var (pb, nb) = Split(b);
        var c = string.Compare(pa, pb, StringComparison.OrdinalIgnoreCase);
        if (c != 0) return pa.Length == 0 ? -1 : pb.Length == 0 ? 1 : c;   // a purely numeric identifier is lower than a text one
        return na.CompareTo(nb);
    }

    static (string Prefix, long Number) Split(string id)
    {
        var i = id.Length;
        while (i > 0 && char.IsDigit(id[i - 1])) i--;
        var digits = id[i..];
        return (id[..i], digits.Length == 0 || digits.Length > 15 ? 0 : long.Parse(digits));
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (Pre.Length > 0 ? "-" + Pre : "");
}

/// <summary>Which versions are offered as updates. Each channel includes the ones before it.</summary>
public enum ReleaseChannel { Release, Beta, Alpha }

public static class ReleaseChannels
{
    public const string Release = "release", Beta = "beta", Alpha = "alpha";

    static readonly Regex BetaName = new(@"^beta\.?\d*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>The channel a setting names; anything unknown is the careful one, Release.</summary>
    public static ReleaseChannel Parse(string? setting)
        => string.Equals(setting, Alpha, StringComparison.OrdinalIgnoreCase) ? ReleaseChannel.Alpha
         : string.Equals(setting, Beta, StringComparison.OrdinalIgnoreCase) ? ReleaseChannel.Beta : ReleaseChannel.Release;

    /// <summary>
    /// The smallest channel that offers a version, decided by its name ("-Beta2", "-Alpha1", none). Anything unclear (another
    /// suffix, or no suffix although GitHub marks it as pre-release) is only offered on Alpha, which gets every version.
    /// </summary>
    public static ReleaseChannel Of(AppVersion version, bool flaggedPrerelease)
    {
        if (!version.IsPrerelease) return flaggedPrerelease ? ReleaseChannel.Alpha : ReleaseChannel.Release;
        return BetaName.IsMatch(version.Pre) ? ReleaseChannel.Beta : ReleaseChannel.Alpha;
    }

    /// <summary>Whether a found release may be offered on this channel (also for one kept from an earlier check).</summary>
    public static bool Offers(string? setting, UpdateInfo u)
        => AppVersion.TryParse(u.Tag) is { } v && Of(v, u.Prerelease && !v.IsPrerelease) <= Parse(setting);
}

/// <summary>A newer release found on GitHub. Plain properties so it can be kept in the settings file.</summary>
public sealed class UpdateInfo
{
    public string Version { get; set; } = "";
    public string Tag { get; set; } = "";
    public bool Prerelease { get; set; }
    /// <summary>Release page in the browser.</summary>
    public string PageUrl { get; set; } = "";
    public string AssetName { get; set; } = "";
    public string AssetUrl { get; set; } = "";
    public long AssetSize { get; set; }
    /// <summary>"sha256:..." as reported by GitHub for the asset; empty when GitHub gives none (then nothing is installed automatically).</summary>
    public string Digest { get; set; } = "";
}

public sealed record UpdateResult(UpdateInfo? Update, string? Error);

/// <summary>
/// Looks on the GitHub releases of Jotter for a newer version. The only request is one GET of the public release list
/// (no account, nothing about the user or the installation is sent besides the usual User-Agent "Jotter/1.0").
/// </summary>
/// <summary>Asset rule without a way to start it: the update is only offered, the user installs it.</summary>
sealed class NoSelfInstall(Regex name) : IUpdateInstaller
{
    public Regex AssetName => name;
    public void Start(string path) => throw new PlatformNotSupportedException("This platform cannot start the installer by itself.");
}

public static class UpdateChecker
{
    public const string Repo = "Zytrel/Jotter";
    public static string ListUrl => $"https://api.github.com/repos/{Repo}/releases?per_page=100";
    /// <summary>The installer built by installer/build-installer.ps1 for a Release build.</summary>
    public static readonly Regex WindowsInstallerName = new(@"^Jotter-Setup-v.+-Release\.exe$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    /// <summary>The platform's installer rule; the UI sets it at start-up (default: the Windows installer name, nothing can be started).</summary>
    public static IUpdateInstaller Installer { get; set; } = new NoSelfInstall(WindowsInstallerName);
    static readonly string[] AllowedDownloadHosts = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    /// <summary>True when the check may happen now: at most once a day, unless the last attempt is in the future (clock change).</summary>
    public static bool Due(DateTime last, DateTime now) => last > now || now - last >= TimeSpan.FromHours(24);

    public static async Task<UpdateResult> CheckAsync(string currentVersion, string channel, CancellationToken ct, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        try
        {
            using var http = ApiHttp.Create(timeout ?? TimeSpan.FromSeconds(20), handler);
            using var req = new HttpRequestMessage(HttpMethod.Get, ListUrl);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return new(null, $"HTTP {(int)resp.StatusCode}");
            return new(Pick(await resp.Content.ReadAsStringAsync(ct), currentVersion, channel), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        // Everything else is a failed check, also the HttpClient timeout (a TaskCanceledException): thrown out of a timer tick or a
        // button click it would end the app with the crash dialog.
        catch (Exception ex) { Log.Info("Update check failed: " + ex.Message); return new(null, ex.Message); }
    }

    /// <summary>The newest release that is newer than <paramref name="currentVersion"/> and allowed by the channel, or null.</summary>
    public static UpdateInfo? Pick(string json, string currentVersion, string channel, IUpdateInstaller? installer = null)
    {
        var assetName = (installer ?? Installer).AssetName;
        var current = AppVersion.TryParse(currentVersion);
        if (current == null) return null;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        UpdateInfo? best = null; AppVersion? bestVersion = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (Bool(r, "draft")) continue;
            var tag = Str(r, "tag_name");
            var v = AppVersion.TryParse(tag);
            if (v == null) continue;
            var pre = Bool(r, "prerelease") || v.IsPrerelease;
            if (ReleaseChannels.Of(v, Bool(r, "prerelease")) > ReleaseChannels.Parse(channel)) continue;
            if (v.CompareTo(current) <= 0 || (bestVersion != null && v.CompareTo(bestVersion) <= 0)) continue;
            var info = new UpdateInfo { Version = v.ToString(), Tag = tag, Prerelease = pre, PageUrl = SafePage(Str(r, "html_url"), tag) };
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    var name = Str(a, "name");
                    if (!assetName.IsMatch(name)) continue;
                    info.AssetName = name; info.AssetUrl = Str(a, "browser_download_url");
                    info.AssetSize = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                    info.Digest = Str(a, "digest");
                    break;
                }
            best = info; bestVersion = v;
        }
        return best;
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
    static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;

    /// <summary>Only a link to this repository's release page is ever opened; anything else falls back to the tag URL.</summary>
    static string SafePage(string url, string tag)
        => url.StartsWith($"https://github.com/{Repo}/", StringComparison.Ordinal) ? url : $"https://github.com/{Repo}/releases/tag/{Uri.EscapeDataString(tag)}";

    /// <summary>Whether the installer of this release may be downloaded and started by Jotter: right file name, a GitHub download address and a checksum to verify against.</summary>
    public static bool CanInstall(UpdateInfo u, IUpdateInstaller? installer = null)
        => (installer ?? Installer).AssetName.IsMatch(u.AssetName) && u.AssetSize > 0 && IsAllowedUrl(u.AssetUrl)
           && u.AssetUrl.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.Ordinal)
           && u.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && u.Digest.Length == 7 + 64;

    static bool IsAllowedUrl(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && AllowedDownloadHosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Downloads the installer into <paramref name="folder"/> and checks it: size and SHA-256 must match what GitHub reports for
    /// the release asset. A file that does not match is deleted and an exception is thrown. Returns the path of the verified file.
    /// </summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, string folder, Action<long, long>? progress, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        if (!CanInstall(u)) throw new InvalidOperationException("This release has no installer that can be verified.");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, Path.GetFileName(u.AssetName));
        var part = path + ".part";
        try
        {
            using var http = ApiHttp.Create(TimeSpan.FromMinutes(15), handler);
            using var resp = await http.GetAsync(u.AssetUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            // Redirects (GitHub hands the file out from its CDN) must stay on GitHub hosts.
            if (resp.RequestMessage?.RequestUri is { } final && !IsAllowedUrl(final.ToString())) throw new InvalidOperationException("The download was redirected to an unexpected address.");
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buf = new byte[81920]; long done = 0; int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n; progress?.Invoke(done, u.AssetSize);
                }
            }
            if (new FileInfo(part).Length != u.AssetSize) throw new InvalidDataException("The downloaded installer has the wrong size.");
            await using (var fs = File.OpenRead(part))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
                if (!string.Equals(hash, u.Digest[7..], StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The downloaded installer does not match its checksum.");
            }
            File.Move(part, path, true);
            return path;
        }
        catch { try { File.Delete(part); } catch { } throw; }
    }
}
