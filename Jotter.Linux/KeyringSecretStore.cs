using System.Security.Cryptography;
using System.Text;
using Jotter.Core;
using Tmds.DBus.Protocol;

namespace Jotter.Linux;

/// <summary>
/// API keys and the Google sign-in, encrypted (AES-GCM) with a key that lies in the user's keyring (GNOME Keyring, KWallet, KeePassXC:
/// whatever answers as the freedesktop Secret Service). settings.json never holds anything readable.
/// Without a keyring nothing is kept unprotected instead: what is entered then works until Jotter is closed.
/// </summary>
public sealed class KeyringSecretStore : ISecretStore
{
    const string Kept = "k1:", ThisSession = "s1:";
    const int NonceSize = 12, TagSize = 16;

    readonly Func<byte[]?> readKey;
    readonly byte[] sessionKey = RandomNumberGenerator.GetBytes(32);
    readonly Lazy<byte[]?> key;

    public KeyringSecretStore() : this(() => Keyring.Key()) { }

    /// <param name="readKey">The key from the keyring, made if there was none; null without a keyring.</param>
    internal KeyringSecretStore(Func<byte[]?> readKey)
    {
        this.readKey = readKey;
        key = new(Load);
    }

    byte[]? Load()
    {
        try { return readKey(); }
        catch (Exception ex) { Log.Error("The keyring cannot be used; keys and the Google sign-in are only kept until Jotter closes", ex); return null; }
    }

    /// <summary>False without a keyring (or while it stays locked): a saved secret is then not wrong, it just cannot be read now.</summary>
    public bool CanRead => key.Value != null;

    public string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var (with, mark) = key.Value is { } k ? (k, Kept) : (sessionKey, ThisSession);
        var text = Encoding.UTF8.GetBytes(plain);
        var sealed_ = new byte[NonceSize + text.Length + TagSize];
        RandomNumberGenerator.Fill(sealed_.AsSpan(0, NonceSize));
        using var aes = new AesGcm(with, TagSize);
        aes.Encrypt(sealed_.AsSpan(0, NonceSize), text, sealed_.AsSpan(NonceSize, text.Length), sealed_.AsSpan(NonceSize + text.Length));
        return mark + Convert.ToBase64String(sealed_);
    }

    public string Unprotect(string protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue)) return "";
        var with = protectedValue.StartsWith(Kept, StringComparison.Ordinal) ? key.Value : protectedValue.StartsWith(ThisSession, StringComparison.Ordinal) ? sessionKey : null;
        if (with == null) return "";
        try
        {
            var sealed_ = Convert.FromBase64String(protectedValue[Kept.Length..]);
            var text = new byte[sealed_.Length - NonceSize - TagSize];
            using var aes = new AesGcm(with, TagSize);
            aes.Decrypt(sealed_.AsSpan(0, NonceSize), sealed_.AsSpan(NonceSize, text.Length), sealed_.AsSpan(NonceSize + text.Length), text);
            return Encoding.UTF8.GetString(text);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException or OverflowException)
        {
            Log.Info("A stored API key could not be decrypted (" + ex.GetType().Name + "); it was probably saved by another user, on another computer or without a keyring. Please enter it again.");
            return "";
        }
    }
}

/// <summary>Keeps one key in the user's keyring, over D-Bus.</summary>
static class Keyring
{
    const string Service = "org.freedesktop.secrets", ServicePath = "/org/freedesktop/secrets", Iface = "org.freedesktop.Secret.";
    static readonly Dictionary<string, string> Attributes = new() { ["application"] = "jotter", ["purpose"] = "settings-key" };
    /// <summary>The desktop may ask for the password of the keyring: the user gets this long to type it.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    /// <summary>The key, made and stored if there was none. Throws without a keyring, or when it stays locked.</summary>
    public static byte[] Key()
    {
        // Away from the caller's thread, which may be the one of the window: nothing of this must wait for it.
        return Task.Run(async () =>
        {
            var address = DBusAddress.Session ?? throw new InvalidOperationException("There is no session bus.");
            using var bus = new DBusConnection(address);
            await bus.ConnectAsync();
            return await KeyAsync(bus).WaitAsync(Patience);
        }).GetAwaiter().GetResult();
    }

