using Jotter.Core;

namespace Jotter.Tests;

/// <summary>Transcripts longer than the local model can take are corrected piece by piece.</summary>
public class LongCorrectionTests
{
    // 60 sentences, about 3000 characters, a mark in every tenth, one line break in the middle.
    static readonly string Long = string.Concat(Enumerable.Range(1, 60).Select(i =>
        (i % 10 == 0 ? $"Satz {i} hat ein (\"Wort\"?) darin." : $"Das ist der Satz Nummer {i} in dieser Notiz.") + (i == 30 ? "\n\n" : " "))).TrimEnd();

    static TextTasks Tasks(Func<string, string?> answer, List<string>? asked = null) =>
        new((_, user, _, _) => { asked?.Add(user); return Task.FromResult(answer(user)); }, new HeuristicTitleGenerator());

    static string Correct(string piece) => piece.Replace("(\"Wort\"?)", "Word (\"Wort\"?)");

    [Fact] public void Pieces_end_after_sentences_and_add_up_to_the_text()
    {
        var pieces = TextTasks.SplitAfterSentences(Long);
        Assert.True(pieces.Count >= 3);
        Assert.Equal(Long, string.Concat(pieces));
        Assert.All(pieces, p => { Assert.True(p.Length <= 1200); Assert.EndsWith(".", p.TrimEnd()); });
    }

    [Fact] public void Text_without_sentences_is_cut_between_words_and_never_inside_a_mark()
    {
        var text = string.Join(' ', Enumerable.Repeat("und dann (\"Wort\"?) weiter", 100));
        var pieces = TextTasks.SplitAfterSentences(text, 100);
        Assert.Equal(text, string.Concat(pieces));
        Assert.All(pieces, p => Assert.Equal(p.Split("(\"").Length, p.Split("\"?)").Length));
    }

    [Fact] public async Task Every_mark_of_a_long_text_is_corrected_and_nothing_else_changes()
    {
        var asked = new List<string>();
        Assert.Equal(Correct(Long), await Tasks(Correct, asked).CorrectAsync(Long));
        Assert.True(asked.Count >= 3);
        Assert.All(asked, a => Assert.True(a.Length <= 1200));
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("drops the last sentence")]
    [InlineData("repeats the first sentence")]
    public async Task A_piece_with_a_bad_answer_keeps_its_original_text(string fault)
    {
        var first = TextTasks.SplitAfterSentences(Long)[0].TrimEnd();
        var result = await Tasks(piece => piece != first ? Correct(piece) : fault switch
        {
            "nothing" => null,
            "drops the last sentence" => Correct(piece)[..(Correct(piece).TrimEnd('.').LastIndexOf('.') + 1)],
            _ => Correct(piece)[..(Correct(piece).IndexOf('.') + 1)] + " " + Correct(piece),
        }).CorrectAsync(Long);
        Assert.StartsWith(first, result);
        Assert.Equal(Correct(Long)[Correct(first).Length..], result[first.Length..]);
    }
}

/// <summary>The local model is asked word by word.</summary>
public class WordCorrectionTests
{
    static TextTasks Tasks(Func<string, string?> answer, List<string>? asked = null) =>
        new((_, user, _, _) => { asked?.Add(user); return Task.FromResult(answer(user)); }, new HeuristicTitleGenerator(), wordByWord: true);

    static string Heard(string user) => user[(user.LastIndexOf(": ", StringComparison.Ordinal) + 2)..];

    [Theory]
    [InlineData("Zahnartzt", "Zahnarzt", true)]
    [InlineData("invoyce", "invoice", true)]
    [InlineData("Brod", "Brot", true)]
    [InlineData("Werkstadt", "Auto", false)]
    [InlineData("Brod", "Bread", false)]
    [InlineData("Brod", "brod", false)]
    [InlineData("Brod", "Brot und", false)]
    [InlineData("Brod", "", false)]
    public void Only_a_close_single_word_is_taken(string heard, string answer, bool taken) =>
        Assert.Equal(taken, TextTasks.IsCloseWord(heard, answer));

    [Fact] public async Task The_word_is_written_before_the_mark_and_nothing_else_changes()
    {
        var asked = new List<string>();
        var text = "Erst das.\nIch rufe den (\"Zahnartzt\"?) an, dann kaufe ich (\"Brod\"?). Fertig um (\"15\"?) Uhr.";
        var result = await Tasks(u => Heard(u) == "Brod" ? "\"Brot\".\nNoch was" : "Zahnarzt", asked).CorrectAsync(text);
        Assert.Equal("Erst das.\nIch rufe den Zahnarzt (\"Zahnartzt\"?) an, dann kaufe ich Brot (\"Brod\"?). Fertig um (\"15\"?) Uhr.", result);
        Assert.Equal(2, asked.Count);   // the number is not asked about
        Assert.Equal("Sentence: Ich rufe den Zahnartzt an, dann kaufe ich Brod.\nUnsure word: Zahnartzt", asked[0]);
    }

    [Fact] public async Task Local_context_stops_at_a_line_break_even_without_punctuation()
    {
        var asked = new List<string>();
        var text = "Previous line\nUm (\"12\"?) kaufe ich (\"Brod\"?) und (\"Milch\"?)\nNext line";
        Assert.Equal(text, await Tasks(_ => null, asked).CorrectAsync(text));
        Assert.Equal("Sentence: Um 12 kaufe ich Brod und Milch\nUnsure word: Brod", asked[0]);
        Assert.Equal("Sentence: Um 12 kaufe ich Brod und Milch\nUnsure word: Milch", asked[1]);
    }

    [Fact] public async Task Local_context_limits_apply_to_plain_text_on_both_sides()
    {
        var asked = new List<string>();
        var text = new string('A', 220) + " (\"zu\"?) (\"Brod\"?) (\"12\"?) " + new string('B', 220);
        await Tasks(_ => null, asked).CorrectAsync(text);
        Assert.Equal("Sentence: " + new string('A', 196) + " zu Brod 12 " + new string('B', 196) + "\nUnsure word: Brod", Assert.Single(asked));
    }

    [Fact] public async Task Without_a_usable_answer_the_text_stays()
    {
        var text = "Die (\"Werkstadt\"?) hat (\"Bremsen\"?) getauscht.";
        Assert.Equal(text, await Tasks(u => Heard(u) == "Bremsen" ? null : "Auto").CorrectAsync(text));
    }
}

/// <summary>Typographic marks in the transcript: the model is asked with straight ones, the result has the transcript's own.</summary>
public class QuotedCorrectionTests
{
    [Fact] public async Task The_local_word_correction_keeps_the_marks_of_the_transcript()
    {
        var tasks = new TextTasks((_, _, _, _) => Task.FromResult<string?>("Brot"), new HeuristicTitleGenerator(), wordByWord: true);
        Assert.Equal("Ich kaufe Brot („Brod“?) ein.", await tasks.CorrectAsync("Ich kaufe („Brod“?) ein."));
    }

    [Fact] public async Task An_answer_with_typographic_marks_is_accepted()
    {
        var tasks = new TextTasks((_, user, _, _) => Task.FromResult<string?>(user.Replace("(\"Brod\"?)", "Brot (“Brod”?)")), new HeuristicTitleGenerator());
        Assert.Equal("Ich kaufe Brot („Brod“?) ein.", await tasks.CorrectAsync("Ich kaufe („Brod“?) ein."));
    }
}
