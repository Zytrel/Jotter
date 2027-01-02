using System.Diagnostics;
using Jotter.Core;

namespace Jotter.Linux;

/// <summary>Reads the graphics card from what the kernel driver shows under /sys; for Nvidia, from the tool of its driver.</summary>
public sealed class LinuxGpuDetector : IGpuDetector
{
    const string Nvidia = "0x10de", Display = "0x03";
    readonly string devices;
    readonly string[] names;
    readonly Func<string?> nvidiaSmi;

    public LinuxGpuDetector() : this("/sys/bus/pci/devices", ["/usr/share/hwdata/pci.ids", "/usr/share/misc/pci.ids"], AskNvidia) { }

    internal LinuxGpuDetector(string devices, string[] names, Func<string?> nvidiaSmi) { this.devices = devices; this.names = names; this.nvidiaSmi = nvidiaSmi; }

    public GpuInfo? Detect()
    {
        try
        {
            GpuInfo? best = null;
            var nvidia = false;
            foreach (var d in Directory.Exists(devices) ? Directory.GetDirectories(devices) : [])
            {
                if (Value(d, "class")?.StartsWith(Display, StringComparison.Ordinal) != true) continue;
                var vendor = Value(d, "vendor") ?? "";
                if (vendor == Nvidia) nvidia = true;
                var memory = long.TryParse(Value(d, "mem_info_vram_total"), out var bytes) ? bytes / (1024 * 1024) : 0;   // amdgpu
                var info = new GpuInfo(Name(vendor, Value(d, "device") ?? ""), memory);
                if (best == null || info.VramMb > best.VramMb) best = info;
            }
            if (nvidia && nvidiaSmi() is { } lines)
                foreach (var (name, total, _) in Cards(lines))
                    if (best == null || total > best.VramMb) best = new GpuInfo(name, total);
            return best;
        }
        catch { return null; }
    }

    /// <summary>Video memory in use, in MB, on the card with the most of it; null where the driver does not tell. Never throws.</summary>
    public long? UsedMb()
    {
        try
        {
            (long Total, long Used)? best = null;
            var nvidia = false;
            foreach (var d in Directory.Exists(devices) ? Directory.GetDirectories(devices) : [])
            {
                if (Value(d, "class")?.StartsWith(Display, StringComparison.Ordinal) != true) continue;
                nvidia |= Value(d, "vendor") == Nvidia;
                if (long.TryParse(Value(d, "mem_info_vram_total"), out var total) && long.TryParse(Value(d, "mem_info_vram_used"), out var used) && !(best?.Total >= total)) best = (total, used);
            }
            if (nvidia && nvidiaSmi() is { } lines)
                foreach (var (_, total, used) in Cards(lines))
                    if (!(best?.Total >= total * 1024 * 1024)) best = (total * 1024 * 1024, used * 1024 * 1024);
            return best?.Used / (1024 * 1024);
        }
        catch { return null; }
    }

    /// <summary>"NVIDIA GeForce RTX 3060, 12288, 811", one card per line.</summary>
    static IEnumerable<(string Name, long TotalMb, long UsedMb)> Cards(string lines)
    {
        foreach (var line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (line.Split(',', StringSplitOptions.TrimEntries) is { Length: >= 3 } v && long.TryParse(v[^2], out var total) && long.TryParse(v[^1], out var used))
                yield return (string.Join(", ", v[..^2]), total, used);
    }

    static string? Value(string device, string name)
    {
        var file = Path.Combine(device, name);
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>From the list of PCI devices that distributions ship: "1002  Advanced Micro Devices..." and below it "\t73df  Navi 22 [Radeon RX 6700...]".</summary>
    string Name(string vendor, string device)
    {
        string v = vendor.Replace("0x", ""), d = device.Replace("0x", "");
        var maker = v switch { "10de" => "NVIDIA", "1002" => "AMD", "8086" => "Intel", _ => "" };
        if (names.FirstOrDefault(File.Exists) is { } list)
        {
            var inside = false;
            foreach (var line in File.ReadLines(list))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                if (line[0] != '\t') { if (inside) break; inside = line.StartsWith(v + "  ", StringComparison.OrdinalIgnoreCase); continue; }
                if (!inside || !line.StartsWith("\t" + d + "  ", StringComparison.OrdinalIgnoreCase)) continue;
                var name = line[(d.Length + 3)..].Trim();
                // The name on the box is in the brackets, the one of the chip in front of them.
                if (name.EndsWith(']') && name.LastIndexOf('[') is >= 0 and var at) name = name[(at + 1)..^1];
                return maker.Length > 0 && !name.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? maker + " " + name : name;
            }
        }
        return maker.Length > 0 ? maker + " graphics" : "Graphics card";
    }

    static string? AskNvidia()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("nvidia-smi", "--query-gpu=name,memory.total,memory.used --format=csv,noheader,nounits") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var text = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(5000)) { p.Kill(); return null; }
            return p.ExitCode == 0 ? text.Result : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }
}
