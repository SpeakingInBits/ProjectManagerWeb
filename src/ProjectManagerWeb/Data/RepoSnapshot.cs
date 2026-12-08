using ProjectManagerWeb.GitHub;

namespace ProjectManagerWeb.Data;

/// <summary>
/// The last GitHub data fetched for a project's linked repo. Kept indefinitely so pages
/// load instantly and still show something if GitHub is slow or down; refreshed when stale.
/// </summary>
public class RepoSnapshot
{
    /// <summary>One snapshot per project.</summary>
    public int ProjectId { get; set; }
    public Project? Project { get; set; }

    public int OpenIssueCount { get; set; }
    public int OpenPullRequestCount { get; set; }
    public string? DefaultBranch { get; set; }
    public DateTimeOffset? PushedAt { get; set; }
    public bool IsArchived { get; set; }

    /// <summary>
    /// When the fetch that produced this data started; null until a fetch succeeds.
    /// A save only replaces data whose fetch started earlier, so a slow, older fetch
    /// can never overwrite newer data.
    /// </summary>
    public DateTimeOffset? SyncedAt { get; set; }

    /// <summary>When a fetch was last attempted, successful or not.</summary>
    public DateTimeOffset? LastAttemptAt { get; set; }

    /// <summary>Why the last attempt failed; null when it succeeded.</summary>
    public string? LastError { get; set; }

    // Repo health. Null means "couldn't tell"; HealthNotes says why.

    /// <summary>Rule types applying to the default branch, comma-separated ("" = none).</summary>
    public string? BranchRules { get; set; }

    public int? DependabotAlerts { get; set; }
    public int? DependabotSevereAlerts { get; set; }
    public int? SecretScanningAlerts { get; set; }
    public int? CodeScanningAlerts { get; set; }

    /// <summary>SUCCESS, FAILURE, ERROR, PENDING, EXPECTED, or NONE (no checks).</summary>
    public string? CiState { get; set; }

    public bool? HasWorkflows { get; set; }

    /// <summary>Why parts of the health check couldn't be read, one per line.</summary>
    public string? HealthNotes { get; set; }

    // Code scan of the default branch, redone only when its head commit changes.

    /// <summary>Commit the scan below was taken at; null until a scan succeeds.</summary>
    public string? ScannedCommit { get; set; }
    public DateTimeOffset? ScannedAt { get; set; }

    /// <summary>Scanner version that produced the scan; older versions are rescanned.</summary>
    public int? ScanVersion { get; set; }

    /// <summary>Target frameworks found in the project files, comma-separated.</summary>
    public string? TargetFrameworks { get; set; }

    /// <summary>SDK version pinned in global.json, if any.</summary>
    public string? SdkVersion { get; set; }

    public int? ProjectFileCount { get; set; }
    public bool? UsesUserSecrets { get; set; }
    public bool? UsesKeyVault { get; set; }
    public bool? HasDependabotConfig { get; set; }

    /// <summary>Scan caveats or the reason the last scan failed, one per line.</summary>
    public string? ScanNotes { get; set; }

    public List<RepoItem> Items { get; set; } = [];

    public IReadOnlyList<string> TargetFrameworkList =>
        TargetFrameworks?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];

    public IReadOnlyList<string> ScanNoteList =>
        ScanNotes?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];

    public IReadOnlyList<string>? BranchRuleList =>
        BranchRules is null ? null : BranchRules.Split(',', StringSplitOptions.RemoveEmptyEntries);

    public IReadOnlyList<string> HealthNoteList =>
        HealthNotes?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? [];
}

/// <summary>An open issue or pull request, as of the snapshot.</summary>
public class RepoItem
{
    public int Id { get; set; }

    public int ProjectId { get; set; }
    public RepoSnapshot? Snapshot { get; set; }

    public RepoItemKind Kind { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Author { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public bool IsDraft { get; set; }

    /// <summary>A review is requested from one of the allowed (owner) GitHub accounts.</summary>
    public bool ReviewRequestedFromOwner { get; set; }

    public bool IsDependabot => RepoQuery.IsDependabot(Author);
}
