using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jotter.Core;

/// <summary>The sign-in is no longer valid (revoked, expired or never done); the user has to sign in again.</summary>
/// <param name="signInExpired">Google rejected the stored sign-in itself (revoked, expired, wrong client): the user has to sign in again.</param>
public class DriveAuthException(string message, bool signInExpired = false) : Exception(message)
{
    public bool SignInExpired { get; } = signInExpired;
}

/// <summary>
/// Google OAuth for desktop apps: the browser sign-in returns to a local loopback address (PKCE), and the long-lived refresh
/// token is then used to get short-lived access tokens. The client id/secret are those of a Google Cloud "Desktop app" client (see <see cref="GoogleClientConfig"/>).
/// </summary>
public class GoogleAuth(string clientId, string clientSecret, string refreshToken = "", HttpClient? http = null)
{
    /// <summary>
    /// Only files and folders that Jotter itself created (non-sensitive scope, so no Google verification is needed). Jotter's own folder
    /// "Jotter" and what the Jotter Android app uploads there are visible, because both clients belong to the same Google Cloud project.
    /// </summary>
    public const string Scope = "https://www.googleapis.com/auth/drive.file";
    const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    const string TokenUrl = "https://oauth2.googleapis.com/token";
    const string RevokeUrl = "https://oauth2.googleapis.com/revoke";

