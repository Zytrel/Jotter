using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;

namespace Jotter.App;

/// <summary>
/// The short, eased moves of switches, dropdowns and lights. One move per control and property at a time: a new one goes on from
/// the value shown at that moment. Moves run with the frames of the window, so a window nobody sees costs nothing.
/// </summary>
static class Motion
{
    public static readonly TimeSpan Short = TimeSpan.FromMilliseconds(180);

    /// <summary>The animation effects of the desktop (GNOME, KDE and others keep it in the same setting); on where nothing can be read.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>Asks the desktop once, in the background.</summary>
    public static void ReadSetting() => Task.Run(() =>
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("gsettings", "get org.gnome.desktop.interface enable-animations") { RedirectStandardOutput = true, RedirectStandardError = true });
            if (p != null && p.StandardOutput.ReadToEnd().Trim() == "false") Enabled = false;
        }
        catch { /* no gsettings: animations stay on */ }
    });

    public static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);
    public static double EaseInOut(double t) => 0.5 - 0.5 * Math.Cos(Math.PI * t);
    public static double Even(double t) => t;

    sealed class Running { public int Number; public Dictionary<object, int> Moves = []; }
    static readonly ConditionalWeakTable<Control, Running> running = [];

    /// <summary>Brings a value to its new state from where it is now. Jumps when <paramref name="animate"/> is false or effects are off.</summary>
    public static void To(Control control, AvaloniaProperty<double> property, double to, TimeSpan time, bool animate = true, Func<double, double>? ease = null, Action? done = null)
    {
        var from = (double)control.GetValue(property)!;
        if (from == to || !animate || !Enabled || double.IsNaN(from) || double.IsInfinity(from) || double.IsInfinity(to))
        {
            Stop(control, property);
            control.SetValue(property, to);
            done?.Invoke();
            return;
        }
        Run(control, property, time, t => control.SetValue(property, from + (to - from) * (ease ?? EaseOut)(t)), done: done);
    }

    /// <summary>Ends a move where it is.</summary>
    public static void Stop(Control control, object key) { if (running.TryGetValue(control, out var r)) r.Moves.Remove(key); }

    public static bool IsRunning(Control control, object key) => running.TryGetValue(control, out var r) && r.Moves.ContainsKey(key);

    /// <summary>
    /// Calls <paramref name="frame"/> with 0 to 1 over this time, again and again with <paramref name="forever"/>. Ends at once (at 1)
    /// for a control that is in no window.
    /// </summary>
    public static void Run(Control control, object key, TimeSpan time, Action<double> frame, bool forever = false, Action? done = null, double startAt = 0)
    {
        var mine = running.GetOrCreateValue(control);
        var number = mine.Moves[key] = ++mine.Number;
        if (TopLevel.GetTopLevel(control) is not { } top) { mine.Moves.Remove(key); if (!forever) { frame(1); done?.Invoke(); } return; }
        TimeSpan? start = null;
        void Next(TimeSpan now)
        {
            if (!mine.Moves.TryGetValue(key, out var latest) || latest != number) return;
            start ??= now - time * startAt;
            var t = (now - start.Value) / time;
            if (forever) t -= Math.Floor(t);
            else if (t >= 1)
            {
                mine.Moves.Remove(key);
                frame(1);
                done?.Invoke();
                return;
            }
            frame(Math.Max(0, t));
            top.RequestAnimationFrame(Next);
        }
        frame(startAt);
        top.RequestAnimationFrame(Next);
    }
}
