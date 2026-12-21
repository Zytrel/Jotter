namespace Jotter.Core;

/// <summary>
/// Protects secrets (API keys) before they are written to settings.json. The platform decides how: Windows uses DPAPI;
/// Linux libsecret and the Android Keystore are planned. The protected value is an opaque string.
/// </summary>
public interface ISecretStore
{
    /// <summary>Returns the opaque value to persist; "" for an empty secret.</summary>
    string Protect(string plain);
    /// <summary>Returns the secret, or "" if the value is empty or cannot be read on this machine or account.</summary>
    string Unprotect(string protectedValue);
    /// <summary>False when this store cannot read any secret at all (no platform store): an empty result then says nothing about the value.</summary>
    bool CanRead => true;
}

/// <summary>The store used by <see cref="ProviderConfig"/>. Each app sets its platform store once at startup.</summary>
public static class SecretStores
{
    /// <summary>Defaults to <see cref="UnavailableSecretStore"/>, so a missing platform store never writes keys unprotected.</summary>
    public static ISecretStore Current { get; set; } = new UnavailableSecretStore();
}

/// <summary>Stores nothing: keys cannot be saved until a platform store is registered.</summary>
public sealed class UnavailableSecretStore : ISecretStore
{
    public string Protect(string plain) => "";
    public string Unprotect(string protectedValue) => "";
    public bool CanRead => false;
}
