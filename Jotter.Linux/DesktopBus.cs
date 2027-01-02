using Jotter.Core;
using Tmds.DBus.Protocol;

namespace Jotter.Linux;

/// <summary>Two questions to the desktop over the session bus: is there a tray, and please show this notification.</summary>
public static class DesktopBus
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>A panel that shows tray icons is running. Waits for the answer, a moment at most.</summary>
    public static bool HasTray()
    {
        try
        {
            return Task.Run(async () =>
            {
                using var bus = await ConnectAsync();
                return bus != null && await AskAsync(bus, "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s",
                    (ref MessageWriter w) => w.WriteString("org.kde.StatusNotifierWatcher"), m => m.GetBodyReader().ReadBool());
            }).Wait(Patience, out var there) && there;
        }
        catch (Exception ex) { Log.Info("Whether there is a tray could not be read: " + ex.GetBaseException().Message); return false; }
    }

    static bool Wait(this Task<bool> task, TimeSpan time, out bool answer) { var done = task.Wait(time); answer = done && task.Result; return done; }

    /// <summary>Returns at once; without a notification service nothing is shown.</summary>
    public static void Notify(string title, string text) => _ = Task.Run(async () =>
    {
        try
        {
            using var bus = await ConnectAsync();
            if (bus == null) return;
            await AskAsync(bus, "org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.Notifications", "Notify", "susssasa{sv}i",
                (ref MessageWriter w) =>
                {
                    w.WriteString("Jotter");
                    w.WriteUInt32(0);
                    w.WriteString("");   // no picture
                    w.WriteString(title);
                    w.WriteString(text);
                    w.WriteArray(Array.Empty<string>());
                    w.WriteDictionary(new Dictionary<string, VariantValue>());
                    w.WriteInt32(6000);
                }, m => m.GetBodyReader().ReadUInt32());
        }
        catch (Exception ex) { Log.Info("No notification: " + ex.Message); }
    });

    static async Task<DBusConnection?> ConnectAsync()
    {
        if (DBusAddress.Session is not { } address) return null;
        var bus = new DBusConnection(address);
        try { await bus.ConnectAsync(); return bus; }
        catch { bus.Dispose(); throw; }
    }

    delegate void Write(ref MessageWriter w);

    static Task<T> AskAsync<T>(DBusConnection bus, string service, string path, string iface, string member, string signature, Write body, Func<Message, T> read)
    {
        var w = bus.GetMessageWriter();
        try
        {
            w.WriteMethodCallHeader(service, path, iface, member, signature);
            body(ref w);
            return bus.CallMethodAsync(w.CreateMessage(), (Message m, object? _) => read(m), null).WaitAsync(Patience);
        }
        finally { w.Dispose(); }
    }
}
