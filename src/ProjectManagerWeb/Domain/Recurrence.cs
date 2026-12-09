using ProjectManagerWeb.Data;

namespace ProjectManagerWeb.Domain;

/// <summary>
/// Works out when the next occurrence of a repeating task is due.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="RepeatFrom.DueDate"/> keeps a fixed schedule: the next date counts from the
/// previous due date, so a weekly Monday task done on Wednesday is next due on Monday.
/// If that date has already passed (the task was done late), it keeps stepping forward
/// until the next date is after the day it was completed, so a new occurrence is never
/// born overdue.
/// </para>
/// <para>
/// <see cref="RepeatFrom.Completion"/> is movable: the next date counts from the day the
/// task was completed, e.g. an oil change 3 months after the last one.
/// </para>
/// <para>
/// Months and years land on <c>anchorDay</c>, or on the last day of a month too short for
/// it: a series anchored on the 31st goes Jan 31, Feb 28, Mar 31.
/// </para>
/// </remarks>
public static class Recurrence
{
    public const int MaxEvery = 999;

    public static DateOnly NextDueDate(
        RepeatUnit unit,
        int every,
        RepeatFrom from,
        DateOnly? dueDate,
        int? anchorDay,
        DateOnly completedOn)
    {
        every = Math.Clamp(every, 1, MaxEvery);

        if (from == RepeatFrom.Completion)
        {
            return Step(completedOn, unit, every, completedOn.Day);
        }

        if (dueDate is null)
        {
            return Step(completedOn, unit, every, anchorDay ?? completedOn.Day);
        }

        var anchor = anchorDay ?? dueDate.Value.Day;
        var next = Step(dueDate.Value, unit, every, anchor);
        while (next <= completedOn)
        {
            next = Step(next, unit, every, anchor);
        }

        return next;
    }

    /// <summary>"Every 3 months after completion", "Every year", "Every 2 weeks".</summary>
    public static string Describe(RepeatUnit unit, int every, RepeatFrom from)
    {
        var name = unit.ToString().ToLowerInvariant();
        var period = every == 1 ? $"Every {name}" : $"Every {every} {name}s";
        return from == RepeatFrom.Completion ? $"{period} after completion" : period;
    }

    private static DateOnly Step(DateOnly from, RepeatUnit unit, int every, int anchorDay) => unit switch
    {
        RepeatUnit.Day => from.AddDays(every),
        RepeatUnit.Week => from.AddDays(7 * every),
        RepeatUnit.Month => OnDay(from.AddMonths(every), anchorDay),
        RepeatUnit.Year => OnDay(from.AddYears(every), anchorDay),
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, null),
    };

    private static DateOnly OnDay(DateOnly month, int day) =>
        new(month.Year, month.Month, Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)));
}
