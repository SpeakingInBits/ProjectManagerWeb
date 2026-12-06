using System.ComponentModel.DataAnnotations;

namespace ProjectManagerWeb.Data;

public enum ProjectStatus
{
    Active,
    OnHold,
    Completed,
    Archived,
}

/// <summary>
/// Something being worked on: a software repo, a car, a house project.
/// A project may optionally be linked to a GitHub repository.
/// </summary>
public class Project
{
    public int Id { get; set; }

    public int AreaId { get; set; }
    public Area? Area { get; set; }

    [Required, StringLength(200)]
    public string Name { get; set; } = "";

    [StringLength(4000)]
    public string? Description { get; set; }

    public ProjectStatus Status { get; set; } = ProjectStatus.Active;

    /// <summary>GitHub user or organization that owns the linked repo.</summary>
    [StringLength(39)]
    public string? GitHubOwner { get; set; }

    /// <summary>Name of the linked GitHub repo.</summary>
    [StringLength(100)]
    public string? GitHubRepo { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public List<ProjectTask> Tasks { get; set; } = [];

    /// <summary>Cached GitHub data for the linked repo, if it has been fetched.</summary>
    public RepoSnapshot? RepoSnapshot { get; set; }

    public bool HasGitHubRepo => !string.IsNullOrEmpty(GitHubOwner) && !string.IsNullOrEmpty(GitHubRepo);

    public string? GitHubUrl => HasGitHubRepo ? $"https://github.com/{GitHubOwner}/{GitHubRepo}" : null;
}
