using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.GitHub;

/// <summary>Repos that webhooks say have changed, waiting to be refreshed.</summary>
public class WebhookRefreshQueue
{
    // Only signed deliveries get here, so the bound is a safety net, not a defence.
    private readonly Channel<GitHubRepoReference> _channel = Channel.CreateBounded<GitHubRepoReference>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public void Enqueue(GitHubRepoReference repo) => _channel.Writer.TryWrite(repo);

    public ChannelReader<GitHubRepoReference> Reader => _channel.Reader;
}

/// <summary>
/// Refreshes the projects linked to repos in the <see cref="WebhookRefreshQueue"/>. It waits
/// GitHub:WebhookDelaySeconds after the first delivery and takes everything queued by then,
/// so one push (push, check suites, check runs, statuses) is fetched once, not ten times.
/// </summary>
public class WebhookRefreshWorker(
    WebhookRefreshQueue queue,
    GitHubSyncService sync,
    IDbContextFactory<AppDbContext> dbFactory,
    IOptions<GitHubAppOptions> options,
    ILogger<WebhookRefreshWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(options.Value.WebhookDelaySeconds);

        while (await queue.Reader.WaitToReadAsync(stoppingToken))
        {
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, stoppingToken);
            }

            var repos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (queue.Reader.TryRead(out var repo))
            {
                repos.Add(repo.ToString());
            }

            try
            {
                await RefreshAsync(repos, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Sync records GitHub problems on each project; this is for anything unexpected.
                // Refresh-on-view still catches the change later.
                logger.LogError(ex, "Webhook refresh of {Repos} failed.", string.Join(", ", repos));
            }
        }
    }

    private async Task RefreshAsync(IReadOnlyCollection<string> repos, CancellationToken cancellationToken)
    {
        List<int> projectIds;
        await using (var db = await dbFactory.CreateDbContextAsync(cancellationToken))
        {
            var linked = await db.Projects
                .Where(p => p.GitHubOwner != null && p.GitHubRepo != null)
                .Select(p => new { p.Id, p.GitHubOwner, p.GitHubRepo })
                .ToListAsync(cancellationToken);
            projectIds = linked
                .Where(p => repos.Contains($"{p.GitHubOwner}/{p.GitHubRepo}"))
                .Select(p => p.Id)
                .ToList();
        }

        if (projectIds.Count == 0)
        {
            // A repo the app is installed on but no project tracks.
            logger.LogDebug("No projects are linked to {Repos}.", string.Join(", ", repos));
            return;
        }

        var saved = await sync.RefreshAsync(projectIds, cancellationToken);
        logger.LogInformation("Webhooks refreshed {Saved} of {Count} project(s) for {Repos}.", saved, projectIds.Count, string.Join(", ", repos));
    }
}
