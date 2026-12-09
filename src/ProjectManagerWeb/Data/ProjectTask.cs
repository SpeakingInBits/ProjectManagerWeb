using System.ComponentModel.DataAnnotations;

namespace ProjectManagerWeb.Data;

public enum TaskPriority
{
    Low,
    Normal,
    High,
}

/// <summary>
/// A to-do item that belongs to a project, optionally with a due date.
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

    public bool IsCompleted => CompletedAt is not null;
}
