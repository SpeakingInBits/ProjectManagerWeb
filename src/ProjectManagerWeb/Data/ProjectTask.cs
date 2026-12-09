using System.ComponentModel.DataAnnotations;

namespace ProjectManagerWeb.Data;

public enum TaskPriority
{
    Low,
    Normal,
    High,
}

public enum RepeatUnit
{
    Day,
    Week,
    Month,
    Year,
}

public enum RepeatFrom
{
    /// <summary>A fixed schedule: the next date counts from the previous due date.</summary>
    DueDate,

    /// <summary>Movable: the next date counts from the day the task was completed.</summary>
    Completion,
}

/// <summary>
/// A to-do item that belongs to a project, optionally with a due date. A repeating task
/// stays as history when completed, and a new task is added for the next occurrence.
/// </summary>
public class ProjectTask
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    /// <summary>The campaign this task is part of, if any.</summary>
    public int? CampaignId { get; set; }
    public Campaign? Campaign { get; set; }

    [Required, StringLength(300)]
    public string Title { get; set; } = "";

    [StringLength(4000)]
    public string? Notes { get; set; }

    public TaskPriority Priority { get; set; } = TaskPriority.Normal;

    public DateOnly? DueDate { get; set; }

    /// <summary>When the task was completed; null while the task is open.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>How the task repeats; null when it doesn't.</summary>
    public RepeatUnit? RepeatUnit { get; set; }

    /// <summary>Repeat every this many units (1 or more).</summary>
    public int RepeatEvery { get; set; } = 1;

    public RepeatFrom RepeatFrom { get; set; } = RepeatFrom.DueDate;

    /// <summary>
    /// For monthly and yearly repeats, the day of the month the series falls on, so a
    /// series on the 31st that hits Feb 28 goes back to Mar 31.
    /// </summary>
    public int? RepeatAnchorDay { get; set; }

    /// <summary>
    /// The occurrence this task was added after, when a repeating task was completed.
    /// Marking that one not done again removes this one while it's still open.
    /// </summary>
    public int? PreviousTaskId { get; set; }

    /// <summary>
    /// For a prep step, the task it gets ready for (e.g. "Order the filter" for "Change
    /// the furnace filter"). Prep steps are due <see cref="PrepDaysBefore"/> days before
    /// that task, close when it's completed, and come back with each repeat. One level only.
    /// </summary>
    public int? ParentTaskId { get; set; }
    public ProjectTask? ParentTask { get; set; }

    /// <summary>For a prep step: how many days before its task it's due.</summary>
    [Range(0, MaxPrepDaysBefore)]
    public int PrepDaysBefore { get; set; }

    public const int MaxPrepDaysBefore = 365;

    public List<ProjectTask> PrepSteps { get; set; } = [];

    public bool IsCompleted => CompletedAt is not null;

    public bool Repeats => RepeatUnit is not null;

    public bool IsPrepStep => ParentTaskId is not null;

    /// <summary>A prep step's due date: its task's, moved earlier; none if the task has none.</summary>
    public static DateOnly? PrepDueDate(DateOnly? taskDueDate, int daysBefore) => taskDueDate?.AddDays(-daysBefore);
}
