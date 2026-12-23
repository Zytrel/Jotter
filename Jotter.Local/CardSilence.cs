using Jotter.Core;

namespace Jotter.Local;

/// <summary>
/// A graphics card short of memory can return nothing, or only part of a recording, without any error. "No speech" gets a
/// recording deleted or remembered as silent, so the card alone never decides that: the CPU listens again.
/// </summary>
public static class CardSilence
{
    /// <param name="onCpu">Transcribes the same audio on the CPU. A failure or cancellation reaches the caller: an
    /// unchecked "no speech" is never returned.</param>
    /// <param name="cardMissedSpeech">Called when the CPU hears words where the card heard none.</param>
    public static async Task<string> ConfirmAsync(string cardText, Func<Task<string>> onCpu, Action cardMissedSpeech)
    {
        if (!Annotations.IsNoSpeech(cardText)) return cardText;
        var text = await onCpu();
        // A stock phrase such as "Thank you" is what the model makes of noise: no reason to distrust the card.
        if (!Annotations.IsNoSpeech(text) && !PhantomText.IsStockPhrase(text)) cardMissedSpeech();
        return text;
    }
}
