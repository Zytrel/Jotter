using Jotter.Core;
using Xunit;

public class NoteGroupsTests
{
    // Sunday 20 December 2026; the week began on Monday the 14th.
    static readonly DateTime Today = new(2026, 12, 20);

    static NoteGroup Of(string day, DayOfWeek first = DayOfWeek.Monday) => NoteGroups.Of(DateTime.Parse(day), Today, first);

    [Theory]
    [InlineData("2026-12-20", NoteGroup.Today)]
    [InlineData("2026-12-21", NoteGroup.Today)]       // a clock that runs ahead
    [InlineData("2026-12-19", NoteGroup.Yesterday)]
    [InlineData("2026-12-18", NoteGroup.ThisWeek)]
    [InlineData("2026-12-14", NoteGroup.ThisWeek)]
    [InlineData("2026-12-13", NoteGroup.ThisMonth)]
    [InlineData("2026-12-01", NoteGroup.ThisMonth)]
    [InlineData("2026-11-30", NoteGroup.ThisYear)]
    [InlineData("2026-01-01", NoteGroup.ThisYear)]
    [InlineData("2025-12-31", NoteGroup.Older)]
    public void Each_day_goes_under_the_narrowest_heading(string day, NoteGroup expected) => Assert.Equal(expected, Of(day));

    [Fact] public void The_week_begins_on_the_given_day()
    {
        // With Sunday as the first day, today opens the week: the day before yesterday already belongs to "this month".
        Assert.Equal(NoteGroup.ThisMonth, Of("2026-12-18", DayOfWeek.Sunday));
        Assert.Equal(NoteGroup.Yesterday, Of("2026-12-19", DayOfWeek.Sunday));
    }

    [Fact] public void This_week_reaches_back_over_the_turn_of_the_year()
    {
        var friday = new DateTime(2027, 1, 1);
        Assert.Equal(NoteGroup.ThisWeek, NoteGroups.Of(new DateTime(2026, 12, 28), friday, DayOfWeek.Monday));
        Assert.Equal(NoteGroup.Yesterday, NoteGroups.Of(new DateTime(2026, 12, 31), friday, DayOfWeek.Monday));
        Assert.Equal(NoteGroup.Older, NoteGroups.Of(new DateTime(2026, 12, 27), friday, DayOfWeek.Monday));
    }
}
