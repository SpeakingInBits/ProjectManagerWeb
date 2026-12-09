using System.ComponentModel.DataAnnotations;

namespace ProjectManagerWeb.Data;

public enum CampaignKind
{
    /// <summary>Any piece of work across projects; tasks are completed by hand.</summary>
    General,

    /// <summary>Move projects to a target framework; tasks complete when a scan shows it.</summary>
    UpgradeTargetFramework,
}

/// <summary>
/// One piece of work spread across many projects, such as ".NET 11 upgrade": a task in
/// each project, a shared due date, and progress across all of them.
/// </summary>
public class Campaign
{
    public int Id { get; set; }

    [Required, StringLength(200)]
    public string Name { get; set; } = "";

    [StringLength(2000)]
    public string? Description { get; set; }

    public CampaignKind Kind { get; set; }

    /// <summary>For upgrade campaigns: the framework to reach, e.g. "net11.0".</summary>
    [StringLength(50)]
    public string? TargetFramework { get; set; }

    public DateOnly? DueDate { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public List<ProjectTask> Tasks { get; set; } = [];
}
