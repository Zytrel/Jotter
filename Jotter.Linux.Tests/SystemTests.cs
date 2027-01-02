using System.Diagnostics;
using Jotter.Core;

namespace Jotter.Linux.Tests;

public sealed class SystemTests : InFolder
{
    [Fact] public void The_trash_keeps_the_file_and_where_it_was()
    {
        var home = At("Trash");
        var trash = new FreedesktopTrash(home, _ => "/");
        var path = Path.Combine(Directory.CreateDirectory(At("Meine Notizen")).FullName, "2026-12-05 1404 - Ü 100%.m4a");
        foreach (var text in new[] { "first", "second" }) { File.WriteAllText(path, text); trash.Remove(path); Assert.False(File.Exists(path)); }
        Assert.Equal("first", File.ReadAllText(Path.Combine(home, "files", "2026-12-05 1404 - Ü 100%.m4a")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(home, "files", "2026-12-05 1404 - Ü 100%.2.m4a")));
        var note = File.ReadAllLines(Path.Combine(home, "info", "2026-12-05 1404 - Ü 100%.2.m4a.trashinfo"));
        Assert.Equal("[Trash Info]", note[0]);
        Assert.Equal("Path=" + Dir + "/Meine%20Notizen/2026-12-05%201404%20-%20%C3%9C%20100%25.m4a", note[1]);
        Assert.Matches(@"^DeletionDate=\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d$", note[2]);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, new DirectoryInfo(home).UnixFileMode);
        Assert.Throws<FileNotFoundException>(() => trash.Remove(path));
    }

    [Fact] public void A_file_on_another_disk_goes_to_the_trash_of_that_disk()
    {
        var disk = Directory.CreateDirectory(At("disk")).FullName;
        var trash = new FreedesktopTrash(At("Trash"), p => p.StartsWith(disk) ? disk : "/");
        File.WriteAllText(Path.Combine(disk, "a.txt"), "a");
        trash.Remove(Path.Combine(disk, "a.txt"));
        var there = Assert.Single(Directory.GetDirectories(disk, ".Trash-*"));
        Assert.True(File.Exists(Path.Combine(there, "files", "a.txt")));
        Assert.Contains("Path=a.txt", File.ReadAllLines(Path.Combine(there, "info", "a.txt.trashinfo")));
        Assert.Equal("/proc", FreedesktopTrash.MountOf("/proc/1/status"));
    }

    [Fact] public void Autostart_writes_an_entry_that_runs_the_program()
    {
        var a = new LinuxAutostart(At("autostart"), "/opt/My \"Apps\"/100%/$Jotter");
        Assert.False(a.IsEnabled());
        a.Set(true);
        Assert.True(a.IsEnabled());
        var file = Assert.Single(Directory.GetFiles(At("autostart")));
        Assert.Contains("""Exec="/opt/My \\"Apps\\"/100%%/\\$Jotter" --autostart""", File.ReadAllText(file));
        File.AppendAllText(file, "X-GNOME-Autostart-enabled=false\n");   // switched off in the settings of the desktop
        Assert.False(a.IsEnabled());
        a.Set(true);
        Assert.True(a.IsEnabled());
        a.Set(false);
        Assert.Empty(Directory.GetFiles(At("autostart")));
        a.Set(false);
    }

    string Card(string address, string vendor, string device, string cls = "0x030000", long? vram = null)
    {
        var d = Directory.CreateDirectory(Path.Combine(At("pci"), address)).FullName;
        File.WriteAllText(Path.Combine(d, "class"), cls + "\n"); File.WriteAllText(Path.Combine(d, "vendor"), vendor + "\n"); File.WriteAllText(Path.Combine(d, "device"), device + "\n");
        if (vram != null) File.WriteAllText(Path.Combine(d, "mem_info_vram_total"), vram + "\n");
        return d;
    }

    LinuxGpuDetector Detector(string? nvidia = null)
    {
        File.WriteAllText(At("pci.ids"), "# list\n1002  Advanced Micro Devices, Inc. [AMD/ATI]\n\t73df  Navi 22 [Radeon RX 6700/6700 XT]\n\t\t1002 0001  A board\n10de  NVIDIA Corporation\n\t2504  GA106 [GeForce RTX 3060 Lite Hash Rate]\n8086  Intel Corporation\n\t9a49  TigerLake-LP GT2 [Iris Xe Graphics]\n");
        return new LinuxGpuDetector(At("pci"), [At("none"), At("pci.ids")], () => nvidia);
    }

    [Fact] public void The_graphics_card_with_the_most_memory()
    {
        Assert.Null(Detector().Detect());
        Card("0000:00:1f.3", "0x8086", "0x1111", cls: "0x040300");   // sound
        Assert.Null(Detector().Detect());
        Card("0000:00:02.0", "0x8086", "0x9a49");
        Assert.Equal(new GpuInfo("Intel Iris Xe Graphics", 0), Detector().Detect());
        Card("0000:03:00.0", "0x1002", "0x73df", vram: 12868124672);
        Assert.Equal(new GpuInfo("AMD Radeon RX 6700/6700 XT", 12272), Detector().Detect());
        Card("0000:04:00.0", "0x10de", "0x2504");
        Assert.Equal(new GpuInfo("NVIDIA GeForce RTX 3090", 24576), Detector("NVIDIA GeForce GT 710, 2048, 1\nNVIDIA GeForce RTX 3090, 24576, 811\n").Detect());
        Assert.Equal(811, Detector("NVIDIA GeForce RTX 3090, 24576, 811\n").UsedMb());
        Assert.Null(Detector().UsedMb());
        File.WriteAllText(Path.Combine(At("pci"), "0000:03:00.0", "mem_info_vram_used"), "1073741824\n");
        Assert.Equal(1024, Detector("No devices were found").UsedMb());
    }

    [Fact] public async Task A_second_start_shows_the_first()
    {
        var shown = 0;
        using (var first = SingleInstance.Claim(Dir)!)
        {
            first.ShowRequested += () => Interlocked.Increment(ref shown);
            Assert.Null(SingleInstance.Claim(Dir));
            Assert.Null(SingleInstance.Claim(Dir));
            await Sounds.Until(() => shown == 2, "both asked");
        }
        File.WriteAllText(Path.Combine(Dir, "jotter.sock"), "left over");
        SingleInstance.Claim(Dir)!.Dispose();
    }

    [Fact] public void Secrets_come_back_only_with_the_key()
    {
        byte[] key = new byte[32], other = new byte[32];
        other[0] = 1;
        var store = new KeyringSecretStore(() => key);
        var kept = store.Protect("sk-geheim ü");
        Assert.DoesNotContain("geheim", kept);
        Assert.NotEqual(kept, store.Protect("sk-geheim ü"));
        Assert.Equal("sk-geheim ü", new KeyringSecretStore(() => key).Unprotect(kept));
        Assert.Equal("", new KeyringSecretStore(() => other).Unprotect(kept));
        foreach (var odd in new[] { "", "k1:", "k1:AAAA", "k1:###", "something else" }) Assert.Equal("", store.Unprotect(odd));
        Assert.Equal("", store.Protect(""));
        Assert.True(store.CanRead);
    }

    [Fact] public void Without_a_keyring_a_secret_works_until_the_end_and_is_never_kept_readable()
    {
        var store = new KeyringSecretStore(() => throw new InvalidOperationException("no keyring"));
        Assert.False(store.CanRead);
        var kept = store.Protect("sk-geheim");
        Assert.Equal("sk-geheim", store.Unprotect(kept));
        Assert.Equal("", new KeyringSecretStore(() => null).Unprotect(kept));
        Assert.Equal("", new KeyringSecretStore(() => new byte[32]).Unprotect(kept));
    }

    /// <summary>GNOME Keyring on a bus of its own; KWallet and KeePassXC speak the same protocol.</summary>
    [Fact] public void The_key_lies_in_the_keyring()
    {
        var old = Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS");
        var address = "unix:path=" + At("bus");
        // Starts nothing by itself: another keyring, without a password yet, would come up and ask for one.
        File.WriteAllText(At("bus.conf"), $"""<busconfig><type>session</type><listen>{address}</listen><policy context="default"><allow send_destination="*" eavesdrop="true"/><allow eavesdrop="true"/><allow own="*"/></policy></busconfig>""");
        var bus = Start("dbus-daemon", "--nofork", "--config-file=" + At("bus.conf"));
        Process? keyring = null;
        try
        {
            for (var i = 0; i < 200 && !File.Exists(At("bus")); i++) Thread.Sleep(25);
            keyring = Start("gnome-keyring-daemon", "--foreground", "--components=secrets", "--unlock");
            keyring.StandardInput.Write("password"); keyring.StandardInput.Close();
            Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", address);
            byte[]? first = null;
            for (var clock = Stopwatch.StartNew(); first == null;)
                try { first = Keyring.Key(); }
                catch (Exception) when (clock.Elapsed.TotalSeconds < 10) { Thread.Sleep(100); }   // it is still starting
            Assert.Equal(32, first.Length);
            Assert.Equal(first, Keyring.Key());
            Assert.Equal("x", new KeyringSecretStore().Unprotect(new KeyringSecretStore().Protect("x")));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS", old);
            foreach (var p in new[] { keyring, bus }) if (p is { HasExited: false }) { p.Kill(); p.WaitForExit(); }
        }

        Process Start(string program, params string[] args)
        {
            var start = new ProcessStartInfo(program) { RedirectStandardInput = true, RedirectStandardOutput = true };
            foreach (var a in args) start.ArgumentList.Add(a);
            start.Environment["DBUS_SESSION_BUS_ADDRESS"] = address; start.Environment["HOME"] = Dir; start.Environment["XDG_RUNTIME_DIR"] = Dir;
            start.Environment["XDG_DATA_HOME"] = At("data"); start.Environment.Remove("GNOME_KEYRING_CONTROL");
            return Process.Start(start)!;
        }
    }
}
