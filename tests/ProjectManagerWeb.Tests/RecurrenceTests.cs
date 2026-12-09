using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Tests;

public class RecurrenceTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    [Theory]
    [InlineData(RepeatUnit.Day, 1, "2026-12-08")]
    [InlineData(RepeatUnit.Day, 10, "2026-12-17")]
    [InlineData(RepeatUnit.Week, 1, "2026-12-14")]
    [InlineData(RepeatUnit.Week, 2, "2026-12-21")]
    [InlineData(RepeatUnit.Month, 1, "2027-01-07")]
    [InlineData(RepeatUnit.Month, 3, "2027-03-07")]
    [InlineData(RepeatUnit.Year, 1, "2027-12-07")]
    public void Fixed_schedule_counts_from_the_due_date(RepeatUnit unit, int every, string expected)
    {
        // Due Monday Dec 7, done early on Saturday Dec 5.
        var next = Recurrence.NextDueDate(unit, every, RepeatFrom.DueDate, D(2026, 12, 7), null, completedOn: D(2026, 12, 5));

        Assert.Equal(DateOnly.Parse(expected), next);
    }

    [Fact]
    public void Fixed_schedule_ignores_when_it_was_done_within_the_period()
    {
        // Weekly on Monday Dec 7, done Wednesday Dec 9: still next Monday.
        var next = Recurrence.NextDueDate(RepeatUnit.Week, 1, RepeatFrom.DueDate, D(2026, 12, 7), null, completedOn: D(2026, 12, 9));

        Assert.Equal(D(2026, 12, 14), next);
    }

    [Fact]
    public void Fixed_schedule_done_late_skips_dates_already_past()
    {
        // Weekly on Monday Nov 16, done Dec 9: Nov 23, 30 and Dec 7 have passed.
        var next = Recurrence.NextDueDate(RepeatUnit.Week, 1, RepeatFrom.DueDate, D(2026, 11, 16), null, completedOn: D(2026, 12, 9));

        Assert.Equal(D(2026, 12, 14), next);
    }

    [Fact]
    public void Fixed_schedule_done_on_the_next_date_moves_past_it()
    {
        var next = Recurrence.NextDueDate(RepeatUnit.Day, 1, RepeatFrom.DueDate, D(2026, 12, 7), null, completedOn: D(2026, 12, 8));

        Assert.Equal(D(2026, 12, 9), next);
    }

    [Theory]
    [InlineData(RepeatUnit.Day, 3, "2026-12-12")]
    [InlineData(RepeatUnit.Week, 2, "2026-12-23")]
    [InlineData(RepeatUnit.Month, 3, "2027-03-09")]
    [InlineData(RepeatUnit.Year, 1, "2027-12-09")]
    public void Movable_counts_from_the_day_it_was_done(RepeatUnit unit, int every, string expected)
    {
        // Was due Nov 1 (anchored on the 1st), done Dec 9.
        var next = Recurrence.NextDueDate(unit, every, RepeatFrom.Completion, D(2026, 11, 1), anchorDay: 1, completedOn: D(2026, 12, 9));

        Assert.Equal(DateOnly.Parse(expected), next);
    }

    [Fact]
    public void Without_a_due_date_counts_from_the_day_it_was_done()
    {
        var next = Recurrence.NextDueDate(RepeatUnit.Week, 1, RepeatFrom.DueDate, null, null, completedOn: D(2026, 12, 9));

        Assert.Equal(D(2026, 12, 16), next);
    }

    [Fact]
    public void Monthly_on_the_31st_uses_the_last_day_of_short_months_and_comes_back()
    {
        var feb = Recurrence.NextDueDate(RepeatUnit.Month, 1, RepeatFrom.DueDate, D(2027, 1, 31), anchorDay: 31, completedOn: D(2027, 1, 30));
        var mar = Recurrence.NextDueDate(RepeatUnit.Month, 1, RepeatFrom.DueDate, feb, anchorDay: 31, completedOn: D(2027, 2, 27));

        Assert.Equal(D(2027, 2, 28), feb);
        Assert.Equal(D(2027, 3, 31), mar);
    }

    [Fact]
    public void Yearly_on_leap_day_falls_on_feb_28_then_returns()
    {
        var next = Recurrence.NextDueDate(RepeatUnit.Year, 1, RepeatFrom.DueDate, D(2028, 2, 29), anchorDay: 29, completedOn: D(2028, 2, 1));
        var leap = Recurrence.NextDueDate(RepeatUnit.Year, 4, RepeatFrom.DueDate, D(2028, 2, 29), anchorDay: 29, completedOn: D(2028, 2, 1));

        Assert.Equal(D(2029, 2, 28), next);
        Assert.Equal(D(2032, 2, 29), leap);
    }

    [Fact]
    public void Every_below_one_counts_as_one()
    {
        var next = Recurrence.NextDueDate(RepeatUnit.Day, 0, RepeatFrom.DueDate, D(2026, 12, 7), null, completedOn: D(2026, 12, 1));

        Assert.Equal(D(2026, 12, 8), next);
    }

    [Theory]
    [InlineData(RepeatUnit.Week, 1, RepeatFrom.DueDate, "Every week")]
    [InlineData(RepeatUnit.Month, 3, RepeatFrom.Completion, "Every 3 months after completion")]
    [InlineData(RepeatUnit.Day, 10, RepeatFrom.DueDate, "Every 10 days")]
    public void Describes_the_rule(RepeatUnit unit, int every, RepeatFrom from, string expected)
    {
        Assert.Equal(expected, Recurrence.Describe(unit, every, from));
    }
}
