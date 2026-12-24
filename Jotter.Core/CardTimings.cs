namespace Jotter.Core;

/// <summary>
/// How long the local text model takes for one request on this PC: on the CPU, on the graphics card, and for the first
/// request on the card with loading. Measured as Jotter works and kept in the settings. From it "Automatic" decides, on a
/// card too small for both models, whether a run with many recordings is faster with the text model on the card
/// (loaded once, after all transcripts) than with it on the CPU.
/// </summary>
public static class CardTimings
{
    /// <summary>Used until something was measured. The card figures are from a GTX 970.</summary>
    public const double DefaultCpu = 5, DefaultCardLoad = 35;
    /// <summary>The speech model has to come back onto the card for the next run.</summary>
    public const double SpeechReload = 10;
    const double Weight = 0.3;   // of a new measurement against the kept average

    public static double Add(double kept, double seconds) => kept <= 0 ? seconds : kept * (1 - Weight) + seconds * Weight;

    /// <summary>Notes the time of one request in the settings. A request that also loaded the model only counts for the card's loading time.</summary>
    public static void Note(Settings s, bool onCard, bool withLoading, double seconds)
    {
        if (seconds <= 0 || seconds > 120) return;   // longer: a download or a question to the user was part of it
        if (onCard && withLoading) s.TextCardLoadSeconds = Add(s.TextCardLoadSeconds, seconds);
        else if (onCard) s.TextCardSeconds = Add(s.TextCardSeconds, seconds);
        else if (!withLoading) s.TextCpuSeconds = Add(s.TextCpuSeconds, seconds);
    }

    /// <summary>
    /// True when <paramref name="waiting"/> titles are made sooner with the text model on the card, the swap of the two
    /// models included, than on the CPU next to the loaded speech model.
    /// </summary>
    public static bool CardPays(Settings s, int waiting)
    {
        var cpu = s.TextCpuSeconds > 0 ? s.TextCpuSeconds : DefaultCpu;
        var card = s.TextCardSeconds > 0 ? s.TextCardSeconds : cpu / 4;
        var swap = (s.TextCardLoadSeconds > 0 ? s.TextCardLoadSeconds : DefaultCardLoad) + SpeechReload;
        return waiting * cpu > swap + waiting * card;
    }
}
