using ProjectManagerWeb.Data;

namespace ProjectManagerWeb.Domain;

/// <summary>Where a project's secrets live: from the manual override, else from the code scan.</summary>
public sealed record SecretsInfo(string Label, bool IsDetected, bool IsLocalOnly);

/// <summary>Maintenance facts about a project that combine its settings with its last scan.</summary>
public static class ProjectMaintenance
{
    public static string DisplayName(SecretsStorage storage) => storage switch
    {
        SecretsStorage.None => "No secrets",
        SecretsStorage.UserSecrets => "User-secrets (local only)",
        SecretsStorage.KeyVault => "Azure Key Vault",
        SecretsStorage.GitHubActionsSecrets => "GitHub Actions secrets",
        SecretsStorage.EnvironmentVariables => "Environment variables",
        _ => "Other",
    };

    /// <summary>Null when there is no override and the repo hasn't been scanned.</summary>
    public static SecretsInfo? Secrets(Project project, RepoSnapshot? snapshot)
    {
        if (project.SecretsStorageOverride is { } chosen)
        {
            return new(DisplayName(chosen), IsDetected: false, IsLocalOnly: chosen == SecretsStorage.UserSecrets);
        }

        if (snapshot?.ScannedCommit is null)
        {
            return null;
        }

        return (snapshot.UsesKeyVault, snapshot.UsesUserSecrets) switch
        {
            (true, true) => new("Azure Key Vault (user-secrets for local development)", true, false),
            (true, _) => new("Azure Key Vault", true, false),
            (_, true) => new("User-secrets (local only)", true, true),
            _ => new("None detected", true, false),
        };
    }

    /// <summary>Why an active project looks stale, or null if it doesn't.</summary>
    public static string? StaleReason(Project project, RepoSnapshot? snapshot, DateTimeOffset now, int staleDays)
    {
        if (project.Status != ProjectStatus.Active || snapshot?.SyncedAt is null)
        {
            return null;
        }

        if (snapshot.IsArchived)
        {
            return "Archived on GitHub but active here";
        }

        if (snapshot.PushedAt is { } pushed && now - pushed > TimeSpan.FromDays(staleDays))
        {
            return $"No pushes in {(int)(now - pushed).TotalDays} days";
        }

        return null;
    }
}
