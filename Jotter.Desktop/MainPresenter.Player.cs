using Jotter.Core;

namespace Jotter.Desktop;

public sealed partial class MainPresenter
{
    IAudioPlayback? playback;   // set while playing
    TimeSpan total;      // length of the selected note
    TimeSpan startAt;    // where Play starts (set by seeking while stopped, or where it was stopped)
    IUiTimer? posTimer;
    bool dragging;       // the user holds the seek bar: the shown position is where they point, not where playback is

    /// <summary>Length of the open recording; zero when it has none.</summary>
    public TimeSpan Total => total;

    /// <param name="keepPosition">true for the Pause button: Play continues from there; otherwise the position goes back to 0.</param>
    void StopPlayback(bool keepPosition = false)
    {
        // Taken out first: a player may raise Stopped from inside Stop, and that must find no playback to stop a second time.
        var p = playback; playback = null;
        var pos = p?.Position ?? TimeSpan.Zero;
        p?.Stop(); p?.Dispose();
        posTimer?.Stop();
        startAt = keepPosition && pos < total ? pos : TimeSpan.Zero;
        view.ShowPlaying(false);
        UpdateSeekUi();
    }

    /// <summary>The Play/Pause button.</summary>
    public void PlayPause()
    {
        if (playback != null) { StopPlayback(keepPosition: true); return; }
        StartPlayback();
    }

    void StartPlayback()
    {
        if (Selected == null) return;
        try
        {
            var p = playback = platform.AudioPlayer.Open(AudioPath(Selected), Speeds[speedIndex]);
            if (startAt > TimeSpan.Zero && startAt < p.Duration - TimeSpan.FromMilliseconds(200)) p.Position = startAt;
            // End of file: back to the start. The event also arrives after Stop/Dispose; then it belongs to an old playback and must
            // not reset the position the user stopped at (or stop a newer playback).
            p.Stopped += () => ui.Invoke(() => { if (playback == p) StopPlayback(); });
            p.Play();
        }
        catch (Exception ex)
        {
            Log.Error("Playback failed for " + Selected, ex);
            StopPlayback();
            _ = view.AskAsync(ex.Message);
            return;
        }
        view.ShowPlaying(true);
        posTimer ??= ui.CreateTimer(TimeSpan.FromMilliseconds(100));
        posTimer.Tick -= PosTimer_Tick; posTimer.Tick += PosTimer_Tick; posTimer.Start();
        UpdateSeekUi();
    }

    // Playback speed: the button steps through these; the pitch stays the same.
    static readonly double[] Speeds = [1, 1.25, 1.5, 2];
    int speedIndex;

    /// <summary>The speed button: the next speed; a playing recording continues at the same place with it.</summary>
    public void NextSpeed()
    {
        speedIndex = (speedIndex + 1) % Speeds.Length;
        view.ShowSpeed(Speeds[speedIndex]);
        if (playback == null) return;
        StopPlayback(keepPosition: true);   // continue at the same place with the new speed
        StartPlayback();
    }

    /// <summary>The ±5 s buttons.</summary>
    public void Skip(double seconds)
    {
        if (total <= TimeSpan.Zero) return;
        var t = CurrentPosition + TimeSpan.FromSeconds(seconds);
        var last = total - TimeSpan.FromMilliseconds(300);
        SeekTo(t < TimeSpan.Zero ? TimeSpan.Zero : t > last ? (last > TimeSpan.Zero ? last : TimeSpan.Zero) : t);
    }

    void PosTimer_Tick(object? sender, EventArgs e) { if (!dragging) UpdateSeekUi(); }

    /// <summary>How much of the recording is played, 0 to 1, for the waveform; null while nothing plays or the user holds the seek bar.</summary>
    public double? PlayingFraction => playback == null || dragging || total <= TimeSpan.Zero ? null : AudioTime.Fraction(playback.Position, total);

    TimeSpan CurrentPosition => playback?.Position ?? startAt;

    /// <summary>Refreshes elapsed time, total length and the played part of the waveform.</summary>
    void UpdateSeekUi(TimeSpan? overridePos = null)
    {
        var position = overridePos ?? CurrentPosition;
        view.ShowSeek(position, total);
        ShowHeard(position);
    }

    /// <summary>The seek bar got another width.</summary>
    public void RefreshSeek() => UpdateSeekUi();

    /// <summary>Jumps to the clicked place; works while playing and while stopped (Play then starts there).</summary>
    void SeekTo(TimeSpan t)
    {
        if (total <= TimeSpan.Zero) return;
        if (playback != null) { try { playback.Position = t; } catch (Exception ex) { Log.Error("Seeking failed", ex); } }
        else startAt = t;
        UpdateSeekUi(t);
    }

    public bool Dragging => dragging;

    /// <summary>The user points at a place in the seek bar while holding it: a preview, playback goes on.</summary>
    public void SeekDrag(TimeSpan t) { dragging = true; UpdateSeekUi(t); }

    /// <summary>The user let go of the seek bar there.</summary>
    public void SeekDrop(TimeSpan t) { dragging = false; SeekTo(t); }
}
