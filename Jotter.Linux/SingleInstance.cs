using System.Net.Sockets;
using System.Text;
using Jotter.Core;

namespace Jotter.Linux;

/// <summary>
/// One Jotter per user. A second start only tells the running one to show itself, over a socket in the folder for such things, and
/// ends. A lock on a file next to it says who is first: the system drops it with the process, however that ends.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    readonly FileStream held;
    readonly Socket listener;
    readonly string address;

    /// <summary>A second start asked the window to come up. Raised on a thread of its own.</summary>
    public event Action? ShowRequested;

    static string Folder => Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } dir && Directory.Exists(dir) ? dir
        : Path.GetDirectoryName(Settings.LogPath)!;

    static string Name => Settings.ConfigName == "Debug" ? "jotter-debug" : "jotter";

    /// <summary>Null when Jotter runs already; it was asked to show itself then.</summary>
    public static SingleInstance? Claim(string? folder = null)
    {
        folder ??= Folder;
        Directory.CreateDirectory(folder);
        string lockFile = Path.Combine(folder, Name + ".lock"), address = Path.Combine(folder, Name + ".sock");
        FileStream held;
        try { held = new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { Ask(address); return null; }
        try { return new SingleInstance(held, address); }
        catch { held.Dispose(); throw; }
    }

    SingleInstance(FileStream held, string address)
    {
        this.held = held; this.address = address;
        File.Delete(address);   // left from one that was killed; whoever holds the lock may
        listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(address));
        listener.Listen(4);
        _ = Task.Run(ListenAsync);
    }

    async Task ListenAsync()
    {
        var buffer = new byte[16];
        while (true)
        {
            try
            {
                using var caller = await listener.AcceptAsync();
                var n = await caller.ReceiveAsync(buffer);
                if (Encoding.ASCII.GetString(buffer, 0, n) == "show") ShowRequested?.Invoke();
            }
            catch (ObjectDisposedException) { return; }
            catch (SocketException ex) { if (!held.CanRead) return; Log.Info("A second start could not be heard: " + ex.Message); await Task.Delay(200); }
        }
    }

    static void Ask(string address)
    {
        try
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            s.Connect(new UnixDomainSocketEndPoint(address));
            s.Send("show"u8);
        }
        catch (SocketException ex) { Log.Info("The running Jotter does not answer: " + ex.Message); }
    }

    public void Dispose()
    {
        held.Dispose();
        listener.Dispose();
        try { File.Delete(address); } catch (IOException) { }
    }
}
