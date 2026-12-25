using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using WF = System.Windows.Forms;

// usage: flash-probe <Jotter.App.exe> <outdir>
static class P
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, uint op);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    struct R { public int L, T, Rr, B; }

    static string exe, outDir; static int W, H;
    static volatile int pid; static volatile bool rec; static volatile string mark = "";
    static readonly List<(long t, byte[] px, string note)> frames = new();
    static Stopwatch sw = new();

    static List<(IntPtr h, string s)> Wins()
    {
        var l = new List<(IntPtr, string)>();
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var p);
            if (p != pid || !IsWindowVisible(h)) return true;
            var a = new StringBuilder(100); GetWindowText(h, a, 100); var c = new StringBuilder(100); GetClassName(h, c, 100);
            DwmGetWindowAttribute(h, 14, out var cl, 4); GetWindowRect(h, out var r);
            l.Add((h, $"[{a}|{c.ToString()[..Math.Min(14, c.Length)]} cloak={cl} {r.L},{r.T} {r.Rr - r.L}x{r.B - r.T}]")); return true;
        }, 0);
        return l;
    }

    static void Record()
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format32bppRgb);
        var screen = GetDC(0); ulong last = 0; string lastNote = null; int n = 0; long maxGap = 0, prev = 0;
        while (rec)
        {
            using (var g = Graphics.FromImage(bmp)) { var dc = g.GetHdc(); BitBlt(dc, 0, 0, W, H, screen, 0, 0, 0x00CC0020); g.ReleaseHdc(dc); }
            var t = sw.ElapsedMilliseconds; maxGap = Math.Max(maxGap, t - prev); prev = t; n++;
            var d = bmp.LockBits(new(0, 0, W, H), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            var px = new byte[W * H / 4 * 4]; int k = 0; ulong hash = 1469598103934665603;
            unsafe { for (int y = 0; y < H / 2 * 2; y += 2) { var p = (byte*)d.Scan0 + y * d.Stride; for (int x = 0; x < W / 2 * 2; x += 2) for (int c = 0; c < 4; c++) { var b = c == 3 ? (byte)255 : p[x * 4 + c]; px[k++] = b; hash = (hash ^ b) * 1099511628211; } } }
            bmp.UnlockBits(d);
            var note = mark + " " + string.Join(" ", Wins().Select(w => w.s));
            if (hash != last || note != lastNote) frames.Add((t, px, note));
            last = hash; lastNote = note;
        }
        Console.WriteLine($"   {n} grabs, longest gap {maxGap} ms");
    }

    static void Scenario(string name, Action body)
    {
        Console.WriteLine($"=== {name}");
        frames.Clear(); sw.Restart(); rec = true; mark = "";
        var th = new Thread(Record); th.Start();
        try { body(); } catch (Exception e) { Console.WriteLine("ERR " + e); }
        rec = false; th.Join();
        string lastNote = null; int i = 0;
        using var font = new Font("Segoe UI", 14);
        var keep = new List<Bitmap>();
        byte[] prevPx = null;
        foreach (var (t, px, note) in frames)
        {
            int white = 0, dark = 0, blue = 0, black = 0, other = 0, diff = 0, total = px.Length / 4;
            for (int k = 0; k < px.Length; k += 4)
            {
                int b = px[k], g = px[k + 1], r = px[k + 2];
                if (b == 255 && g == 0 && r == 0) blue++;
                else if (r == 0 && g == 0 && b == 0) black++;
                else if (r > 225 && g > 225 && b > 225) white++;
                else if (r < 70 && g < 70 && b < 70) dark++; else other++;
                if (prevPx != null && (prevPx[k] != b || prevPx[k + 1] != g || prevPx[k + 2] != r)) diff++;
            }
            string P(int v) => (100.0 * v / total).ToString("0.0");
            Console.WriteLine($"{i,3} t={t,5} blue={P(blue)} white={P(white)} black={P(black)} dark={P(dark)} other={P(other)} changed={P(diff)}{(note != lastNote ? "  " + note : "")}");
            if (diff > total / 400 || prevPx == null)
            {
                var small = new Bitmap(W / 2, H / 2, PixelFormat.Format32bppRgb);
                var d = small.LockBits(new(0, 0, W / 2, H / 2), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                for (int y = 0; y < H / 2; y++) Marshal.Copy(px, y * (W / 2) * 4, d.Scan0 + y * d.Stride, W / 2 * 4);
                small.UnlockBits(d);
                using var g = Graphics.FromImage(small); g.DrawString($"#{i} t={t}", font, Brushes.Yellow, 4, H / 2 - 30);
                keep.Add(small);
            }
            prevPx = px; lastNote = note; i++;
        }
        if (keep.Count > 12) keep = keep.Take(12).ToList();
        if (keep.Count == 0) return;
        const int cols = 3; int rows = (keep.Count + cols - 1) / cols;
        using var sheet = new Bitmap(cols * W / 2, rows * H / 2);
        using (var g = Graphics.FromImage(sheet)) for (int k = 0; k < keep.Count; k++) g.DrawImageUnscaled(keep[k], k % cols * W / 2, k / cols * H / 2);
        var enc = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
        var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 55L);
        var file = Path.Combine(outDir, name + ".jpg"); sheet.Save(file, enc, ep);
        Console.WriteLine($"@@B64 {name} {Convert.ToBase64String(File.ReadAllBytes(file))}");
    }

    static Process app;
    static void Start() { app = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false }); pid = app.Id; }
    static void Again() => Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
    static void Kill() { try { app.Kill(true); app.WaitForExit(); } catch { } }
    static IntPtr Main_() => Wins().First(w => w.s.StartsWith("[Jotter|")).h;
    static void Sleep(int ms) => Thread.Sleep(ms);

    static void Cfg(string theme, bool startInTray)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jotter"); Directory.CreateDirectory(dir);
        var notes = Path.Combine(outDir, "notes"); Directory.CreateDirectory(notes);
        for (int i = 1; i <= 25; i++)
        {
            var f = Path.Combine(notes, $"2026-12-{i:00} 1404 - Note number {i}");
            if (File.Exists(f + ".wav")) continue;
            using var w = new BinaryWriter(File.Create(f + ".wav")); int n = 16000 * 2 * 3;
            w.Write("RIFF"u8); w.Write(36 + n); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n); w.Write(new byte[n]);
            File.WriteAllText(f + ".txt", "Some text of note " + i);
        }
        File.WriteAllText(Path.Combine(dir, "settings.json"), System.Text.Json.JsonSerializer.Serialize(new { Folder = notes, Theme = theme, StartInTray = startInTray, CloseAction = "tray", AlphaNoticeShown = true, AutoTranscribe = false, UseLlm = false, CheckForUpdates = false, CheckModelUpdates = false, AutoUpdate = false, Version = 7 }));
    }

    static void Click(string id)
    {
        var el = AutomationElement.FromHandle(Main_()).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        new Thread(() => { try { ((InvokePattern)el.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); } catch { } }) { IsBackground = true }.Start();
    }

    [STAThread]
    static void Main(string[] a)
    {
        SetProcessDPIAware(); exe = a[0]; outDir = Path.GetFullPath(a[1]); Directory.CreateDirectory(outDir);
        var b = WF.Screen.PrimaryScreen.Bounds; W = b.Width / 4 * 4; H = b.Height / 4 * 4; Console.WriteLine($"screen {W}x{H} winver {Environment.OSVersion} renderTier {System.Windows.Media.RenderCapability.Tier >> 16}");
        var form = new WF.Form { FormBorderStyle = WF.FormBorderStyle.None, BackColor = Color.FromArgb(0, 0, 255), StartPosition = WF.FormStartPosition.Manual, Bounds = b, Text = "backdrop", ShowInTaskbar = false };
        form.Shown += (_, _) => new Thread(() =>
        {
            Sleep(1500);
            foreach (var theme in new[] { "dark", "light" })
            {
                Cfg(theme, false);
                Scenario(theme + "-start", () => { Start(); Sleep(7000); });
                Scenario(theme + "-tray-reopen", () => { PostMessage(Main_(), 0x10, 0, 0); Sleep(2500); mark = "again"; Again(); Sleep(4500); });
                if (theme == "dark") Scenario(theme + "-settings", () => { Click("SettingsBtn"); Sleep(3000); });
                Kill();
                Scenario(theme + "-start-warm", () => { Start(); Sleep(6000); });
                Kill();
                Cfg(theme, true);
                Scenario(theme + "-start-in-tray-then-first-open", () => { Start(); Sleep(6000); mark = "again"; Again(); Sleep(5000); });
                Kill();
            }
            Environment.Exit(0);
        }) { IsBackground = true }.Start();
        WF.Application.Run(form);
    }
}
