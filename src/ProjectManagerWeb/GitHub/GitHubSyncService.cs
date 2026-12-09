using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProjectManagerWeb.Auth;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;
using ProjectManagerWeb.Services;

namespace ProjectManagerWeb.GitHub;

/// <summary>
/// Copies open issues and pull requests from GitHub into the database. Pages show the
/// stored copy right away and ask for a refresh when it is older than
/// GitHub:RefreshAfterMinutes.
/// </summary>
public class GitHubSyncService(
    GitHubAppClient gitHub,
    RepoHealthReader healthReader,
    RepoScanner scanner,
    CampaignService campaigns,
    IDbContextFactory<AppDbContext> dbFactory,
    IOptionsMonitor<GitHubAuthOptions> authOptions,
    IOptions<GitHubAppOptions> appOptions,
    TimeProvider timeProvider,
    ILogger<GitHubSyncService> logger)
{
    /// <summary>After a failed attempt, wait this long before retrying automatically.</summary>
    private static readonly TimeSpan RetryFailedAfter = TimeSpan.FromMinutes(2);

    // One sync at a time per app instance, so overlapping page loads don't fetch twice.
    // Correctness doesn't depend on this: SaveSnapshotAsync refuses older data anyway.
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public bool IsConfigured => gitHub.IsConfigured;

    public TimeSpan RefreshAfter => TimeSpan.FromMinutes(appOptions.Value.RefreshAfterMinutes);

    /// <summary>Refreshes the given linked projects (all linked projects when null) whose data is stale.</summary>
    public async Task<int> SyncStaleAsync(IReadOnlyCollection<int>? projectIds = null, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            return 0;
        }

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            // Checked inside the lock: a sync that just finished may have refreshed them.
            var stale = await FindStaleAsync(projectIds, cancellationToken);
            return await SyncCoreAsync(stale, forceScan: false, cancellationToken);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    /// <summary>
    /// Refreshes the given projects (all linked projects when null) now, however recent
    /// their data is, and rescans their code even if the commit hasn't changed.
    /// </summary>
    public Task<int> SyncNowAsync(IReadOnlyCollection<int>? projectIds, CancellationToken cancellationToken = default) =>
        SyncLinkedAsync(projectIds, forceScan: true, cancellationToken);

    /// <summary>
    /// Refreshes the given projects now, however recent their data is, scanning their code
    /// only if the default branch has a new commit. Used when a webhook says a repo changed.
    /// </summary>
    public Task<int> RefreshAsync(IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default) =>
        SyncLinkedAsync(projectIds, forceScan: false, cancellationToken);

    private async Task<int> SyncLinkedAsync(IReadOnlyCollection<int>? projectIds, bool forceScan, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return 0;
        }

        await _syncLock.WaitAsync(cancellationToken);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
            var query = db.Projects.Where(p => p.GitHubOwner != null && p.GitHubRepo != null);
            if (projectIds is not null)
            {
                query = query.Where(p => projectIds.Contains(p.Id));
            }

            var projects = await query
                .Select(p => new LinkedProject(p.Id, p.GitHubOwner!, p.GitHubRepo!))
                .ToListAsync(cancellationToken);
            return await SyncCoreAsync(projects, forceScan, cancellationToken);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    private async Task<List<LinkedProject>> FindStaleAsync(IReadOnlyCollection<int>? projectIds, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var staleBefore = now - RefreshAfter;
        var retryBefore = now - RetryFailedAfter;

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Projects.Where(p => p.GitHubOwner != null && p.GitHubRepo != null);
        if (projectIds is not null)
        {
            query = query.Where(p => projectIds.Contains(p.Id));
        }

        return await query
            .Where(p => p.RepoSnapshot == null
                || ((p.RepoSnapshot.SyncedAt == null || p.RepoSnapshot.SyncedAt < staleBefore)
                    && (p.RepoSnapshot.LastAttemptAt == null || p.RepoSnapshot.LastAttemptAt < retryBefore)))
            .Select(p => new LinkedProject(p.Id, p.GitHubOwner!, p.GitHubRepo!))
            .ToListAsync(cancellationToken);
    }

    private async Task<int> SyncCoreAsync(IReadOnlyList<LinkedProject> projects, bool forceScan, CancellationToken cancellationToken)
    {
        var saved = 0;
        var ownerIds = authOptions.CurrentValue.AllowedUserIds;

        foreach (var byOwner in projects.GroupBy(p => p.Owner, StringComparer.OrdinalIgnoreCase))
        {
            GitHubInstallation? installation;
            try
            {
                installation = await gitHub.FindInstallationAsync(byOwner.Key, cancellationToken);
            }
            catch (GitHubSyncException ex)
            {
                await SaveErrorsAsync(byOwner, ex.Message, cancellationToken);
                continue;
            }

            if (installation is null)
            {
                await SaveErrorsAsync(byOwner,
                    $"The GitHub App isn't installed on {byOwner.Key}. Install it there (see docs/setup.md).",
                    cancellationToken);
                continue;
            }

            foreach (var batch in byOwner.Chunk(RepoQuery.BatchSize))
            {
                // Taken before the request: this is the age of the data we're about to get.
                var fetchedAt = timeProvider.GetUtcNow();
                var repos = batch.Select(p => new GitHubRepoReference(p.Owner, p.Repo)).ToList();

                IReadOnlyList<RepoResult> results;
                try
                {
                    var (query, variables) = RepoQuery.Build(repos);
                    using var response = await gitHub.GraphQLAsync(installation.Id, query, variables, cancellationToken);
                    results = RepoQuery.Parse(response, repos, ownerIds);
                    results = await AddHealthAsync(installation.Id, results, cancellationToken);
                }
                catch (Exception ex) when (ex is GitHubSyncException or HttpRequestException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    logger.LogWarning(ex, "GitHub sync failed for {Owner}.", byOwner.Key);
                    var message = ex is GitHubSyncException ? ex.Message : "Couldn't read data from GitHub. It will be retried shortly.";
                    await SaveErrorsAsync(batch, message, cancellationToken);
                    continue;
                }

                for (var i = 0; i < batch.Length; i++)
                {
                    if (results[i].Data is { } data)
                    {
                        if (await SaveSnapshotAsync(batch[i].ProjectId, data, fetchedAt, cancellationToken))
                        {
                            saved++;
                        }
                    }
                    else
                    {
                        await SaveErrorAsync(batch[i].ProjectId, results[i].Error!, fetchedAt, cancellationToken);
                    }
                }

                await ScanChangedReposAsync(installation.Id, batch, results, forceScan, cancellationToken);
            }
        }

        return saved;
    }

    /// <summary>
    /// Scans the project files of repos whose default branch has a new head commit since
    /// the last successful scan. Unchanged repos cost nothing; a failed scan is retried
    /// on the next sync.
    /// </summary>
    private async Task ScanChangedReposAsync(long installationId, LinkedProject[] batch, IReadOnlyList<RepoResult> results, bool forceScan, CancellationToken cancellationToken)
    {
        var ids = batch.Select(p => p.ProjectId).ToList();
        Dictionary<int, (string? Commit, int? Version)> scans;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            scans = await db.RepoSnapshots
                .Where(s => ids.Contains(s.ProjectId))
                .ToDictionaryAsync(s => s.ProjectId, s => (s.ScannedCommit, s.ScanVersion), cancellationToken);
        }

        var toScan = Enumerable.Range(0, batch.Length)
            .Where(i => results[i].Data?.HeadCommit is { } head
                && scans.TryGetValue(batch[i].ProjectId, out var scan)
                && (forceScan
                    || scan.Version != RepoScanner.Version
                    || !string.Equals(scan.Commit, head, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        await Parallel.ForEachAsync(toScan,
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (i, ct) =>
            {
                var projectId = batch[i].ProjectId;
                var startedAt = timeProvider.GetUtcNow();
                try
                {
                    var (scan, error) = await scanner.ScanAsync(installationId, results[i].Repo, results[i].Data!.HeadCommit!, ct);
                    if (scan is not null)
                    {
                        if (await SaveScanAsync(projectId, scan, startedAt, ct))
                        {
                            // An upgrade campaign's task is done once the scan shows the target.
                            await campaigns.CompleteUpgradeTasksAsync(projectId, ct);
                        }
                    }
                    else
                    {
                        await SaveScanErrorAsync(projectId, error!, ct);
                    }
                }
                catch (Exception ex) when (ex is GitHubSyncException or HttpRequestException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
                {
                    logger.LogWarning(ex, "Code scan failed for {Repo}.", results[i].Repo);
                    await SaveScanErrorAsync(projectId,
                        ex is GitHubSyncException ? ex.Message : "The code scan failed; it will be retried on the next refresh.", ct);
                }
            });
    }

    /// <summary>Stores a scan unless a scan that started later is already stored.</summary>
    public async Task<bool> SaveScanAsync(int projectId, RepoScanData scan, DateTimeOffset startedAt, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var updated = await db.RepoSnapshots
            .Where(s => s.ProjectId == projectId && (s.ScannedAt == null || s.ScannedAt < startedAt))
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.ScannedCommit, scan.CommitSha)
                .SetProperty(s => s.ScannedAt, startedAt)
                .SetProperty(s => s.ScanVersion, RepoScanner.Version)
                .SetProperty(s => s.TargetFrameworks, Truncate(string.Join(",", scan.TargetFrameworks), 500))
                .SetProperty(s => s.SdkVersion, scan.SdkVersion == null ? null : Truncate(scan.SdkVersion, 50))
                .SetProperty(s => s.ProjectFileCount, scan.ProjectFileCount)
                .SetProperty(s => s.UsesUserSecrets, scan.UsesUserSecrets)
                .SetProperty(s => s.UsesKeyVault, scan.UsesKeyVault)
                .SetProperty(s => s.HasDependabotConfig, scan.HasDependabotConfig)
                .SetProperty(s => s.ScanNotes, scan.Notes.Count == 0 ? null : Truncate(string.Join(NoteSeparator, scan.Notes), 2000)),
                cancellationToken);
        return updated > 0;
    }

    /// <summary>Records why a scan failed, keeping the last good scan's results.</summary>
    private async Task SaveScanErrorAsync(int projectId, string error, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.RepoSnapshots
            .Where(s => s.ProjectId == projectId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.ScanNotes, Truncate(error, 2000)), cancellationToken);
    }

    private const string NoteSeparator = "\n";

    /// <summary>
    /// Adds the REST-only health checks (branch rules, security alerts) to each repo
    /// that was read, a few repos at a time.
    /// </summary>
    private async Task<IReadOnlyList<RepoResult>> AddHealthAsync(long installationId, IReadOnlyList<RepoResult> results, CancellationToken cancellationToken)
    {
        var withHealth = results.ToArray();
        await Parallel.ForEachAsync(
            Enumerable.Range(0, withHealth.Length).Where(i => withHealth[i].Data is not null),
            new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (i, ct) =>
            {
                var result = withHealth[i];
                var data = result.Data!;
                var health = await healthReader.ReadAsync(installationId, result.Repo, data.DefaultBranch, data.Health, ct);
                withHealth[i] = result with { Data = data with { Health = health } };
            });
        return withHealth;
    }

    /// <summary>
    /// Stores fetched data unless the stored data came from a fetch that started later.
    /// The snapshot row is created first (empty) if needed, so every save goes through the
    /// same conditional UPDATE. That UPDATE runs in a transaction, and its row lock also
    /// covers replacing the items: a concurrent save waits for it, then re-checks against
    /// the new SyncedAt. Returns false when the data was older (or the project is gone).
    /// </summary>
    public async Task<bool> SaveSnapshotAsync(int projectId, RepoData data, DateTimeOffset fetchedAt, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (!await EnsureSnapshotRowAsync(db, projectId, cancellationToken))
        {
            return false;
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var updated = await db.RepoSnapshots
                .Where(s => s.ProjectId == projectId && (s.SyncedAt == null || s.SyncedAt < fetchedAt))
                .ExecuteUpdateAsync(set => set
                    .SetProperty(s => s.OpenIssueCount, data.OpenIssueCount)
                    .SetProperty(s => s.OpenPullRequestCount, data.OpenPullRequestCount)
                    .SetProperty(s => s.DefaultBranch, data.DefaultBranch)
                    .SetProperty(s => s.PushedAt, data.PushedAt)
                    .SetProperty(s => s.IsArchived, data.IsArchived)
                    .SetProperty(s => s.BranchRules, data.Health.BranchRules == null ? null : Truncate(string.Join(",", data.Health.BranchRules), 1000))
                    .SetProperty(s => s.DependabotAlerts, data.Health.DependabotAlerts)
                    .SetProperty(s => s.DependabotSevereAlerts, data.Health.DependabotSevereAlerts)
                    .SetProperty(s => s.SecretScanningAlerts, data.Health.SecretScanningAlerts)
                    .SetProperty(s => s.CodeScanningAlerts, data.Health.CodeScanningAlerts)
                    .SetProperty(s => s.CiState, data.Health.CiState)
                    .SetProperty(s => s.HasWorkflows, data.Health.HasWorkflows)
                    .SetProperty(s => s.HealthNotes, data.Health.Notes.Count == 0 ? null : Truncate(string.Join("\n", data.Health.Notes), 2000))
                    .SetProperty(s => s.SyncedAt, fetchedAt)
                    .SetProperty(s => s.LastAttemptAt, timeProvider.GetUtcNow())
                    .SetProperty(s => s.LastError, (string?)null),
                    cancellationToken);

            if (updated == 0)
            {
                // Data from a later fetch is already stored.
                return false;
            }

            await db.RepoItems.Where(i => i.ProjectId == projectId).ExecuteDeleteAsync(cancellationToken);
            db.RepoItems.AddRange(data.Items.Select(item => new RepoItem
            {
                ProjectId = projectId,
                Kind = item.Kind,
                Number = item.Number,
                Title = Truncate(item.Title, 1000),
                Url = Truncate(item.Url, 500),
                Author = item.Author is null ? null : Truncate(item.Author, 100),
                CreatedAt = item.CreatedAt,
                UpdatedAt = item.UpdatedAt,
                IsDraft = item.IsDraft,
                ReviewRequestedFromOwner = item.ReviewRequestedFromOwner,
            }));
            await db.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return true;
        });
    }

    /// <summary>Records a failed fetch without touching the last good data.</summary>
    public async Task SaveErrorAsync(int projectId, string error, DateTimeOffset attemptedAt, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (!await EnsureSnapshotRowAsync(db, projectId, cancellationToken))
        {
            return;
        }

        var message = Truncate(error, 1000);
        await db.RepoSnapshots
            .Where(s => s.ProjectId == projectId)
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.LastAttemptAt, attemptedAt)
                .SetProperty(s => s.LastError, message),
                cancellationToken);
    }

    /// <summary>
    /// Makes sure the project's snapshot row exists (empty until a fetch succeeds).
    /// Returns false if the project no longer exists.
    /// </summary>
    private static async Task<bool> EnsureSnapshotRowAsync(AppDbContext db, int projectId, CancellationToken cancellationToken)
    {
        if (await db.RepoSnapshots.AnyAsync(s => s.ProjectId == projectId, cancellationToken))
        {
            return true;
        }

        db.RepoSnapshots.Add(new RepoSnapshot { ProjectId = projectId });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2627 or 2601 })
        {
            // A concurrent save created it first, which is all we needed.
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 547 })
        {
            // Foreign key conflict: the project was deleted while we were fetching.
            return false;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task SaveErrorsAsync(IEnumerable<LinkedProject> projects, string error, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        foreach (var project in projects)
        {
            await SaveErrorAsync(project.ProjectId, error, now, cancellationToken);
        }
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];

    private sealed record LinkedProject(int ProjectId, string Owner, string Repo);
}
