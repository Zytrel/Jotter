using System.Security.Cryptography;
using System.Text;
using Jotter.Core;

namespace Jotter.App;

/// <summary>Windows implementation of <see cref="ISecretStore"/>: API keys encrypted with DPAPI (current user), so settings.json never contains a plain key.</summary>
public sealed class DpapiSecretStore : ISecretStore
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Jotter.ApiKey.v1");

    public string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(enc);
    }

    /// <summary>Returns "" if the value is empty or cannot be decrypted (e.g. settings copied to another user or PC).</summary>
    public string Unprotect(string protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), Entropy, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) { Log.Info("A stored API key could not be decrypted (" + ex.GetType().Name + "); it was probably saved by another Windows user or PC. Please enter it again."); return ""; }
    }
}