    static async Task<byte[]> KeyAsync(DBusConnection bus)
    {
        var session = await bus.CallMethodAsync(Call(bus, ServicePath, "Service", "OpenSession", "sv", (ref MessageWriter w) => { w.WriteString("plain"); w.WriteVariantString(""); }),
            (Message m, object? _) => { var r = m.GetBodyReader(); r.ReadVariantValue(); return r.ReadObjectPathAsString(); }, null);

        var (open, locked) = await bus.CallMethodAsync(Call(bus, ServicePath, "Service", "SearchItems", "a{ss}", (ref MessageWriter w) => WriteAttributes(ref w)),
            (Message m, object? _) => { var r = m.GetBodyReader(); return (r.ReadArrayOfObjectPath(), r.ReadArrayOfObjectPath()); }, null);
        if (open.Length == 0 && locked.Length > 0)
        {
            await UnlockAsync(bus, locked[0].ToString());
            open = [locked[0]];
        }
        if (open.Length > 0)
        {
            var saved = await bus.CallMethodAsync(Call(bus, open[0].ToString(), "Item", "GetSecret", "o", (ref MessageWriter w) => w.WriteObjectPath(session)),
                (Message m, object? _) => { var r = m.GetBodyReader(); r.AlignStruct(); r.ReadObjectPathAsString(); r.ReadArrayOfByte(); return r.ReadArrayOfByte(); }, null);
            var key = Convert.FromBase64String(Encoding.ASCII.GetString(saved));
            if (key.Length == 32) return key;
        }

        var made = RandomNumberGenerator.GetBytes(32);
        var collection = await CollectionAsync(bus);
        await UnlockAsync(bus, collection);
        var prompt = await bus.CallMethodAsync(Call(bus, collection, "Collection", "CreateItem", "a{sv}(oayays)b", (ref MessageWriter w) =>
        {
            var properties = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart(); w.WriteString(Iface + "Item.Label"); w.WriteVariantString("Jotter");
            w.WriteDictionaryEntryStart(); w.WriteString(Iface + "Item.Attributes"); w.WriteSignature("a{ss}"); WriteAttributes(ref w);
            w.WriteDictionaryEnd(properties);
            w.WriteStructureStart();
            w.WriteObjectPath(session); w.WriteArray(Array.Empty<byte>()); w.WriteArray(Encoding.ASCII.GetBytes(Convert.ToBase64String(made))); w.WriteString("text/plain");
            w.WriteBool(true);
        }), (Message m, object? _) => { var r = m.GetBodyReader(); r.ReadObjectPathAsString(); return r.ReadObjectPathAsString(); }, null);
        await PromptAsync(bus, prompt);
        return made;
    }

    /// <summary>The keyring new secrets go to; made when the user has none yet.</summary>
    static async Task<string> CollectionAsync(DBusConnection bus)
    {
        var path = await bus.CallMethodAsync(Call(bus, ServicePath, "Service", "ReadAlias", "s", (ref MessageWriter w) => w.WriteString("default")),
            (Message m, object? _) => m.GetBodyReader().ReadObjectPathAsString(), null);
        if (path != "/") return path;
        var (made, prompt) = await bus.CallMethodAsync(Call(bus, ServicePath, "Service", "CreateCollection", "a{sv}s", (ref MessageWriter w) =>
        {
            var properties = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart(); w.WriteString(Iface + "Collection.Label"); w.WriteVariantString("Login");
            w.WriteDictionaryEnd(properties);
            w.WriteString("default");
        }), (Message m, object? _) => { var r = m.GetBodyReader(); return (r.ReadObjectPathAsString(), r.ReadObjectPathAsString()); }, null);
        var result = await PromptAsync(bus, prompt);
        return made != "/" ? made : result ?? throw new InvalidOperationException("The keyring made no collection.");
    }

    static async Task UnlockAsync(DBusConnection bus, string path)
    {
        var prompt = await bus.CallMethodAsync(Call(bus, ServicePath, "Service", "Unlock", "ao", (ref MessageWriter w) => w.WriteArray(new ObjectPath[] { new(path) })),
            (Message m, object? _) => { var r = m.GetBodyReader(); r.ReadArrayOfObjectPath(); return r.ReadObjectPathAsString(); }, null);
        await PromptAsync(bus, prompt);
    }

    /// <summary>Lets the desktop ask the user, if it wants to ("/" means it does not). Throws when the user says no.</summary>
    static async Task<string?> PromptAsync(DBusConnection bus, string prompt)
    {
        if (prompt == "/") return null;
        var answer = new TaskCompletionSource<(bool Dismissed, string? Result)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var _ = await bus.AddMatchAsync(new MatchRule { Type = MessageType.Signal, Path = prompt, Interface = Iface + "Prompt", Member = "Completed" },
            (Message m, object? _) =>
            {
                var r = m.GetBodyReader();
                var dismissed = r.ReadBool();
                var v = r.ReadVariantValue();
                return (dismissed, v.Type == VariantValueType.ObjectPath ? v.GetObjectPathAsString() : null);
            },
            n => { if (n.HasValue) answer.TrySetResult(n.Value); else answer.TrySetException(n.Exception); }, emitOnCapturedContext: false);
        await bus.CallMethodAsync(Call(bus, prompt, "Prompt", "Prompt", "s", (ref MessageWriter w) => w.WriteString("")));
        var (no, result) = await answer.Task;
        if (no) throw new InvalidOperationException("The keyring was not unlocked.");
        return result;
    }

    delegate void Body(ref MessageWriter writer);

    static MessageBuffer Call(DBusConnection bus, string path, string iface, string member, string signature, Body body)
    {
        var writer = bus.GetMessageWriter();   // a structure: no copy of it may be disposed as well
        try
        {
            writer.WriteMethodCallHeader(Service, path, Iface + iface, member, signature);
            body(ref writer);
            return writer.CreateMessage();
        }
        finally { writer.Dispose(); }
    }

    static void WriteAttributes(ref MessageWriter w)
    {
        var all = w.WriteDictionaryStart();
        foreach (var (name, value) in Attributes) { w.WriteDictionaryEntryStart(); w.WriteString(name); w.WriteString(value); }
        w.WriteDictionaryEnd(all);
    }
}
