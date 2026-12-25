using System.IO;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Automation;
using WF = System.Windows.Forms;

static class P
{
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int hh, uint f);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out R r);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out R r, int s);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    struct R { public int L, T, Rr, B; }
    const int W = 1286, H = 833, X = 100, Y = 60;

    static void Wav(string path, int seconds, int seed)
    {
        const int rate = 16000; var rnd = new Random(seed); int n = rate * seconds;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
        // Syllables of changing loudness, a pause after each phrase.
        double level = 0, target = 0; int next = 0, phrase = 0;
        for (int i = 0; i < n; i++)
        {
            if (i >= next)
            {
                if (phrase-- <= 0) { target = 0.004; next = i + rate * rnd.Next(25, 50) / 100; phrase = rnd.Next(9, 20); }
                else { target = 0.05 + 0.25 * rnd.NextDouble(); next = i + rate * rnd.Next(9, 22) / 100; }
            }
            level += (target - level) * 0.0015;
            var v = Math.Sin(2 * Math.PI * 150 * i / rate) * 0.6 + Math.Sin(2 * Math.PI * 430 * i / rate) * 0.3 + (rnd.NextDouble() - 0.5) * 0.3;
            w.Write((short)(v * level * 26000));
        }
    }

    static string Setup(string lang)
    {
        bool de = lang == "de"; var now = DateTime.Now; string D(int back) => now.AddDays(-back).ToString("yyyy-MM-dd");
        var notes = new (string Name, int Sec, string Text)[]
        {
            (D(0) + " 0915 - " + (de ? "Zahnarzt anrufen" : "Call the dentist"), 24, de
                ? "Heute Morgen beim Zahnarzt anrufen und den Termin von Freitag auf die nächste Woche verschieben. Am besten einen Termin am Nachmittag erfragen, weil die Vormittage wegen der Montagsrunde voll sind. Und diesmal die Versichertenkarte nicht vergessen."
                : "Remember to call the dentist this morning and move the appointment from Friday to the following week. Ask for a slot in the afternoon, because the mornings are full with the Monday meetings. And bring the insurance card this time."),
            (D(0) + " 0752 - " + (de ? "Idee für den Team-Newsletter" : "Idea for the team newsletter"), 18, de ? "Eine kurze Rubrik mit Buchtipps." : "A short section with book tips."),
            (D(1) + " 1840 - " + (de ? "Packliste für die Reise" : "Packing list for the trip"), 31, de ? "Ladegerät, Regenjacke, Wanderschuhe." : "Charger, rain jacket, hiking boots."),
            ("2026-12-17 1930 - " + (de ? "Buchempfehlung" : "Book recommendation"), 17, de ? "Das Buch über Gärten im Winter." : "The book about gardens in winter."),
            ("2026-12-15 0905 - " + (de ? "Vorbereitung Montagsmeeting" : "Meeting prep Monday"), 42, de ? "Zahlen und Zeitplan mitbringen." : "Bring the numbers and the schedule."),
            ("2026-10-14 0832 - " + (de ? "Einkaufsliste fürs Wochenende" : "Grocery list for the weekend"), 12, de ? "Brot, Äpfel, Kaffee." : "Bread, apples, coffee."),
            ("2025-11-02 1100 - " + (de ? "Ideen für den Garten" : "Ideas for the garden"), 27, de ? "Ein Hochbeet an der Südseite." : "A raised bed on the south side."),
        };
        var folder = de ? @"C:\Sprachnotizen" : @"C:\Voice Notes"; Directory.CreateDirectory(folder);
        for (int i = 0; i < notes.Length; i++) { Wav(Path.Combine(folder, notes[i].Name + ".wav"), notes[i].Sec, 11 + i); File.WriteAllText(Path.Combine(folder, notes[i].Name + ".txt"), notes[i].Text); }
        var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jotter"); Directory.CreateDirectory(roaming);
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jotter"); Directory.CreateDirectory(local);
        File.WriteAllText(Path.Combine(roaming, "settings.json"), JsonSerializer.Serialize(new { Folder = folder, UiLanguage = lang, Theme = "dark", CloseAction = "tray", AlphaNoticeShown = true, AutoTranscribe = false, CheckForUpdates = false, CheckModelUpdates = false, AutoUpdate = false, Version = 7 }));
        var names = notes.Select(n => n.Name).ToArray();
        File.WriteAllText(Path.Combine(roaming, "unread.json"), JsonSerializer.Serialize(new { Folder = folder, Known = names, Unread = new[] { names[1], names[2] }, Opened = Array.Empty<string>() }));
        File.WriteAllText(Path.Combine(local, "stars.json"), JsonSerializer.Serialize(new Dictionary<string, string> { [names[0].ToLowerInvariant()] = "1|1", [names[3].ToLowerInvariant()] = "1|1" }));
        return names[0];
    }

    static void Shot(string outDir, string name)
    {
        using var bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(X, Y, 0, 0, new Size(W, H));
        var file = Path.Combine(outDir, name + ".png"); bmp.Save(file, ImageFormat.Png);
        Console.WriteLine($"@@B64 {name} {Convert.ToBase64String(File.ReadAllBytes(file))}");
    }

    static void Shoot(string exe, string outDir, string lang)
    {
        var first = Setup(lang);
        var app = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
        for (int i = 0; i < 60; i++) { Thread.Sleep(500); app.Refresh(); if (app.MainWindowHandle != 0) break; }
        Thread.Sleep(5000); app.Refresh(); var h = app.MainWindowHandle;
        // The visible frame is a little smaller than the window: place the frame, not the window.
        SetWindowPos(h, 0, X, Y, W, H, 0x40); Thread.Sleep(500);
        GetWindowRect(h, out var r); DwmGetWindowAttribute(h, 9, out var f, 16);
        SetWindowPos(h, 0, X - (f.L - r.L), Y - (f.T - r.T), W + (r.Rr - r.L) - (f.Rr - f.L), H + (r.B - r.T) - (f.B - f.T), 0x40); Thread.Sleep(1000);
        DwmGetWindowAttribute(h, 9, out f, 16); Console.WriteLine($"{lang}: frame {f.L},{f.T} {f.Rr - f.L}x{f.B - f.T}");
        SetCursorPos(X + 400, Y + 14); mouse_event(2, 0, 0, 0, 0); mouse_event(4, 0, 0, 0, 0); Thread.Sleep(300); SetCursorPos(5, 5);
        var root = AutomationElement.FromHandle(h);
        var list = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "NotesList"));
        var item = list.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem));
        Console.WriteLine("first row: " + item.Current.Name + " / " + first);
        ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(8000);
        var tail = lang == "de" ? "-de" : "";
        Shot(outDir, "main-dark" + tail);
        var btn = root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "SettingsBtn"));
        new Thread(() => { try { ((InvokePattern)btn.GetCurrentPattern(InvokePattern.Pattern)).Invoke(); } catch { } }) { IsBackground = true }.Start();
        Thread.Sleep(4000);
        Shot(outDir, "settings-dark" + tail);
        app.Kill(true); app.WaitForExit();
    }

    [STAThread]
    static void Main(string[] a)
    {
        SetProcessDPIAware(); var outDir = Path.GetFullPath(a[1]); Directory.CreateDirectory(outDir);
        var b = WF.Screen.PrimaryScreen.Bounds; Console.WriteLine($"screen {b.Width}x{b.Height} {Environment.OSVersion}");
        var form = new WF.Form { FormBorderStyle = WF.FormBorderStyle.None, BackColor = Color.Black, StartPosition = WF.FormStartPosition.Manual, Bounds = b, ShowInTaskbar = false };
        form.Shown += (_, _) => new Thread(() =>
        {
            int code = 0;
            try { Thread.Sleep(1000); Shoot(a[0], outDir, "en"); Shoot(a[0], outDir, "de"); } catch (Exception e) { Console.WriteLine("ERR " + e); code = 1; }
            Environment.Exit(code);
        }) { IsBackground = true }.Start();
        WF.Application.Run(form);
    }
}
