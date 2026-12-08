using System.ComponentModel.DataAnnotations;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Components.Pages.Projects;

/// <summary>
/// What the add/edit project page edits. The GitHub repo is one box that accepts
/// "owner/repo" or a pasted GitHub URL.
/// </summary>
public class ProjectForm : IValidatableObject
{
    [Required, StringLength(200)]
    public string Name { get; set; } = "";

    [Range(1, int.MaxValue, ErrorMessage = "Choose an area.")]
    public int AreaId { get; set; }

    public ProjectStatus Status { get; set; } = ProjectStatus.Active;

    [StringLength(4000)]
    public string? Description { get; set; }

    [Display(Name = "GitHub repository")]
    public string? GitHubRepository { get; set; }

    /// <summary>Null: use what the code scan detects.</summary>
    public SecretsStorage? SecretsStorageOverride { get; set; }

    [StringLength(300)]
    public string? SecretsNotes { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(GitHubRepository) && !GitHubRepoReference.TryParse(GitHubRepository, out _))
        {
            yield return new ValidationResult(
                "Enter the repository as owner/name, for example SpeakingInBits/ProjectManagerWeb, or paste its GitHub URL.",
                [nameof(GitHubRepository)]);
        }
    }

    public static ProjectForm From(Project project) => new()
    {
        Name = project.Name,
        AreaId = project.AreaId,
        Status = project.Status,
        Description = project.Description,
        GitHubRepository = project.HasGitHubRepo ? $"{project.GitHubOwner}/{project.GitHubRepo}" : null,
        SecretsStorageOverride = project.SecretsStorageOverride,
        SecretsNotes = project.SecretsNotes,
    };

    public void ApplyTo(Project project)
    {
        project.Name = Name.Trim();
        project.AreaId = AreaId;
        project.Status = Status;
        project.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        project.SecretsStorageOverride = SecretsStorageOverride;
        project.SecretsNotes = string.IsNullOrWhiteSpace(SecretsNotes) ? null : SecretsNotes.Trim();

        if (GitHubRepoReference.TryParse(GitHubRepository, out var repo))
        {
            project.GitHubOwner = repo.Owner;
            project.GitHubRepo = repo.Name;
        }
        else
        {
            project.GitHubOwner = null;
            project.GitHubRepo = null;
        }
    }
}
