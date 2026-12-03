namespace ProjectManagerWeb.Domain;

public enum DueStatus
{
    None,
    Overdue,
    DueToday,
    DueSoon,
    Later,
    Completed,
}

public static class DueStatusCalculator
{
    /// <summary>How many days ahead counts as "due soon".</summary>
    public const int SoonWindowDays = 7;

    public static DueStatus For(DateOnly? dueDate, bool isCompleted, DateOnly today)
    {
        if (isCompleted)
        {
            return DueStatus.Completed;
        }

        if (dueDate is not { } due)
        {
            return DueStatus.None;
        }

        if (due < today)
        {
            return DueStatus.Overdue;
        }

        if (due == today)
        {
            return DueStatus.DueToday;
        }

        return due <= today.AddDays(SoonWindowDays) ? DueStatus.DueSoon : DueStatus.Later;
    }

    /// <summary>Bootstrap badge class for a status.</summary>
    public static string BadgeClass(DueStatus status) => status switch
    {
        DueStatus.Overdue => "text-bg-danger",
        DueStatus.DueToday => "text-bg-warning",
        DueStatus.DueSoon => "text-bg-info",
        DueStatus.Completed => "text-bg-success",
        _ => "text-bg-light border",
    };

    /// <summary>Short human description, e.g. "3 days overdue" or "due in 2 days".</summary>
    public static string Describe(DateOnly? dueDate, bool isCompleted, DateOnly today)
    {
        if (isCompleted)
        {
            return "done";
        }

        if (dueDate is not { } due)
        {
            return "no due date";
        }

        var days = due.DayNumber - today.DayNumber;
        return days switch
        {
            < -1 => $"{-days} days overdue",
            -1 => "1 day overdue",
            0 => "due today",
            1 => "due tomorrow",
            _ => $"due in {days} days",
        };
    }
}
