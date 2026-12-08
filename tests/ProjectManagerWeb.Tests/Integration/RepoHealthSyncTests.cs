using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>Repo health through a full sync against the fake GitHub API.</summary>
[Trait("Category", "Integration")]
public class RepoHealthSyncTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private GitHubSyncService Sync => factory.Services.GetRequiredService<GitHubSyncService>();

    private static string Alerts(string repo, string kind, string query = "state=open&per_page=100") =>
        $"/repos/SpeakingInBits/{repo}/{kind}/alerts?{query}";

    private async Task<RepoSnapshot> SyncRepoAsync(string repo)
    {
        var projectId = await factory.WithDbAsync(async db =>
        {
            var project = new Project { Name = repo, AreaId = 1, GitHubOwner = FakeGitHub.InstallationOwner, GitHubRepo = repo };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });

        await Sync.SyncNowAsync([projectId]);

        return await factory.WithDbAsync(db => db.RepoSnapshots.AsNoTracking().SingleAsync(s => s.ProjectId == projectId));
    }

    [Fact]
    public async Task Sync_stores_branch_rules_alerts_and_ci()
    {
        const string repo = "HealthyIsh";
        factory.GitHub.Repos[$"SpeakingInBits/{repo}"] = FakeGitHub.Repo(0, 0, "FAILURE", hasWorkflows: true);
        factory.GitHub.Rest[$"/repos/SpeakingInBits/{repo}/rules/branches/main"] = new(HttpStatusCode.OK,
            new JsonArray(new JsonObject { ["type"] = "pull_request" }, new JsonObject { ["type"] = "non_fast_forward" }));
        factory.GitHub.Rest[Alerts(repo, "dependabot")] = new(HttpStatusCode.OK, FakeGitHub.DependabotAlerts("critical", "low"));
        factory.GitHub.Rest[Alerts(repo, "secret-scanning")] = new(HttpStatusCode.OK, new JsonArray(new JsonObject { ["state"] = "open" }));
        factory.GitHub.Rest[Alerts(repo, "code-scanning")] = new(HttpStatusCode.OK, new JsonArray());

        var snapshot = await SyncRepoAsync(repo);

        Assert.Null(snapshot.LastError);
        Assert.Equal(["non_fast_forward", "pull_request"], snapshot.BranchRuleList);
        Assert.Equal(2, snapshot.DependabotAlerts);
        Assert.Equal(1, snapshot.DependabotSevereAlerts);
        Assert.Equal(1, snapshot.SecretScanningAlerts);
        Assert.Equal(0, snapshot.CodeScanningAlerts);
        Assert.Equal("FAILURE", snapshot.CiState);
        Assert.True(snapshot.HasWorkflows);
        Assert.Empty(snapshot.HealthNoteList);
    }

    [Fact]
    public async Task Features_that_are_off_or_forbidden_become_notes_not_zeros()
    {
        const string repo = "Unconfigured";
        factory.GitHub.Repos[$"SpeakingInBits/{repo}"] = FakeGitHub.Repo(1, 0, ciState: null, hasWorkflows: false);
        factory.GitHub.Rest[$"/repos/SpeakingInBits/{repo}/rules/branches/main"] = new(HttpStatusCode.OK, new JsonArray());
        factory.GitHub.Rest[Alerts(repo, "dependabot")] = new(HttpStatusCode.Forbidden,
            new JsonObject { ["message"] = "Dependabot alerts are disabled for this repository." });
        // Secret scanning: unlisted, so the fake answers 404 like GitHub does when it's off.
        factory.GitHub.Rest[Alerts(repo, "code-scanning")] = new(HttpStatusCode.Forbidden,
            new JsonObject { ["message"] = "Resource not accessible by integration" });

        var snapshot = await SyncRepoAsync(repo);

        Assert.Null(snapshot.LastError);
        Assert.Equal(1, snapshot.OpenIssueCount); // the rest of the sync still worked
        Assert.Equal([], snapshot.BranchRuleList);
        Assert.Null(snapshot.DependabotAlerts);
        Assert.Null(snapshot.SecretScanningAlerts);
        Assert.Null(snapshot.CodeScanningAlerts);
        Assert.Equal("NONE", snapshot.CiState);
        Assert.False(snapshot.HasWorkflows);

        var notes = snapshot.HealthNoteList;
        Assert.Contains("Dependabot alerts aren't enabled.", notes);
        Assert.Contains("Secret scanning isn't enabled.", notes);
        Assert.Contains(notes, n => n.StartsWith("Code scanning alerts couldn't be read") && n.Contains("missing the permission"));
    }

    [Fact]
    public async Task Alerts_are_counted_across_pages()
    {
        const string repo = "ManyAlerts";
        factory.GitHub.Repos[$"SpeakingInBits/{repo}"] = FakeGitHub.Repo(0, 0);
        var page2 = Alerts(repo, "dependabot", "state=open&per_page=100&page=2");
        factory.GitHub.Rest[Alerts(repo, "dependabot")] = new(HttpStatusCode.OK,
            FakeGitHub.DependabotAlerts(Enumerable.Repeat("high", 100).ToArray()), NextPage: page2);
        factory.GitHub.Rest[page2] = new(HttpStatusCode.OK, FakeGitHub.DependabotAlerts(Enumerable.Repeat("low", 50).ToArray()));

        var snapshot = await SyncRepoAsync(repo);

        Assert.Equal(150, snapshot.DependabotAlerts);
        Assert.Equal(100, snapshot.DependabotSevereAlerts);
    }

    [Fact]
    public async Task Dashboard_and_project_page_show_repo_health()
    {
        const string repo = "NeedsWork";
        factory.GitHub.Repos[$"SpeakingInBits/{repo}"] = FakeGitHub.Repo(0, 0, "FAILURE", hasWorkflows: true);
        factory.GitHub.Rest[$"/repos/SpeakingInBits/{repo}/rules/branches/main"] = new(HttpStatusCode.OK, new JsonArray());
        factory.GitHub.Rest[Alerts(repo, "dependabot")] = new(HttpStatusCode.OK, FakeGitHub.DependabotAlerts("high"));
        var snapshot = await SyncRepoAsync(repo);
        var client = factory.CreateClientAs(AppFactory.AllowedUserId);

        var dashboard = await client.GetStringAsync("/");
        Assert.Contains("Repo health", dashboard);
        Assert.Contains("CI failing on main", dashboard);
        Assert.Contains("No ruleset protects main", dashboard);
        Assert.Contains("1 open security alert", dashboard);

        var details = await client.GetStringAsync($"/projects/{snapshot.ProjectId}");
        Assert.Contains("Repo health", details);
        Assert.Contains("1 Dependabot (1 critical/high)", details);
        Assert.Contains("Secret scanning isn&#x27;t enabled.", details);
    }

    [Fact]
    public async Task Unreadable_health_is_listed_as_unknown_not_healthy()
    {
        // A snapshot saved before health existed, or with every check unreadable.
        var projectId = await factory.WithDbAsync(async db =>
        {
            var project = new Project { Name = "NoHealthYet", AreaId = 1, GitHubOwner = FakeGitHub.InstallationOwner, GitHubRepo = "NoHealthYet" };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });
        await Sync.SaveSnapshotAsync(projectId, new RepoData(0, 0, "main", null, false, []), DateTimeOffset.UtcNow);

        var dashboard = await factory.CreateClientAs(AppFactory.AllowedUserId).GetStringAsync("/");

        Assert.Contains($"href=\"projects/{projectId}\">NoHealthYet</a>", dashboard);
        Assert.Contains("CI status unknown", dashboard);
        Assert.DoesNotContain("Every check passed", dashboard);
    }
}
