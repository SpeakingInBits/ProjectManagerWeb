using Microsoft.Extensions.Options;

namespace ProjectManagerWeb.Services;

public class AppOptions
{
    public const string SectionName = "App";

    /// <summary>
    /// Time zone used to decide what "today" is for due dates, e.g. "America/Los_Angeles".
    /// Empty means the server's local time zone (UTC on Azure App Service).
    /// </summary>
    public string? TimeZone { get; set; }
}

/// <summary>
/// Answers "what is today's date?" in the owner's time zone rather than the server's.
/// </summary>
public class AppClock(TimeProvider timeProvider, IOptions<AppOptions> options)
{
    private readonly TimeZoneInfo _timeZone = string.IsNullOrWhiteSpace(options.Value.TimeZone)
        ? TimeZoneInfo.Local
        : TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), _timeZone).DateTime);

    public DateTimeOffset ToLocal(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, _timeZone);
}
