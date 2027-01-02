using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jotter.Linux;

namespace Jotter.App.Tests;

/// <summary>All window tests share one application (a process can have only one) and run one after the other.</summary>
[CollectionDefinition(Name)]
public sealed class WindowCollection : ICollectionFixture<TestApp> { public const string Name = "Windows"; }

/// <summary>
/// The application of the test run, on its own thread like in the real program, drawing into memory. What the real start
/// registers is registered here instead, with stand-ins wherever the real thing would reach into the user's own Jotter:
/// autostart, the trash, the keyring, the log, what was measured about recordings.
/// </summary>
public sealed class TestApp : IDisposable
{
    readonly CancellationTokenSource end = new();
    readonly List<Exception> unhandled = [];
    static readonly List<Window> open = [];

    /// <summary>Everything the tests write is below this folder (JOTTER_UITEST_DIR, or the temp folder).</summary>
    public string Root { get; }
    public FolderTrash Trash { get; }
    /// <summary>The windows that are open now.</summary>
    public static IReadOnlyList<Window> Windows => open;

    public TestApp()
    {
        var parent = Environment.GetEnvironmentVariable("JOTTER_UITEST_DIR") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "jotter-window-tests");
        Root = Directory.CreateDirectory(Path.Combine(parent, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"))).FullName;
        Trash = new FolderTrash(Path.Combine(Root, "trash"));
        Exception? failed = null;
        var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            try
            {
                Log.Init(Path.Combine(Root, "jotter.log"));
                Strings.ForLinux = true;
                SecretStores.Current = new TestSecrets();
                Core.Trash.Current = Trash;
                PlatformServices.Autostart = new NoAutostart();
                LinuxAudioTools.Store = new AnalysisStore(Path.Combine(Root, "analysis"), "window-tests");
                LinuxAudioTools.History = new AudioEditHistory(Path.Combine(Root, "audio-edits"));
                AppBuilder.Configure<App>().UseSkia()
                    .With(new FontManagerOptions { DefaultFamilyName = Program.Font })
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, UseSharedMouseDevice = true }).SetupWithoutStarting();
                Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => { if (!open.Contains(w)) open.Add(w); });
                Window.WindowClosedEvent.AddClassHandler<Window>((w, _) => open.Remove(w));
                Theme.Apply("dark");
                // The app shows its crash message and ends here; a test fails with the same exception instead.
                Dispatcher.UIThread.UnhandledException += (_, a) => { lock (unhandled) unhandled.Add(a.Exception); a.Handled = true; };
            }
            catch (Exception ex) { failed = ex; }
            ready.Set();
            if (failed == null) Dispatcher.UIThread.MainLoop(end.Token);
        }) { IsBackground = true, Name = "UI" }.Start();
        ready.Wait();
        if (failed != null) throw new InvalidOperationException("The application did not start: " + failed, failed);
    }

    public void Dispose()
    {
        end.Cancel();
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Runs a test on the UI thread and waits for it. A test that hangs (a dialog nobody answers) fails with what is open.</summary>
    public void Run(Func<Task> test, int seconds = 90)
    {
        lock (unhandled) unhandled.Clear();
        var task = Dispatcher.UIThread.InvokeAsync(async () =>
        {
            // Every test opens its own window and closes it; one that is there already was left behind or opened by the app itself.
            var left = open.Select(w => $"{w.GetType().Name} \"{w.Title}\"").ToList();
            foreach (var w in open.ToList()) try { w.Close(); } catch { }
            Assert.True(left.Count == 0, "A window is open before the test starts: " + string.Join(", ", left));
            await test();
        });
        bool done;
        try { done = task.Wait(TimeSpan.FromSeconds(seconds)); } catch (AggregateException) { done = true; }
        if (!done)
        {
            var shown = Dispatcher.UIThread.InvokeAsync(DescribeAndCloseDialogs).GetTask();
            var text = shown.Wait(TimeSpan.FromSeconds(10)) ? shown.Result : "(the UI thread does not answer)";
            try { task.Wait(TimeSpan.FromSeconds(10)); } catch { }
            throw new TimeoutException($"The test did not finish within {seconds} s. Open windows: {text}");
        }
        Exception? error = null;
        try { task.GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; }
        Exception[] crashes;
        lock (unhandled) crashes = unhandled.ToArray();
        if (crashes.Length > 0)
            throw new AggregateException("Unhandled exception on the UI thread (the app would have shown its crash message and ended)" + (error != null ? "; the test also failed: " + error.Message : ""), crashes);
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    static string DescribeAndCloseDialogs()
    {
        var windows = open.ToList();
        var text = string.Join("; ", windows.Select(w => $"{w.GetType().Name} \"{w.Title}\" [{string.Join(" | ", Ui.Texts(w).Take(6))}]"));
        foreach (var w in windows.Where(w => w is not MainWindow)) try { w.Close(); } catch { }
        foreach (var w in windows.OfType<MainWindow>()) try { w.ExitNow(); } catch { }
        return text.Length > 0 ? text : "none";
    }

    sealed class NoAutostart : IAutostart
    {
        bool on;
        public bool IsEnabled() => on;
        public void Set(bool on) => this.on = on;
    }
}

/// <summary>Stands in for the trash: removed files go into a folder of the test run.</summary>
public sealed class FolderTrash(string dir) : ITrash
{
    public readonly List<string> Removed = [];

    public void Remove(string path)
    {
        Directory.CreateDirectory(dir);
        File.Move(path, Path.Combine(dir, $"{Removed.Count:000} {Path.GetFileName(path)}"));
        Removed.Add(Path.GetFileName(path));
    }
}

/// <summary>Stands in for the keyring: what was "encrypted" is only turned round.</summary>
public sealed class TestSecrets : ISecretStore
{
    public string Protect(string secret) => secret.Length == 0 ? "" : "test:" + new string(secret.Reverse().ToArray());
    public string Unprotect(string stored) => stored.StartsWith("test:") ? new string(stored[5..].Reverse().ToArray()) : "";
}

/// <summary>What a person does with a window, done from code: wait until something shows, click, type, press a key, answer a dialog.</summary>
static class Ui
{
    public static async Task Until(Func<bool> condition, string what, int seconds = 20)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Waited {seconds} s in vain for: {what}");
            await Task.Delay(25);
        }
    }

    /// <summary>Lets the window finish what is queued (layout, rendering, posted callbacks).</summary>
    public static async Task Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(20);   // a frame is drawn
        }
    }

    /// <summary>A click with the mouse in the middle of the control, or as the space bar makes it when it may be out of sight.</summary>
    public static void Click(Button button, bool mustBeVisible = true)
    {
        Assert.True(button.IsEffectivelyEnabled, $"The button {Describe(button)} is disabled");
        if (mustBeVisible) Assert.True(button.IsEffectivelyVisible, $"The button {Describe(button)} is not visible");
        var on = button.IsFocused;
        // What a click does inside Button: a switch changes its state, then the Click handlers run.
        typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(button, null);
    }

    static string Describe(Control e) => e.Name is { Length: > 0 } name ? name : e is ContentControl { Content: string s } ? $"\"{s}\"" : e.GetType().Name;

    /// <summary>A key pressed while this element has the keyboard.</summary>
    public static void Press(InputElement target, Key key, KeyModifiers with = KeyModifiers.None) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = with, Source = target });

    /// <summary>Everything of this type below an element, through what is declared and what the templates built.</summary>
    public static IEnumerable<T> All<T>(StyledElement root) where T : class
    {
        var seen = new HashSet<object>();
        var todo = new Stack<object>();
        todo.Push(root);
        while (todo.Count > 0)
        {
            var e = todo.Pop();
            if (!seen.Add(e)) continue;
            if (e is T hit) yield return hit;
            if (e is Visual v) foreach (var child in v.GetVisualChildren().Reverse()) todo.Push(child);
            if (e is ILogical l) foreach (var child in l.GetLogicalChildren().Reverse()) todo.Push(child);
        }
    }

    /// <summary>The texts an element shows (labels and boxes), for assertions and for the message of a failed test.</summary>
    public static IEnumerable<string> Texts(StyledElement root)
    {
        foreach (var e in All<Control>(root))
        {
            var text = e switch
            {
                TextBlock t => t.Inlines is { Count: > 0 } inlines ? inlines.Text ?? "" : t.Text ?? "",
                TextBox t => t.Text ?? "",
                ContentControl { Content: string s } => s,
                _ => "",
            };
            if (text.Length > 0) yield return text;
        }
    }

    public static Button ButtonWith(StyledElement root, string text) =>
        All<Button>(root).FirstOrDefault(b => b.Content as string == text || b.Content is TextBlock t && t.Text == text)
        ?? throw new InvalidOperationException($"No button \"{text}\" among: {string.Join(" | ", All<Button>(root).Select(b => b.Content?.ToString()))}");

    /// <summary>The parts a star or bin that is only there with the mouse over its entry keeps its room for.</summary>
    public static bool Seen(Control part) => part.IsVisible && part.Opacity > 0 && !DotLine.GetUnseen(part);

    public static object? TipOf(this Control control) => ToolTip.GetTip(control);

    /// <summary>What scrolls in a text box or list.</summary>
    public static ScrollViewer Scroller(Control control) => control as ScrollViewer ?? All<ScrollViewer>(control).First();

    /// <summary>A named part of what a template built.</summary>
    public static Control? Part(TemplatedControl control, string name) => All<Control>(control).FirstOrDefault(c => c.Name == name && ReferenceEquals(c.TemplatedParent, control));

    /// <summary>A file from the file manager is dropped on a control. True: something took it.</summary>
    public static async Task<bool> Drop(Control target, string file)
    {
        var top = TopLevel.GetTopLevel(target)!;
        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(await top.StorageProvider.TryGetFileFromPathAsync(new Uri(file)) ?? throw new FileNotFoundException(file)));
        var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, 20), top)!.Value;
        top.DragDrop(at, Avalonia.Input.Raw.RawDragEventType.DragEnter, data, DragDropEffects.Copy);
        top.DragDrop(at, Avalonia.Input.Raw.RawDragEventType.DragOver, data, DragDropEffects.Copy);
        top.DragDrop(at, Avalonia.Input.Raw.RawDragEventType.Drop, data, DragDropEffects.Copy);
        return true;
    }

    /// <summary>A private field of a window that builds its controls in code.</summary>
    public static T Field<T>(object owner, string name) where T : class =>
        owner.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(owner) as T
        ?? throw new InvalidOperationException($"{owner.GetType().Name} has no field {name} of type {typeof(T).Name}");

    /// <summary>The value of a dropdown filled with (code, label) entries.</summary>
    public static void Choose(ComboBox box, string code)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == code)
            ?? throw new InvalidOperationException($"The dropdown has no entry \"{code}\": {string.Join(", ", box.Items.OfType<ComboBoxItem>().Select(i => i.Tag))}");
        box.SelectedItem = item;
    }

    /// <summary>The answer to a dialog that the next action opens; <see cref="Expected{T}.Done"/> then says whether it came.</summary>
    public static Expected<T> Expect<T>(Action<T> answer, int seconds = 15) where T : Control => new(d => { answer(d); return Task.CompletedTask; }, seconds);
    /// <summary>The same for an answer that opens further dialogs and waits for them.</summary>
    public static Expected<T> Expect<T>(Func<T, Task> answer, int seconds = 15) where T : Control => new(answer, seconds);

    /// <summary>Draws a window as it is now into a PNG, at twice its size.</summary>
    public static void Shot(Window window, string file)
    {
        window.SetRenderScaling(2);
        window.UpdateLayout();
        window.CaptureRenderedFrame();   // the frame that was under way may still have the old size
        using (var picture = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was drawn")) picture.Save(file, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        window.SetRenderScaling(1);
    }
}

