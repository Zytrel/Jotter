using Jotter.Core;

namespace Jotter.Tests;

public class CardTimingsTests
{
    [Fact] public void Nothing_measured_a_few_notes_stay_on_the_CPU_and_many_go_to_the_card()
    {
        var s = new Settings();
        Assert.False(CardTimings.CardPays(s, 1));
        Assert.False(CardTimings.CardPays(s, 5));
        Assert.True(CardTimings.CardPays(s, 50));
    }

    [Fact] public void The_measured_times_of_this_PC_decide()
    {
        // Measured on a GTX 970 next to a 4-core CPU, before the instructions were kept: 10.5 s, 2.6 s, 35 s.
        var slow = new Settings { TextCpuSeconds = 10.5, TextCardSeconds = 2.6, TextCardLoadSeconds = 35 };
        Assert.False(CardTimings.CardPays(slow, 5));
        Assert.True(CardTimings.CardPays(slow, 6));
        // A CPU as fast as the card never pays for the swap.
        var fast = new Settings { TextCpuSeconds = 2.5, TextCardSeconds = 2.6, TextCardLoadSeconds = 35 };
        Assert.False(CardTimings.CardPays(fast, 1000));
    }

    [Fact] public void Each_request_goes_to_its_own_average_and_loading_on_the_CPU_or_a_download_is_left_out()
    {
        var s = new Settings();
        CardTimings.Note(s, onCard: false, withLoading: true, 30);
        CardTimings.Note(s, onCard: true, withLoading: true, 900);   // a download was part of it
        Assert.Equal((0, 0, 0), (s.TextCpuSeconds, s.TextCardSeconds, s.TextCardLoadSeconds));
        CardTimings.Note(s, onCard: false, withLoading: false, 4);
        CardTimings.Note(s, onCard: true, withLoading: true, 35);
        CardTimings.Note(s, onCard: true, withLoading: false, 2);
        Assert.Equal((4, 2, 35), (s.TextCpuSeconds, s.TextCardSeconds, s.TextCardLoadSeconds));
        CardTimings.Note(s, onCard: false, withLoading: false, 14);
        Assert.Equal(7, s.TextCpuSeconds, 3);   // moves towards the new time, does not jump
    }
}
