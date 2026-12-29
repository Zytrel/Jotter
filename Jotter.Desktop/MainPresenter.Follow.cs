using Jotter.Core;

namespace Jotter.Desktop;

// Reading along: the passage of the transcript that is heard while the open recording plays, or where it was paused.
public sealed partial class MainPresenter
{
    TextFollow? follow;          // for the text in the transcript box; null after it changed
    TimeSpan followLength;
    TextPassage? heard;          // what the window marks

    void ShowHeard(TimeSpan position)
    {
        TextPassage? now = null;
        if (total > TimeSpan.Zero && shownNote != null && shownNote == Selected && (playback != null || position > TimeSpan.Zero && position < total))
        {
            if (follow == null || followLength != total)
            {
                follow = new TextFollow(view.TranscriptText, [], total.TotalMilliseconds);
                followLength = total;
            }
            now = follow.At(position.TotalMilliseconds);
        }
        if (now == heard) return;
        heard = now;
        view.ShowHeard(now);
    }

    /// <summary>The text in the box is another one: its passages begin elsewhere.</summary>
    void FollowNewText()
    {
        follow = null;
        if (heard != null) ShowHeard(CurrentPosition);
    }
}