/// <summary>A dialog, or the settings, which lie in the main window.</summary>
sealed class Expected<T> where T : Control
{
    readonly DispatcherTimer timer;
    readonly Stopwatch waited = Stopwatch.StartNew();
    Exception? error;
    bool answered, gaveUp;

    static T? Find() => TestApp.Windows.Concat<Control>(TestApp.Windows.OfType<MainWindow>().Select(w => w.Sheet).OfType<Control>()).OfType<T>().FirstOrDefault(x => x.IsLoaded && x.IsVisible);

    public Expected(Func<T, Task> answer, int seconds)
    {
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += async (_, _) =>
        {
            var shown = Find();
            if (shown == null)
            {
                if (waited.Elapsed > TimeSpan.FromSeconds(seconds)) { timer.Stop(); gaveUp = true; }
                return;
            }
            timer.Stop();
            try { await answer(shown); } catch (Exception ex) { error = ex; }
            // An answer that left the dialog open would hold the test for good.
            var still = Stopwatch.StartNew();
            while (error == null && ReferenceEquals(Find(), shown) && still.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(20);
            if (ReferenceEquals(Find(), shown))
                if (shown is Window w) try { w.Close(); } catch { } else if (shown is SettingsSheet s) Ui.Click(s.CancelBtn);
            answered = true;
        };
        timer.Start();
    }

    /// <summary>For a dialog that only opens in some cases: stops waiting and says whether it came. Call it after the action that may open it.</summary>
    public bool Came()
    {
        timer.Stop();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return answered;
    }

    /// <summary>Waits until the dialog was answered; fails when it never opened or the answer failed.</summary>
    public async Task Done()
    {
        await Ui.Until(() => answered || gaveUp, $"the dialog {typeof(T).Name}", 30);
        Assert.True(Came(), $"No {typeof(T).Name} opened");
        await Ui.Settle();   // what waited for the answer goes on
    }
}
