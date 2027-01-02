using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Jotter.App.Tests;

/// <summary>Pictures of the windows as they are drawn, for looking at (kept by the CI, folder JOTTER_UITEST_SHOTS).</summary>
[Collection(WindowCollection.Name)]
public sealed class PictureTests(TestApp app)
{
    [Theory, InlineData("classic", "dark", "en"), InlineData("classic", "light", "de"), InlineData("modern", "dark", "de"), InlineData("modern", "light", "en"),
     InlineData("classic", "ink", "en"), InlineData("modern", "aurora", "de")]
    public void The_main_window(string look, string theme, string language) => app.Run(async () =>
    {
        using var s = new Session(app);
        (s.Settings.Look, s.Settings.Theme, s.Settings.UiLanguage) = (look, theme, language);
        Theme.Apply(theme, look, new AppColors()); Strings.Language = language;
        var (today, yesterday) = (DateTime.Today.ToString("yyyy-MM-dd"), DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd"));
        var open = s.Note(today + " 0915 - Zahnarzt anrufen", "Heute Morgen beim Zahnarzt anrufen und den Termin von Freitag auf die nächste Woche verschieben. Am besten einen Termin am Nachmittag erfragen, weil die Vormittage wegen der Montagsrunde voll sind. Und diesmal die Versichertenkarte nicht vergessen.");
        s.Note(today + " 0752 - Idee für den Team-Newsletter", "Eine Rubrik mit kurzen Fragen an neue Kollegen, dazu ein Foto und ein Satz zum Hobby.");
        s.Note(yesterday + " 1840 - Packliste für die Reise", "Ladegerät, Regenjacke, Reisepass und die guten Schuhe.");
        s.Note("2026-12-03 1405 - Buchtipp von Jana", "Jana hat mir einen Roman über eine Leuchtturmwärterin empfohlen.");
        s.Note("2026-12-02 0930 - Agenda Montagsrunde", "Zuerst die Zahlen vom November, dann der Plan für das nächste Jahr.");
        var w = await s.Start();
        w.NotesList.SelectedItem = open;
        await Ui.Settle();
        Ui.Click(s.Star(open), mustBeVisible: false);
        await Ui.Until(() => w.Wave.Peaks != null, "the recording is measured", 30);
        w.Wave.Peaks = Enumerable.Range(0, 400).Select(i => (float)(0.1 + 0.8 * Math.Pow(Math.Sin(i * Math.PI / 17), 2) * (0.6 + 0.4 * Math.Sin(i * 1.7)))).ToArray();
        w.Wave.Progress = 0.4;
        ((IMainView)w).ShowHeard(new TextPassage(0, w.TranscriptBox.Text!.IndexOf(" Am besten")));
        await Task.Delay(800);   // the waveform has grown
        await Ui.Settle();
        Shot(w, $"main-{look}-{theme}-{language}");
        Ui.Click(w.RecordBtn);
        await Ui.Until(() => w.RecordPage.Opacity == 1 && w.RecordBtn.Opacity == 0, "the recording page has faded in");
        s.Platform.Recorder.Speak(42);
        await Ui.Until(() => w.RecordTime.Text == "00:42", "the time runs");
        await Ui.Settle();
        Shot(w, $"recording-{look}-{theme}-{language}");
        Ui.Click(w.RecordStopBtn);
        await Ui.Until(() => !w.RecordPage.IsVisible, "the recording is saved", 30);
    });

    [Theory, InlineData("classic", "dark", "en"), InlineData("classic", "light", "de"), InlineData("modern", "dark", "de"), InlineData("modern", "light", "en")]
    public void The_settings(string look, string theme, string language) => app.Run(async () =>
    {
        using var s = new Session(app);
        (s.Settings.Look, s.Settings.Theme, s.Settings.UiLanguage) = (look, theme, language);
        s.Settings.Colors = AppColors.Stored("#4E1C28", "#D9A441", "#F1E6CF");
        Theme.Apply(theme, look, s.Settings.Colors); Strings.Language = language;
        var w = await s.Start();
        Ui.Click(w.SettingsBtn);
        var d = w.Sheet!;
        var name = $"settings-{look}-{theme}-{language}";
        for (var i = 0; i < d.Nav.ItemCount; i++) { d.ShowPage(i); await Ui.Settle(); Shot(w, $"{name}-{i}"); }
        d.ShowPage(4);
        foreach (var box in new[] { "tEnabled", "longOnly", "xEnabled" }) Ui.Click(Ui.Field<CheckBox>(Ui.Field<ApiPage>(d, "api"), box));
        await Ui.Settle();
        Shot(w, $"{name}-4-used");
        d.ShowPage(3); await Ui.Settle();
        Shot(w, $"{name}-3-used");
        d.ShowPage(0);
        var question = Ui.Expect<ConfirmWindow>(q => Ui.Click(Ui.ButtonWith(q, Strings.Get("ReplaceColorsNo"))));   // the picked colors stay
        Ui.All<RadioButton>(d).First(b => b.Name == AppTheme.Custom).IsChecked = true;
        await question.Done();
        Ui.All<ToggleButton>(d).First(b => b.Name == "PrimaryColor").IsChecked = true;
        w.Height = 1010;
        await Ui.Settle();
        Shot(w, $"{name}-picker");
        Ui.Click(d.CancelBtn);
        await Ui.Until(() => w.Sheet == null, "the settings are closed");
    });

    /// <summary>Every dialog once, each in its own look.</summary>
    [Theory, InlineData("classic", "dark", "en"), InlineData("modern", "light", "de")]
    public void The_dialogs(string look, string theme, string language) => app.Run(async () =>
    {
        using var s = new Session(app);
        (s.Settings.Look, s.Settings.Theme, s.Settings.UiLanguage) = (look, theme, language);
        Theme.Apply(theme, look, new AppColors()); Strings.Language = language;
        var w = await s.Start();
        var models = Directory.CreateDirectory(Path.Combine(s.Data, "models")).FullName;
        foreach (var m in Jotter.Local.ModelManager.Catalog.Take(2)) File.WriteAllBytes(Path.Combine(models, m.FileName), new byte[3_000_000]);
        var form = new BenchmarkForm(models, new GpuInfo("NVIDIA GeForce GTX 970", 4096), "auto", (_, _, _, _) => Task.FromResult(true));
        foreach (var (dialog, name) in new (Dialog, string)[]
        {
            (new ConfirmWindow("Jotter", Strings.Get("DeleteConfirm", "Zahnarzt anrufen"), Strings.Get("DeleteYes"), Strings.Get("Cancel")), "confirm"),
            (new NoteInfoWindow([("Dateiname", "2026-12-23 0915 - Zahnarzt anrufen.wav"), ("Format", "WAV (PCM)"), ("Bitrate", "256 kbit/s"), ("Dauer", "0:09")]), "info"),
            (new GeminiCreditWindow(null), "gemini"),
            (new ApiKeyHelpWindow(), "keys"),
            (new WelcomeWindow("/home/mia/Documents/Jotter"), "welcome"),
            (new UpdateWindow(new UpdateInfo { Version = "1.4.0", PageUrl = "https://example.org" }, false, null), "update"),
            (new ModelsWindow(models, () => (new HashSet<string>(), false)), "models"),
            (new BenchmarkWindow(form, models, () => (new HashSet<string>(), false)), "benchmark"),
            (new DriveSettingsWindow(new DriveSettings(), s.Folder), "drive"),
        })
        {
            var closed = dialog.ShowAsync(w);
            await Ui.Until(() => dialog.IsLoaded, name);
            if (Ui.All<Expander>(dialog).FirstOrDefault() is { } more) more.IsExpanded = true;
            await Ui.Settle();
            Shot(dialog, $"dialog-{name}-{look}-{theme}-{language}");
            dialog.Close();
            await closed;
        }
    });

    void Shot(Window w, string name)
    {
        var shots = Environment.GetEnvironmentVariable("JOTTER_UITEST_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(app.Root, "screenshots");
        Directory.CreateDirectory(shots);
        Ui.Shot(w, Path.Combine(shots, name + ".png"));
    }
}
