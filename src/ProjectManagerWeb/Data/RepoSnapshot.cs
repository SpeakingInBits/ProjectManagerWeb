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

    public List<RepoItem> Items { get; set; } = [];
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
