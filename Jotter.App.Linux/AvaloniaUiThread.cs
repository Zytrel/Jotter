using Avalonia.Threading;

namespace Jotter.App;

/// <summary>The UI thread of the Avalonia app for Jotter.Desktop: its dispatcher and timers.</summary>
sealed class AvaloniaUiThread : IUiThread
{
    static Dispatcher Ui => Dispatcher.UIThread;
    public void Post(Action action) => Ui.Post(action);
    public void Invoke(Action action) { if (Ui.CheckAccess()) action(); else Ui.Invoke(action); }
    public T Invoke<T>(Func<T> action) => Ui.CheckAccess() ? action() : Ui.Invoke(action);
    public IUiTimer CreateTimer(TimeSpan interval) => new Timer(new DispatcherTimer(DispatcherPriority.Background) { Interval = interval });

    sealed class Timer(DispatcherTimer timer) : IUiTimer
    {
        public event EventHandler? Tick { add => timer.Tick += value; remove => timer.Tick -= value; }
        public bool IsEnabled => timer.IsEnabled;
        public void Start() => timer.Start();
        public void Stop() => timer.Stop();
    }
}
