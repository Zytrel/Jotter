namespace Jotter.Core;

/// <summary>The headings of the note list, by the day a note was recorded.</summary>
public enum NoteGroup { Today, Yesterday, ThisWeek, ThisMonth, ThisYear, Older }

public static class NoteGroups
{
    /// <summary>
    /// Each note goes under the narrowest heading that fits: today, yesterday (also when that was last week, month or year),
    /// earlier this week (which begins on <paramref name="firstDayOfWeek"/>
    /// and may reach back into last month or year), earlier this month, earlier this year, or older. A day in the future counts as today.
    /// </summary>
    public static NoteGroup Of(DateTime day, DateTime today, DayOfWeek firstDayOfWeek)
    {
        day = day.Date; today = today.Date;
        if (day >= today) return NoteGroup.Today;
        if (day == today.AddDays(-1)) return NoteGroup.Yesterday;
        var weekStart = today.AddDays(-(((int)today.DayOfWeek - (int)firstDayOfWeek + 7) % 7));
        if (day >= weekStart) return NoteGroup.ThisWeek;
        if (day.Year != today.Year) return NoteGroup.Older;
        return day.Month == today.Month ? NoteGroup.ThisMonth : NoteGroup.ThisYear;
    }
}
