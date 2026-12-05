using Microsoft.Win32;

namespace Jotter.App;

/// <summary>Graphics card name and video memory, read from the Windows driver registry (the same place Device Manager uses).</summary>
public sealed record GpuInfo(string Name, long VramMb)
{
    const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    /// <summary>The adapter with the most video memory; null if nothing can be read. Never throws.</summary>
    public static GpuInfo? Detect()
    {
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(ClassKey);
            if (cls == null) return null;
            GpuInfo? best = null;
            foreach (var sub in cls.GetSubKeyNames())
            {
                if (!int.TryParse(sub, out _)) continue;   // skips "Properties" etc.
                using var k = cls.OpenSubKey(sub);
                var name = k?.GetValue("DriverDesc") as string;
                if (name == null) continue;
                long bytes = k!.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l,
                    byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                    _ => k.GetValue("HardwareInformation.MemorySize") is byte[] m && m.Length >= 4 ? BitConverter.ToUInt32(m, 0) : 0
                };
                var info = new GpuInfo(name, bytes / (1024 * 1024));
                if (best == null || info.VramMb > best.VramMb) best = info;
            }
            return best;
        }
        catch { return null; }
    }
}
