using Jotter.Core;
using Xunit;

public class AnnotationsTests
{
    [Theory]
    [InlineData("[BLANK_AUDIO]")]
    [InlineData("[Musik]")]
    [InlineData("[(\"Musik\"?)]")]                // the unclear mark inside an annotation: this became the title "[]"
    [InlineData(" [Musik]  (Lachen) *Seufzen* ♪♪ ")]
    [InlineData("((\"Gelächter\"?))")]
    [InlineData("(Räuspern)")]
    public void Sounds_without_words_count_as_no_speech(string text) => Assert.True(Annotations.IsNoSpeech(text));

    [Fact] public void Words_and_unclear_marks_stay()
    {
        Assert.Equal("Termin am (\"Montag\"?) verschieben.", Annotations.Strip("[Musik] Termin am (\"Montag\"?) verschieben."));
        Assert.False(Annotations.IsNoSpeech("Ja (\"gut\"?)"));
    }

    [Fact] public void A_title_without_letters_becomes_Note()
    {
        Assert.Equal("Note", new HeuristicTitleGenerator().Generate("[] ..."));
        Assert.Null(TextTasks.CleanTitle("[ ]"));
    }
}
