using System.ComponentModel.DataAnnotations;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Components.Pages.Campaigns;

/// <summary>What the new-campaign page edits.</summary>
public class CampaignForm : IValidatableObject
{
    [Required, StringLength(200)]
    public string Name { get; set; } = "";

    [StringLength(2000)]
    public string? Description { get; set; }

    public CampaignKind Kind { get; set; } = CampaignKind.UpgradeTargetFramework;

    [StringLength(50)]
    public string? TargetFramework { get; set; }

    public DateOnly? DueDate { get; set; }

    /// <summary>The title of the task added to each project.</summary>
    [Required, StringLength(300)]
    public string TaskTitle { get; set; } = "";

    public TaskPriority Priority { get; set; } = TaskPriority.Normal;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Kind == CampaignKind.UpgradeTargetFramework && !FrameworkSupport.IsUpgradeTarget(TargetFramework))
        {
            yield return new ValidationResult(
                "Enter a .NET target framework like net11.0.",
                [nameof(TargetFramework)]);
        }
    }

    public Campaign ToCampaign() => new()
    {
        Name = Name.Trim(),
        Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
        Kind = Kind,
        TargetFramework = Kind == CampaignKind.UpgradeTargetFramework ? TargetFramework!.Trim().ToLowerInvariant() : null,
        DueDate = DueDate,
    };
}