    static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(60) };
    readonly HttpClient http = http ?? SharedHttp;
    readonly SemaphoreSlim refreshing = new(1, 1);
    string? access;
    DateTime accessExpires = DateTime.MinValue;

    static readonly object sharedGate = new();
    static (string Key, GoogleAuth Auth)? shared;

    /// <summary>
    /// The sign-in for these credentials, the same object for as long as they stay the same: its access token lasts about an hour,
    /// so a sync every two minutes does not ask Google for a new one each time. Other credentials (signed in again, another
    /// account) get a new one, and the old token is forgotten.
    /// </summary>
    public static GoogleAuth For(string clientId, string clientSecret, string refreshToken)
    {
        var key = clientId + "\n" + clientSecret + "\n" + refreshToken;
        lock (sharedGate)
        {
            if (shared is { } s && s.Key == key) return s.Auth;
            var auth = new GoogleAuth(clientId, clientSecret, refreshToken);
            shared = (key, auth);
            return auth;
        }
    }

    public string RefreshToken { get; private set; } = refreshToken;
    public bool SignedIn => RefreshToken.Length > 0;

    public static (string Verifier, string Challenge) NewPkce()
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        return (verifier, Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))));
    }

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string BuildAuthUrl(string clientId, string redirectUri, string challenge, string state) =>
        AuthUrl + "?" + string.Join("&", new Dictionary<string, string>
        {
            ["client_id"] = clientId, ["redirect_uri"] = redirectUri, ["response_type"] = "code", ["scope"] = Scope,
            ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["state"] = state,
            ["access_type"] = "offline", ["prompt"] = "consent",   // consent: without it Google may not hand out a refresh token a second time
        }.Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value)));

    /// <summary>Opens the browser sign-in and waits for the answer. Returns the refresh token (also kept in <see cref="RefreshToken"/>).</summary>
    public async Task<string> SignInAsync(Action<string> openUrl, CancellationToken ct = default)
    {
        var port = FreePort();
        var redirect = $"http://127.0.0.1:{port}/";
        var (verifier, challenge) = NewPkce();
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));
        using var listener = new HttpListener();
        listener.Prefixes.Add(redirect);
        listener.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        using var reg = timeout.Token.Register(() => { try { listener.Close(); } catch { } });
        openUrl(BuildAuthUrl(clientId, redirect, challenge, state));

        HttpListenerContext ctx;
        try { ctx = await listener.GetContextAsync(); }
        catch (Exception) when (timeout.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            throw new DriveAuthException("The sign-in was not completed within 5 minutes.");
        }
        var q = ctx.Request.QueryString;
        var error = q["error"];
        var ok = error == null && q["state"] == state && !string.IsNullOrEmpty(q["code"]);
        var page = ok ? "Signed in. You can close this tab and return to Jotter." : "Sign-in failed. Please go back to Jotter and try again.";
        var bytes = Encoding.UTF8.GetBytes($"<!doctype html><meta charset=utf-8><title>Jotter</title><body style=\"font-family:Segoe UI,sans-serif;margin:3em\"><h2>Jotter</h2><p>{page}</p>");
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.OutputStream.Write(bytes);
        ctx.Response.Close();
        if (!ok) throw new DriveAuthException(error != null ? "Google refused the sign-in: " + error : "The sign-in answer was invalid.");

        var json = await PostFormAsync(TokenUrl, new()
        {
            ["client_id"] = clientId, ["client_secret"] = clientSecret, ["code"] = q["code"]!, ["code_verifier"] = verifier,
            ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code"
        }, ct);
        var rt = json.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? "" : "";
        if (rt.Length == 0) throw new DriveAuthException("Google did not return a refresh token. Remove Jotter under https://myaccount.google.com/permissions and sign in again.");
        RefreshToken = rt;
        Remember(json);
        return rt;
    }

    /// <summary>A valid access token; refreshed shortly before it expires.</summary>
    public async Task<string> GetAccessTokenAsync(CancellationToken ct = default)
    {
        // One at a time: the object is shared (see For), and two callers that find the token expired must not both fetch one.
        await refreshing.WaitAsync(ct);
        try
        {
            if (access != null && DateTime.UtcNow < accessExpires) return access;
            if (!SignedIn) throw new DriveAuthException("Not signed in to Google Drive.");
            var json = await PostFormAsync(TokenUrl, new()
            {
                ["client_id"] = clientId, ["client_secret"] = clientSecret, ["refresh_token"] = RefreshToken, ["grant_type"] = "refresh_token"
            }, ct);
            Remember(json);
            return access!;
        }
        finally { refreshing.Release(); }
    }

    /// <summary>
    /// Drive refused this access token although it should still be good: the next call asks Google for a new one. A token
    /// that was replaced meanwhile stays.
    /// </summary>
    public void Forget(string rejected) => Interlocked.CompareExchange(ref access, null, rejected);

    /// <summary>Tells Google to forget the refresh token (best effort), and forgets it here.</summary>
    public async Task SignOutAsync(CancellationToken ct = default)
    {
        var token = RefreshToken;
        RefreshToken = ""; access = null;
        if (token.Length == 0) return;
        try { await PostFormAsync(RevokeUrl, new() { ["token"] = token }, ct); }
        catch (Exception ex) { Log.Info("Revoking the Google token failed (ignored): " + ex.Message); }
    }

    void Remember(JsonElement json)
    {
        access = json.GetProperty("access_token").GetString();
        var seconds = json.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
        accessExpires = DateTime.UtcNow.AddSeconds(Math.Max(0, seconds - 60));
    }

    async Task<JsonElement> PostFormAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var resp = await http.PostAsync(url, new FormUrlEncodedContent(form), ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (resp.IsSuccessStatusCode) return string.IsNullOrWhiteSpace(body) ? JsonDocument.Parse("{}").RootElement : JsonDocument.Parse(body).RootElement.Clone();
        var (err, desc) = ParseError(body);
        if (err is "invalid_grant" or "invalid_client" or "unauthorized_client") throw new DriveAuthException("The Google sign-in has expired or was revoked. Please sign in again in the Google Drive settings.", signInExpired: true);
        throw new DriveAuthException($"Google sign-in error ({(int)resp.StatusCode}): {err} {desc}".Trim());
    }

    static (string, string) ParseError(string body)
    {
        try
        {
            var j = JsonDocument.Parse(body).RootElement;
            return (j.TryGetProperty("error", out var e) ? e.ToString() : "", j.TryGetProperty("error_description", out var d) ? d.GetString() ?? "" : "");
        }
        catch { return ("", body.Length > 200 ? body[..200] : body); }
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }
}
