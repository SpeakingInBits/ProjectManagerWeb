namespace ProjectManagerWeb.Domain;

public static class RelativeTime
{
    /// <summary>"just now", "5 min ago", "3 h ago", "1 day ago", "12 days ago".</summary>
    public static string Describe(DateTimeOffset then, DateTimeOffset now)
    {
        var elapsed = now - then;
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "just now";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return $"{(int)elapsed.TotalMinutes} min ago";
        }

        if (elapsed < TimeSpan.FromDays(1))
        {
            return $"{(int)elapsed.TotalHours} h ago";
        }

        var days = (int)elapsed.TotalDays;
        return days == 1 ? "1 day ago" : $"{days} days ago";
    }

    /// <summary>Whole days between two moments (0 when less than a day).</summary>
    public static int DaysBetween(DateTimeOffset then, DateTimeOffset now) => Math.Max(0, (int)(now - then).TotalDays);
}
