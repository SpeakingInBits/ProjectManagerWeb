using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>
/// GitHub sync against the fake GitHub API and a real (temporary) SQL Server database.
/// </summary>
[Trait("Category", "Integration")]
public class GitHubSyncTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private GitHubSyncService Sync => factory.Services.GetRequiredService<GitHubSyncService>();

    private Task<int> AddLinkedProjectAsync(string repo, string? owner = null) => factory.WithDbAsync(async db =>
    {
        var project = new Project { Name = repo, AreaId = 1, GitHubOwner = owner ?? FakeGitHub.InstallationOwner, GitHubRepo = repo };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    });

    private Task<RepoSnapshot?> LoadSnapshotAsync(int projectId) => factory.WithDbAsync(db =>
        db.RepoSnapshots.Include(s => s.Items).AsNoTracking().FirstOrDefaultAsync(s => s.ProjectId == projectId));

    private static RepoData Data(int openIssues, params string[] issueTitles) => new(
        openIssues, 0, "main", null, false,
        issueTitles.Select((title, i) => new RepoItemData(
            RepoItemKind.Issue, i + 1, title, $"https://github.com/x/y/issues/{i + 1}", "someone",
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, false, false)).ToList());

    [Fact]
    public async Task Sync_stores_counts_and_items_from_GitHub()
    {
        factory.GitHub.Repos["SpeakingInBits/SyncedRepo"] = FakeGitHub.Repo(openIssues: 4, openPullRequests: 2,
            FakeGitHub.Issue(7, "Crash on save"),
            FakeGitHub.PullRequest(12, "Move to net11.0", reviewerId: AppFactory.AllowedUserId),
            FakeGitHub.PullRequest(13, "Bump xunit", author: "dependabot"));
        var projectId = await AddLinkedProjectAsync("SyncedRepo");

        var saved = await Sync.SyncNowAsync([projectId]);

        Assert.Equal(1, saved);
        var snapshot = await LoadSnapshotAsync(projectId);
        Assert.NotNull(snapshot);
        Assert.Null(snapshot.LastError);
        Assert.NotNull(snapshot.SyncedAt);
        Assert.Equal(4, snapshot.OpenIssueCount);
        Assert.Equal(2, snapshot.OpenPullRequestCount);
        Assert.Equal(3, snapshot.Items.Count);
        Assert.True(snapshot.Items.Single(i => i.Number == 12).ReviewRequestedFromOwner);
        Assert.True(snapshot.Items.Single(i => i.Number == 13).IsDependabot);
    }

    [Fact]
    public async Task Older_fetch_finishing_last_does_not_overwrite_newer_data()
    {
        // The out-of-order case: fetch A starts, fetch B starts later and saves first,
        // then A's slower save arrives. B's data must survive.
        var projectId = await AddLinkedProjectAsync("RacedRepo");
        var fetchA = DateTimeOffset.UtcNow.AddMinutes(-2);
        var fetchB = DateTimeOffset.UtcNow.AddMinutes(-1);

        Assert.True(await Sync.SaveSnapshotAsync(projectId, Data(5, "newer issue"), fetchB));
        Assert.False(await Sync.SaveSnapshotAsync(projectId, Data(9, "older issue"), fetchA));

        var snapshot = await LoadSnapshotAsync(projectId);
        Assert.Equal(5, snapshot!.OpenIssueCount);
        Assert.Equal(fetchB, snapshot.SyncedAt);
        Assert.Equal("newer issue", Assert.Single(snapshot.Items).Title);
    }

    [Fact]
    public async Task Concurrent_saves_keep_the_newest_data()
    {
        var projectId = await AddLinkedProjectAsync("BusyRepo");
        var start = DateTimeOffset.UtcNow.AddHours(-1);

        // Ten saves with different fetch times, all at once and in shuffled order.
        var saves = Enumerable.Range(1, 10)
            .OrderBy(_ => Random.Shared.Next())
            .Select(n => Task.Run(() => Sync.SaveSnapshotAsync(projectId, Data(n, $"issue from fetch {n}"), start.AddMinutes(n))))
            .ToList();
        await Task.WhenAll(saves);

        var snapshot = await LoadSnapshotAsync(projectId);
        Assert.Equal(10, snapshot!.OpenIssueCount);
        Assert.Equal(start.AddMinutes(10), snapshot.SyncedAt);
        Assert.Equal("issue from fetch 10", Assert.Single(snapshot.Items).Title);
    }

    [Fact]
    public async Task Failed_refresh_keeps_the_last_good_data()
    {
        var projectId = await AddLinkedProjectAsync("FlakyRepo");
        var fetched = DateTimeOffset.UtcNow.AddMinutes(-30);
        await Sync.SaveSnapshotAsync(projectId, Data(3, "still here"), fetched);

        await Sync.SaveErrorAsync(projectId, "GitHub returned 502 for /graphql.", DateTimeOffset.UtcNow);

        var snapshot = await LoadSnapshotAsync(projectId);
        Assert.Equal("GitHub returned 502 for /graphql.", snapshot!.LastError);
        Assert.Equal(3, snapshot.OpenIssueCount);
        Assert.Equal(fetched, snapshot.SyncedAt);
        Assert.Single(snapshot.Items);

        // The next successful save clears the error.
        await Sync.SaveSnapshotAsync(projectId, Data(2, "fixed"), DateTimeOffset.UtcNow);
        Assert.Null((await LoadSnapshotAsync(projectId))!.LastError);
    }

    [Fact]
    public async Task Repo_the_app_cannot_see_records_an_error()
    {
        var projectId = await AddLinkedProjectAsync("NotInstalledRepo"); // not in the fake's repos

        await Sync.SyncNowAsync([projectId]);

        var snapshot = await LoadSnapshotAsync(projectId);
        Assert.Null(snapshot!.SyncedAt);
        Assert.Contains("can't see this repo", snapshot.LastError);
    }

    [Fact]
    public async Task Owner_without_the_app_installed_records_an_error()
    {
        var projectId = await AddLinkedProjectAsync("Anything", owner: "someone-else");

        await Sync.SyncNowAsync([projectId]);

        var snapshot = await LoadSnapshotAsync(projectId);
        Assert.Contains("isn't installed on someone-else", snapshot!.LastError);
    }

    [Fact]
    public async Task Installation_token_is_reused_across_syncs()
    {
        factory.GitHub.Repos["SpeakingInBits/TokenRepo"] = FakeGitHub.Repo(0, 0);
        var projectId = await AddLinkedProjectAsync("TokenRepo");

        await Sync.SyncNowAsync([projectId]);
        await Sync.SyncNowAsync([projectId]);

        Assert.Equal(1, factory.GitHub.Count("POST /app/installations/1/access_tokens"));
    }

    [Fact]
    public async Task Fresh_data_is_not_refetched()
    {
        factory.GitHub.Repos["SpeakingInBits/FreshRepo"] = FakeGitHub.Repo(1, 0);
        var projectId = await AddLinkedProjectAsync("FreshRepo");

        Assert.Equal(1, await Sync.SyncStaleAsync([projectId]));
        Assert.Equal(0, await Sync.SyncStaleAsync([projectId]));
    }

    [Fact]
    public async Task Pages_show_synced_pull_requests()
    {
        factory.GitHub.Repos["SpeakingInBits/ShownRepo"] = FakeGitHub.Repo(openIssues: 1, openPullRequests: 1,
            FakeGitHub.Issue(3, "Docs typo"),
            FakeGitHub.PullRequest(21, "Please review this one", reviewerId: AppFactory.AllowedUserId));
        var projectId = await AddLinkedProjectAsync("ShownRepo");
        await Sync.SyncNowAsync([projectId]);
        var client = factory.CreateClientAs(AppFactory.AllowedUserId);

        var dashboard = await client.GetStringAsync("/");
        Assert.Contains("Waiting on your review", dashboard);
        Assert.Contains("Please review this one", dashboard);

        var details = await client.GetStringAsync($"/projects/{projectId}");
        Assert.Contains("Please review this one", details);
        Assert.Contains("Review requested", details);
        Assert.Contains("Docs typo", details);
        Assert.Contains("1 open issue", details);
    }

    [Fact]
    public async Task Installations_report_granted_permissions_and_repos()
    {
        factory.GitHub.Repos["SpeakingInBits/ListedRepo"] = FakeGitHub.Repo(0, 0);
        var gitHub = factory.Services.GetRequiredService<GitHubAppClient>();

        var installation = Assert.Single(await gitHub.GetInstallationsAsync(refresh: true));
        var repos = await gitHub.GetInstallationRepositoriesAsync(installation.Id);

        Assert.Equal(FakeGitHub.InstallationOwner, installation.AccountLogin);
        Assert.Empty(installation.MissingSyncPermissions);
        Assert.Contains("/settings/installations/", installation.SettingsUrl);
        Assert.Contains(repos, r => r.Owner == "SpeakingInBits" && r.Name == "ListedRepo" && r.Description == "Description of ListedRepo");
    }

    [Fact]
    public void Installation_without_sync_permissions_names_what_is_missing()
    {
        var installation = new GitHubInstallation(5, "SpeakingInBits", "Organization", "selected",
            new Dictionary<string, string> { ["metadata"] = "read", ["issues"] = "read" }, null);

        Assert.Equal(["Pull requests"], installation.MissingSyncPermissions);
    }
}
