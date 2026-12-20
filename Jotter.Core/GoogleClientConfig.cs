using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// The Google OAuth "Desktop app" client (id + secret) that Jotter signs in with. Users just click "Sign in with Google": the ID is built in (<see cref="BuiltInId"/>), the secret ships with the program. It can be provided or overridden next to the program as
/// <c>google-client.json</c> (either the file downloaded from Google Cloud, or <c>{"clientId":"…","clientSecret":"…"}</c>) or via the
/// environment variables JOTTER_GOOGLE_CLIENT_ID / JOTTER_GOOGLE_CLIENT_SECRET; then "Sign in with Google" needs no typing.
/// A desktop client's secret is not confidential in Google's model (it cannot be kept secret in a distributed app).
/// </summary>
public static class GoogleClientConfig
{
    public const string FileName = "google-client.json";

    /// <summary>
    /// Client ID of the Jotter Google Cloud project (type "Desktop app"); a client ID is public. The matching secret is not kept in
    /// the repository (GitHub's push protection rejects it): it comes from <c>google-client.json</c> in the repository root, which is
    /// git-ignored, copied next to the program by the build and shipped by the installer.
    /// </summary>
    public const string BuiltInId = "256996675323-dgnuc8rjcrrjalhtkap3gdi2qtpu4mqo.apps.googleusercontent.com";

    /// <summary>Reads id and secret from a JSON text; ("", "") if it is neither of the two formats.</summary>
    public static (string Id, string Secret) Parse(string json)
    {
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            if (root.TryGetProperty("installed", out var inst)) root = inst;   // Google's download: {"installed":{"client_id":…}}
            string Get(params string[] names) => names.Select(n => root.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "").FirstOrDefault(x => x.Length > 0)?.Trim() ?? "";
            return (Get("client_id", "clientId"), Get("client_secret", "clientSecret"));
        }
        catch { return ("", ""); }
    }

    /// <summary>The client: environment first, then the file in <paramref name="dir"/> (default: the program folder), else the built-in ID without a secret.</summary>
    public static (string Id, string Secret) Load(string? dir = null)
    {
        var id = Environment.GetEnvironmentVariable("JOTTER_GOOGLE_CLIENT_ID") ?? "";
        var secret = Environment.GetEnvironmentVariable("JOTTER_GOOGLE_CLIENT_SECRET") ?? "";
        if (id.Length > 0 && secret.Length > 0) return (id.Trim(), secret.Trim());
        try
        {
            var path = Path.Combine(dir ?? AppContext.BaseDirectory, FileName);
            if (File.Exists(path)) return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) { Log.Info("Reading " + FileName + " failed: " + ex.Message); }
        return (BuiltInId, "");   // the secret is missing: HasDefault stays false
    }

    static (string Id, string Secret)? cached;
    /// <summary>Loaded once per run.</summary>
    public static (string Id, string Secret) Default => cached ??= Load();
    public static bool HasDefault => Default.Id.Length > 0 && Default.Secret.Length > 0;
}
