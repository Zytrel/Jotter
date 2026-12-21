using System.Text.Json;

namespace Jotter.Core;

/// <summary>
/// The Google OAuth "Desktop app" client (id + secret) that Jotter signs in with. Users just click "Sign in with Google": id and secret are compiled into the program (read from the git-ignored <c>google-client.json</c> in the repository root at build time, lightly obfuscated; see Jotter.Core.csproj). It can be provided or overridden next to the program as
/// <c>google-client.json</c> (either the file downloaded from Google Cloud, or <c>{"clientId":"…","clientSecret":"…"}</c>) or via the
/// environment variables JOTTER_GOOGLE_CLIENT_ID / JOTTER_GOOGLE_CLIENT_SECRET; then "Sign in with Google" needs no typing.
/// A desktop client's secret is not confidential in Google's model (it cannot be kept secret in a distributed app).
/// </summary>
public static class GoogleClientConfig
{
    public const string FileName = "google-client.json";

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

    /// <summary>The client built into the program (see Jotter.Core.csproj); ("", "") if the build had no google-client.json.</summary>
    static (string Id, string Secret) BuiltIn()
    {
        var d = GoogleClientBuiltIn.Data; var k = GoogleClientBuiltIn.Key;
        if (d.Length == 0 || d.Length != k.Length) return ("", "");
        var b = new byte[d.Length];
        for (int i = 0; i < b.Length; i++) b[i] = (byte)(d[i] ^ k[i] ^ (i * 31 + 7));
        var parts = System.Text.Encoding.UTF8.GetString(b).Split('\n');
        return parts.Length == 2 ? (parts[0], parts[1]) : ("", "");
    }

    /// <summary>The client: environment first, then a file in <paramref name="dir"/> (default: the program folder; optional override), else the built-in one.</summary>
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
        return BuiltIn();   // ("", "") when the build had no google-client.json: HasDefault stays false
    }

    static (string Id, string Secret)? cached;
    /// <summary>Loaded once per run.</summary>
    public static (string Id, string Secret) Default => cached ??= Load();
    public static bool HasDefault => Default.Id.Length > 0 && Default.Secret.Length > 0;
}
