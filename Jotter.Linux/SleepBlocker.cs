using System.Diagnostics;
using Jotter.Core;
using Tmds.DBus.Protocol;

namespace Jotter.Linux;

/// <summary>
/// Keeps the computer from going to sleep by itself. Desktops ask differently: KDE, Xfce and others listen on
/// org.freedesktop.PowerManagement, GNOME on its session manager; where neither answers, systemd is asked directly.
/// </summary>
sealed class SleepBlocker
{
    const string Reason = "Recording";
    readonly SemaphoreSlim one = new(1);
    DBusConnection? bus;      // the desktop forgets the request when this connection ends
    Process? inhibitor;
    bool wanted;

    /// <summary>Returns at once; the desktop is asked in the background.</summary>
    public void Set(bool on)
    {
        wanted = on;
        _ = Task.Run(async () =>
        {
            await one.WaitAsync();
            try { if (wanted) await HoldAsync(); else Release(); }
            catch (Exception ex) { Log.Info("The computer may go to sleep while recording: " + ex.Message); }
            finally { one.Release(); }
        });
    }

    async Task HoldAsync()
    {
        if (bus != null || inhibitor != null) return;
        if (DBusAddress.Session is { } address)
        {
            var b = new DBusConnection(address);
            try
            {
                await b.ConnectAsync();
                if (await AskAsync(b, "org.freedesktop.PowerManagement", "/org/freedesktop/PowerManagement/Inhibit", "org.freedesktop.PowerManagement.Inhibit", gnome: false)
                    || await AskAsync(b, "org.gnome.SessionManager", "/org/gnome/SessionManager", "org.gnome.SessionManager", gnome: true)) { bus = b; return; }
            }
            catch (Exception ex) when (ex is DBusConnectionException or IOException) { /* no bus */ }
            b.Dispose();
        }
        // Holds as long as "cat" runs, and that ends by itself together with Jotter: its input is closed then.
        var start = new ProcessStartInfo("systemd-inhibit") { RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in new[] { "--what=sleep:idle", "--who=Jotter", "--why=" + Reason, "--mode=block", "cat" }) start.ArgumentList.Add(a);
        inhibitor = Process.Start(start);
    }

    static async Task<bool> AskAsync(DBusConnection bus, string service, string path, string iface, bool gnome)
    {
        MessageBuffer Message()
        {
            using var w = bus.GetMessageWriter();
            w.WriteMethodCallHeader(service, path, iface, "Inhibit", gnome ? "susu" : "ss");
            w.WriteString("Jotter");
            if (gnome) w.WriteUInt32(0);   // no window
            w.WriteString(Reason);
            if (gnome) w.WriteUInt32(4);   // the session may not be suspended
            return w.CreateMessage();
        }
        try { await bus.CallMethodAsync(Message(), (Message m, object? _) => m.GetBodyReader().ReadUInt32(), null).WaitAsync(TimeSpan.FromSeconds(5)); return true; }
        catch (Exception ex) when (ex is DBusErrorReplyException or TimeoutException) { return false; }   // this desktop has no such service
    }

    void Release()
    {
        bus?.Dispose(); bus = null;
        if (inhibitor is not { } p) return;
        inhibitor = null;
        try { p.StandardInput.Close(); } catch (IOException) { }
        p.Dispose();
    }
}
