using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Jotter.App.Tests;

/// <summary>All window tests share one WPF application (a process can have only one) and run one after the other.</summary>
[CollectionDefinition(Name)]
public sealed class WpfCollection : ICollectionFixture<WpfApp> { public const string Name = "WPF"; }

/// <summary>
/// The WPF application of the test run, on its own thread like in the real program. It is a plain <see cref="Application"/>
/// with the resources of App.xaml, never Jotter's own <see cref="App"/>: WPF runs the start of an application object by
/// itself, and Jotter's start reads the user's settings, opens their folder in a window and talks to a Jotter that already runs.
/// What that start registers is registered here instead, with stand-ins wherever the real thing would reach into the user's
/// own Jotter: autostart, the recycle bin, the log, what was measured about recordings.
/// </summary>
public sealed class WpfApp : IDisposable
{
    Dispatcher dispatcher = null!;
    readonly List<Exception> unhandled = new();

    /// <summary>Everything the tests write is below this folder (JOTTER_UITEST_DIR, or the temp folder).</summary>
    public string Root { get; }
    public FolderTrash Trash { get; }

    public WpfApp()
    {
        var parent = Environment.GetEnvironmentVariable("JOTTER_UITEST_DIR") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "jotter-window-tests");
        Root = Directory.CreateDirectory(Path.Combine(parent, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"))).FullName;
        Trash = new FolderTrash(Path.Combine(Root, "trash"));
        Exception? failed = null;
        var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            try
            {
                UseResourcesOf(typeof(App).Assembly);
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };   // the tests close many main windows
                // The same as App.xaml holds (keep the two in step).
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Themes/ScrollBar.xaml") });
                app.Resources["Serif"] = new FontFamily("pack://application:,,,/Fonts/#Newsreader Text, Georgia");
                app.Resources["SerifDisplay"] = new FontFamily("pack://application:,,,/Fonts/#Newsreader Display, Georgia");
                Log.Init(Path.Combine(Root, "jotter.log"));
                SecretStores.Current = new DpapiSecretStore();
                Core.Trash.Current = Trash;
                PlatformServices.Autostart = new NoAutostart();
                AudioTools.Store = new AnalysisStore(Path.Combine(Root, "analysis"), "window-tests");
                AudioTools.History = new AudioEditHistory(Path.Combine(Root, "audio-edits"));
                FocusCue.Register();
                Theme.Apply("dark");
                dispatcher = Dispatcher.CurrentDispatcher;
                // The app shows its crash dialog and ends here; a test fails with the same exception instead.
                dispatcher.UnhandledException += (_, a) => { lock (unhandled) unhandled.Add(a.Exception); a.Handled = true; };
            }
            catch (Exception ex) { failed = ex; }
            ready.Set();
            if (failed == null) Dispatcher.Run();
        }) { IsBackground = true, Name = "WPF" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        if (failed != null) throw new InvalidOperationException("The WPF application did not start: " + failed, failed);
    }

    /// <summary>
    /// "pack://application:,,,/..." means the program that was started; here that is the test host, which has no themes, icons
    /// or fonts. WPF only lets a process without a start program choose (Application.ResourceAssembly), so the two places it
    /// keeps the answer in are set directly.
    /// </summary>
    static void UseResourcesOf(Assembly assembly)
    {
        const BindingFlags hidden = BindingFlags.Static | BindingFlags.NonPublic;
        var ofApplication = typeof(Application).GetField("_resourceAssembly", hidden)
            ?? throw new InvalidOperationException("This version of WPF keeps the resource assembly elsewhere (Application)");
        var ofUris = typeof(System.Windows.Navigation.BaseUriHelper).GetField("_resourceAssembly", hidden)
            ?? throw new InvalidOperationException("This version of WPF keeps the resource assembly elsewhere (BaseUriHelper)");
        ofApplication.SetValue(null, assembly);
        ofUris.SetValue(null, assembly);
    }

    public void Dispose()
    {
        try { dispatcher.InvokeShutdown(); } catch { }
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Runs a test on the UI thread and waits for it. A test that hangs (a dialog nobody answers) fails with what is open.</summary>
    public void Run(Func<Task> test, int seconds = 90)
    {
        lock (unhandled) unhandled.Clear();
        var task = dispatcher.InvokeAsync(async () =>
        {
            // Every test opens its own window and closes it; one that is there already was left behind or opened by the app itself.
            var left = Application.Current.Windows.Cast<Window>().Select(w => $"{w.GetType().Name} \"{w.Title}\"").ToList();
            foreach (var w in Application.Current.Windows.Cast<Window>().ToList()) try { w.Close(); } catch { }
            Assert.True(left.Count == 0, "A window is open before the test starts: " + string.Join(", ", left));
            await test();
        }).Task.Unwrap();
        bool done;
        try { done = task.Wait(TimeSpan.FromSeconds(seconds)); } catch (AggregateException) { done = true; }
        if (!done)
        {
            string open;
            try { open = dispatcher.Invoke(DescribeAndCloseDialogs, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(10)); }
            catch (Exception ex) { open = "(the UI thread does not answer: " + ex.Message + ")"; }
            try { task.Wait(TimeSpan.FromSeconds(10)); } catch { }
            throw new TimeoutException($"The test did not finish within {seconds} s. Open windows: {open}");
        }
        Exception? error = null;
        try { task.GetAwaiter().GetResult(); } catch (Exception ex) { error = ex; }
        Exception[] crashes;
        lock (unhandled) crashes = unhandled.ToArray();
        if (crashes.Length > 0)
            throw new AggregateException("Unhandled exception on the UI thread (the app would have shown its crash dialog and ended)" + (error != null ? "; the test also failed: " + error.Message : ""), crashes);
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    static string DescribeAndCloseDialogs()
    {
        var windows = Application.Current.Windows.Cast<Window>().ToList();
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

/// <summary>Stands in for the recycle bin: removed files go into a folder of the test run.</summary>
public sealed class FolderTrash(string dir) : ITrash
{
    public readonly List<string> Removed = new();

    public void Remove(string path)
    {
        Directory.CreateDirectory(dir);
        File.Move(path, Path.Combine(dir, $"{Removed.Count:000} {Path.GetFileName(path)}"));
        Removed.Add(Path.GetFileName(path));
    }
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
        for (var i = 0; i < 3; i++) await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    static readonly MethodInfo OnClick = typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>A click as the mouse or the space bar makes it: a switch changes its state, then the Click handlers run.</summary>
    public static void Click(ButtonBase button, bool mustBeVisible = true)
    {
        Assert.True(button.IsEnabled, $"The button {Describe(button)} is disabled");
        if (mustBeVisible) Assert.True(button.IsVisible, $"The button {Describe(button)} is not visible");
        OnClick.Invoke(button, null);
    }

    static string Describe(FrameworkElement e) => e.Name.Length > 0 ? e.Name : e is ContentControl { Content: string s } ? $"\"{s}\"" : e.GetType().Name;

    /// <summary>Lets go of something dragged over this element, as Windows reports it: first moved over it, then dropped. Returns the drop.</summary>
    public static DragEventArgs Drop(UIElement target, IDataObject data)
    {
        // WPF keeps the constructor to itself.
        DragEventArgs Make(RoutedEvent what)
        {
            var e = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null,
                [data, DragDropKeyStates.None, DragDropEffects.Copy, target, new Point(5, 5)], null)!;
            e.RoutedEvent = what;
            return e;
        }
        var over = Make(DragDrop.PreviewDragOverEvent);
        target.RaiseEvent(over);
        Assert.Equal(DragDropEffects.Copy, over.Effects);
        var drop = Make(DragDrop.PreviewDropEvent);
        target.RaiseEvent(drop);
        return drop;
    }

    /// <summary>A key pressed while this element has the keyboard.</summary>
    public static void Press(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("The element is not in a shown window");
        var down = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(down);
        if (!down.Handled) target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    /// <summary>Everything of this type below an element, through what is declared and what the templates built.</summary>
    public static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        var seen = new HashSet<DependencyObject>();
        var todo = new Stack<DependencyObject>();
        todo.Push(root);
        while (todo.Count > 0)
        {
            var e = todo.Pop();
            if (!seen.Add(e)) continue;
            if (e is T hit) yield return hit;
            if (e is Visual or System.Windows.Media.Media3D.Visual3D)
                for (var i = VisualTreeHelper.GetChildrenCount(e) - 1; i >= 0; i--) todo.Push(VisualTreeHelper.GetChild(e, i));
            foreach (var child in LogicalTreeHelper.GetChildren(e).OfType<DependencyObject>().Reverse()) todo.Push(child);
        }
    }

    /// <summary>The texts an element shows (labels and boxes), for assertions and for the message of a failed test.</summary>
    public static IEnumerable<string> Texts(DependencyObject root)
    {
        foreach (var e in All<FrameworkElement>(root))
        {
            var text = e switch
            {
                TextBlock t => t.Text.Length > 0 ? t.Text : string.Concat(t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)),
                TextBox t => t.Text,
                ContentControl { Content: string s } => s,
                _ => "",
            };
            if (text.Length > 0) yield return text;
        }
    }

    public static Button ButtonWith(DependencyObject root, string text) =>
        All<Button>(root).FirstOrDefault(b => b.Content as string == text)
        ?? throw new InvalidOperationException($"No button \"{text}\" among: {string.Join(" | ", All<Button>(root).Select(b => b.Content?.ToString()))}");

    /// <summary>A private field of a window that builds its controls in code.</summary>
    public static T Field<T>(object owner, string name) where T : class =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(owner) as T
        ?? throw new InvalidOperationException($"{owner.GetType().Name} has no field {name} of type {typeof(T).Name}");

    /// <summary>The value of a dropdown filled with (code, label) entries.</summary>
    public static void Choose(ComboBox box, string code)
    {
        var item = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == code)
            ?? throw new InvalidOperationException($"The dropdown has no entry \"{code}\": {string.Join(", ", box.Items.OfType<ComboBoxItem>().Select(i => i.Tag))}");
        box.SelectedItem = item;
    }

    /// <summary>
    /// The answer to a dialog that the next action opens. A dialog holds its caller until it is closed, so the answer waits
    /// for it on a timer; <see cref="Expected{T}.Done"/> then says whether it came.
    /// </summary>
    public static Expected<T> Expect<T>(Action<T> answer, int seconds = 15) where T : Window => new(answer, seconds);
}

sealed class Expected<T> where T : Window
{
    readonly DispatcherTimer timer;
    readonly Stopwatch waited = Stopwatch.StartNew();
    Exception? error;
    bool answered, gaveUp;

    public Expected(Action<T> answer, int seconds)
    {
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) =>
        {
            var w = Application.Current.Windows.OfType<T>().FirstOrDefault(x => x.IsLoaded && x.IsVisible);
            if (w == null)
            {
                if (waited.Elapsed > TimeSpan.FromSeconds(seconds)) { timer.Stop(); gaveUp = true; }
                return;
            }
            timer.Stop();
            try { answer(w); } catch (Exception ex) { error = ex; }
            answered = true;
            if (w.IsVisible) try { w.Close(); } catch { }   // an answer that left the dialog open would hold the test for good
        };
        timer.Start();
    }

    /// <summary>For a dialog inside a dialog: its action has returned, so it must have been answered by now.</summary>
    public void AssertAnswered()
    {
        timer.Stop();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        Assert.True(answered, $"No {typeof(T).Name} opened");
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
        timer.Stop();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        Assert.True(answered, $"No {typeof(T).Name} opened");
    }
}
