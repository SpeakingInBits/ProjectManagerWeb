using Microsoft.EntityFrameworkCore;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Services;

/// <summary>Creates campaigns, completes upgrade tasks when scans show the target, and deletes campaigns.</summary>
public class CampaignService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider timeProvider)
{
    /// <summary>
    /// Saves the campaign and adds a task to each chosen project. For upgrade campaigns,
    /// tasks for projects already on the target are completed straight away.
    /// </summary>
    public async Task<int> CreateAsync(Campaign campaign, string taskTitle, TaskPriority priority, IReadOnlyCollection<int> projectIds, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        db.Campaigns.Add(campaign);
        foreach (var projectId in projectIds.Distinct())
        {
            campaign.Tasks.Add(new ProjectTask
            {
                ProjectId = projectId,
                Title = taskTitle.Trim(),
                Priority = priority,
                DueDate = campaign.DueDate,
            });
        }

        await db.SaveChangesAsync(cancellationToken);

        if (campaign.Kind == CampaignKind.UpgradeTargetFramework)
        {
            foreach (var projectId in projectIds.Distinct())
            {
                await CompleteUpgradeTasksAsync(projectId, cancellationToken);
            }
        }

        return campaign.Id;
    }

    /// <summary>
    /// Completes this project's open upgrade-campaign tasks whose target its latest code
    /// scan has reached, noting the commit that showed it. Called after every scan.
    /// Returns how many tasks were completed.
    /// </summary>
    public async Task<int> CompleteUpgradeTasksAsync(int projectId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var scan = await db.RepoSnapshots
            .Where(s => s.ProjectId == projectId && s.ScannedCommit != null)
            .Select(s => new { s.TargetFrameworks, s.ScannedCommit })
            .FirstOrDefaultAsync(cancellationToken);
        if (scan is null)
        {
            return 0;
        }

        var frameworks = scan.TargetFrameworks?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var openTasks = await db.Tasks
            .Include(t => t.Campaign)
            .Where(t => t.ProjectId == projectId
                && t.CompletedAt == null
                && t.Campaign != null
                && t.Campaign.Kind == CampaignKind.UpgradeTargetFramework)
            .ToListAsync(cancellationToken);

        var commit = scan.ScannedCommit!;
        var shortCommit = commit[..Math.Min(7, commit.Length)];
        var completed = 0;
        foreach (var task in openTasks.Where(t => FrameworkSupport.MeetsTarget(frameworks, t.Campaign!.TargetFramework ?? "")))
        {
            var note = $"Completed automatically: the code scan at commit {shortCommit} found {string.Join(", ", frameworks)}.";
            task.CompletedAt = timeProvider.GetUtcNow();
            task.Notes = Truncate(string.IsNullOrWhiteSpace(task.Notes) ? note : $"{task.Notes}\n{note}", 4000);
            completed++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return completed;
    }

    /// <summary>Deletes the campaign and its open tasks; completed tasks stay as history.</summary>
    public async Task DeleteAsync(int campaignId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        // With connection retries on, a transaction must run inside the execution strategy.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            await db.Tasks.Where(t => t.ParentTask != null && t.ParentTask.CampaignId == campaignId && t.ParentTask.CompletedAt == null)
                .ExecuteDeleteAsync(cancellationToken);
            await db.Tasks.Where(t => t.CampaignId == campaignId && t.CompletedAt == null).ExecuteDeleteAsync(cancellationToken);
            await db.Campaigns.Where(c => c.Id == campaignId).ExecuteDeleteAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        });
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
