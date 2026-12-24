using System.Windows.Threading;

namespace Jotter.App;

/// <summary>The UI thread of the WPF app for Jotter.Desktop: its dispatcher and timers.</summary>
sealed class WpfUiThread(Dispatcher dispatcher) : IUiThread
{
    public void Post(Action action) => dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
    public void Invoke(Action action) => dispatcher.Invoke(action);
    public T Invoke<T>(Func<T> action) => dispatcher.Invoke(action);
    public IUiTimer CreateTimer(TimeSpan interval) => new Timer(new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = interval });

    sealed class Timer(DispatcherTimer timer) : IUiTimer
    {
        public event EventHandler? Tick { add => timer.Tick += value; remove => timer.Tick -= value; }
        public bool IsEnabled => timer.IsEnabled;
        public void Start() => timer.Start();
        public void Stop() => timer.Stop();
    }
}
