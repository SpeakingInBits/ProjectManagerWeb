using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Tests;

public class DueStatusCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 2);

    [Theory]
    [InlineData(-3, DueStatus.Overdue)]
    [InlineData(-1, DueStatus.Overdue)]
    [InlineData(0, DueStatus.DueToday)]
    [InlineData(1, DueStatus.DueSoon)]
    [InlineData(7, DueStatus.DueSoon)]
    [InlineData(8, DueStatus.Later)]
    public void Classifies_open_tasks_by_days_until_due(int daysFromToday, DueStatus expected)
    {
        Assert.Equal(expected, DueStatusCalculator.For(Today.AddDays(daysFromToday), isCompleted: false, Today));
    }

    [Fact]
    public void Open_task_without_due_date_has_no_status()
    {
        Assert.Equal(DueStatus.None, DueStatusCalculator.For(null, isCompleted: false, Today));
    }

    [Fact]
    public void Completed_task_is_completed_even_when_past_due()
    {
        Assert.Equal(DueStatus.Completed, DueStatusCalculator.For(Today.AddDays(-10), isCompleted: true, Today));
    }

    [Theory]
    [InlineData(-5, "5 days overdue")]
    [InlineData(-1, "1 day overdue")]
    [InlineData(0, "due today")]
    [InlineData(1, "due tomorrow")]
    [InlineData(4, "due in 4 days")]
    public void Describes_due_dates(int daysFromToday, string expected)
    {
        Assert.Equal(expected, DueStatusCalculator.Describe(Today.AddDays(daysFromToday), isCompleted: false, Today));
    }
}
