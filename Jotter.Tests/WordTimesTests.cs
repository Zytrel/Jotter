using Jotter.Core;

namespace Jotter.Tests;

public class WordTimesTests : IDisposable
{
    readonly string dir = Directory.CreateTempSubdirectory("jotter").FullName;
    readonly WordTimes times;
    public WordTimesTests() => times = new(Path.Combine(dir, "word-times"));
    public void Dispose() => Directory.Delete(dir, true);

    static readonly TimedWord[] Heard = [new(100, "Call"), new(600, "mum"), new(2000, "today.")];

    [Fact] public void They_are_found_by_the_text_whatever_its_line_breaks()
    {
        times.Write("Call (“mum”?)\n\ntoday.", Heard, 5000);
        Assert.Equal([new(100, "Call"), new(600, "(“mum”?)"), new(2000, "today.")], times.Read("Call (“mum”?) \r\n\r\ntoday.", 5100));
        Assert.Empty(times.Read("Call (“mum”?) tomorrow.", 5000));
    }

    [Fact] public void They_do_not_count_for_a_recording_that_was_cut_since()
    {
        times.Write("Call mum today.", Heard, 5000);
        Assert.Empty(times.Read("Call mum today.", 8000));
    }

    [Fact] public void No_text_is_left_in_the_files()
    {
        times.Write("Call mum today.", Heard, 5000);
        Assert.Equal("5000 100 600 2000", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(dir, "word-times")))));
    }

    [Fact] public void A_correction_takes_them_along_and_can_be_taken_back()
    {
        times.Write("Call mum today.", Heard, 5000);
        times.Move("Call mum today.", "Call today.");
        Assert.Equal([new(100, "Call"), new(2000, "today.")], times.Read("Call today.", 5000));
        times.Move("Call today.", "Call mum today.");
        Assert.Equal(Heard, times.Read("Call mum today.", 5000));
        times.Move("Never heard.", "Heard.");
        Assert.Empty(times.Read("Heard.", 5000));
    }

    [Fact] public void A_damaged_file_counts_as_none()
    {
        times.Write("Call mum today.", Heard, 5000);
        File.WriteAllText(Directory.GetFiles(Path.Combine(dir, "word-times"))[0], "5000 x");
        Assert.Empty(times.Read("Call mum today.", 5000));
    }

    [Fact] public void A_paragraph_begins_before_the_mark_of_an_unclear_word()
        => Assert.Equal("Call.\n\n(“Mum”?) knows.", Pauses.Paragraphs("Call. (“Mum”?) knows.", [new(0, "Call."), new(5000, "Mum"), new(5500, "knows.")], [new(1000, 5000)]));
}
