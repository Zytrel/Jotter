namespace Jotter.Desktop;

/// <summary>The thread the window lives on. Everything in <see cref="MainPresenter"/> runs there unless it says otherwise.</summary>
public interface IUiThread
{
    /// <summary>Runs the action on the UI thread later, after what is queued already. Safe from any thread.</summary>
    void Post(Action action);
    /// <summary>Runs the action on the UI thread and waits for it. Safe from any thread (on the UI thread it runs at once).</summary>
    void Invoke(Action action);
    T Invoke<T>(Func<T> action);
    /// <summary>A timer whose ticks arrive on the UI thread. It is stopped until <see cref="IUiTimer.Start"/>.</summary>
    IUiTimer CreateTimer(TimeSpan interval);
}

public interface IUiTimer
{
    event EventHandler? Tick;
    bool IsEnabled { get; }
    /// <summary>Starts the timer; a running one is left alone (its interval is not started again).</summary>
    void Start();
    void Stop();
}
