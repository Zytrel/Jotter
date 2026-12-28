using System.Text;
using Jotter.Core;

namespace Jotter.Desktop;

// The transcript in the making: the local speech model hands over its text piece by piece, and the open note shows it while the
// recording is still worked on. It lives here and in its own place in the window only. It never goes into the transcript box, so it
// cannot be edited, saved, found by the search or brought to Drive, and an earlier transcript is back as soon as the draft is gone.
public sealed partial class MainPresenter
{
    sealed class Draft(string path)
    {
        public string Path => path;
        public readonly StringBuilder Heard = new();   // locked: written by the thread of the speech model
        public bool Queued;                            // locked with it: a look at the new text is already on its way to the UI thread
        public string Text = "";                       // UI thread: as it is shown
    }

    /// <summary>By note. Several at a time in a run that makes all transcripts first and all titles afterwards.</summary>
    readonly Dictionary<string, Draft> drafts = new(FileNames.Comparer);
    /// <summary>The one the speech model works on. Each piece of text goes to the draft that was set when it was heard, never to "the open note".</summary>
    volatile Draft? hearing;
    (string Note, string Text)? draftShown;

    /// <summary>A recording is next: what is heard from now on belongs to it.</summary>
    void BeginDraft(string path) => drafts[Path.GetFileNameWithoutExtension(path)] = hearing = new Draft(path);

    /// <summary>A piece of text from the local speech model (worker thread).</summary>
    void TextHeard(string piece, bool first)
    {
        if (hearing is not { } draft) return;
        lock (draft.Heard)
        {
            if (first) draft.Heard.Clear();
            draft.Heard.Append(' ').Append(piece);
            if (draft.Queued) return;   // pieces come in bursts: one look for all of them
            draft.Queued = true;
        }
        ui.Post(() =>
        {
            string heard;
            lock (draft.Heard) { draft.Queued = false; heard = draft.Heard.ToString(); }
            draft.Text = UnclearMarker.Plain(Annotations.Strip(heard));
            ShowDraft();
        });
    }

    /// <summary>Shows the draft of the open note, or its transcript box when there is none. Text that was typed into the box is never covered.</summary>
    void ShowDraft()
    {
        (string Note, string Text)? now = Selected is { } name && name == shownNote && !transcriptDirty
            && drafts.TryGetValue(name, out var draft) && draft.Text.Length > 0 ? (name, draft.Text) : null;
        if (now == draftShown) return;
        if (now != null && draftShown != null && now.Value.Note != draftShown.Value.Note) view.ShowDraft(null);   // another note begins at its top
        draftShown = now;
        view.ShowDraft(now?.Text);
    }

    /// <summary>How far the draft on screen is scrolled down; null when none is shown.</summary>
    double? DraftPlace => draftShown != null ? view.DraftOffset : null;

    /// <summary>
    /// One step of a run is over. <paramref name="refresh"/> brings the finished transcript into its box, which then shows the place
    /// that was being read. A transcript that still waits for its title is not written yet: its draft stays.
    /// </summary>
    void FinishDraft(string? path, Action refresh)
    {
        var place = path != null && draftShown?.Note is { } note && FileNames.Same(note, Path.GetFileNameWithoutExtension(path)) ? DraftPlace : null;
        refresh();
        if (path == null || heardStore.Find(path) != null) return;
        if (hearing?.Path == path) hearing = null;
        drafts.Remove(Path.GetFileNameWithoutExtension(path));
        ShowDraft();
        if (place is { } offset && view.TranscriptText.Length > 0) view.ScrollTranscriptTo(offset);
    }

    void ClearDrafts()
    {
        hearing = null;
        drafts.Clear();
        ShowDraft();
    }
}
