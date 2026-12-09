using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;
using ProjectManagerWeb.Services;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>Campaigns end to end: creation, auto-completion through a real sync and scan, deletion, pages.</summary>
[Trait("Category", "Integration")]
public class CampaignIntegrationTests(AppFactory factory) : IClassFixture<AppFactory>
{
    // The fake GitHub keys files by commit, so each repo gets its own commits.
    private static string OldCommit(string repo) => $"{repo.ToLowerInvariant()}-old";
    private static string NewCommit(string repo) => $"{repo.ToLowerInvariant()}-new";

    private CampaignService Campaigns => factory.Services.GetRequiredService<CampaignService>();
    private GitHubSyncService Sync => factory.Services.GetRequiredService<GitHubSyncService>();

    /// <summary>A linked repo whose single project targets the given framework at the given commit.</summary>
    private void RepoAt(string repo, string commit, string targetFramework)
    {
        factory.GitHub.Repos[$"SpeakingInBits/{repo}"] = FakeGitHub.Repo(0, 0, "SUCCESS", hasWorkflows: true, commit);
        factory.GitHub.Rest[$"/repos/SpeakingInBits/{repo}/git/trees/{commit}?recursive=1"] =
            new(HttpStatusCode.OK, FakeTree.Of("src/App/App.csproj"));
        factory.GitHub.Files[$"{commit}:src/App/App.csproj"] =
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{targetFramework}</TargetFramework></PropertyGroup></Project>";
    }

    private Task<int> AddProjectAsync(string name, string? repo = null) => factory.WithDbAsync(async db =>
    {
        var project = new Project
        {
            Name = name,
            AreaId = 1,
            GitHubOwner = repo is null ? null : FakeGitHub.InstallationOwner,
            GitHubRepo = repo,
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    });

    private Task<List<ProjectTask>> TasksAsync(int campaignId) =>
        factory.WithDbAsync(db => db.Tasks.Where(t => t.CampaignId == campaignId).AsNoTracking().ToListAsync());

    private static Campaign Upgrade(string name) => new()
    {
        Name = name,
        Kind = CampaignKind.UpgradeTargetFramework,
        TargetFramework = "net11.0",
        DueDate = new DateOnly(2027, 3, 31),
    };

    [Fact]
    public async Task Upgrade_task_completes_itself_when_a_scan_shows_the_target()
    {
        RepoAt("UpgradeMe", OldCommit("UpgradeMe"), "net8.0");
        var projectId = await AddProjectAsync("UpgradeMe", "UpgradeMe");
        await Sync.SyncNowAsync([projectId]);

        var campaignId = await Campaigns.CreateAsync(Upgrade(".NET 11 upgrade"), "Upgrade to net11.0", TaskPriority.High, [projectId]);

        var task = Assert.Single(await TasksAsync(campaignId));
        Assert.False(task.IsCompleted);
        Assert.Equal("Upgrade to net11.0", task.Title);
        Assert.Equal(new DateOnly(2027, 3, 31), task.DueDate);
        Assert.Equal(TaskPriority.High, task.Priority);

        // The upgrade is pushed: the default branch moves to a commit targeting net11.0.
        RepoAt("UpgradeMe", NewCommit("UpgradeMe"), "net11.0");
        await Sync.SyncNowAsync([projectId]);

        task = Assert.Single(await TasksAsync(campaignId));
        Assert.True(task.IsCompleted);
        Assert.Contains("Completed automatically: the code scan at commit upgrade found net11.0.", task.Notes);
    }

    [Fact]
    public async Task Project_already_on_the_target_is_completed_straight_away()
    {
        RepoAt("AlreadyThere", OldCommit("AlreadyThere"), "net11.0");
        var projectId = await AddProjectAsync("AlreadyThere", "AlreadyThere");
        await Sync.SyncNowAsync([projectId]);

        var campaignId = await Campaigns.CreateAsync(Upgrade("Done already"), "Upgrade to net11.0", TaskPriority.Normal, [projectId]);

        Assert.True(Assert.Single(await TasksAsync(campaignId)).IsCompleted);
    }

    [Fact]
    public async Task General_campaign_tasks_are_never_auto_completed()
    {
        RepoAt("GeneralRepo", OldCommit("GeneralRepo"), "net11.0");
        var projectId = await AddProjectAsync("GeneralRepo", "GeneralRepo");
        await Sync.SyncNowAsync([projectId]);

        var campaignId = await Campaigns.CreateAsync(
            new Campaign { Name = "Move secrets to Key Vault", Kind = CampaignKind.General },
            "Move secrets", TaskPriority.Normal, [projectId]);
        await Sync.SyncNowAsync([projectId]);

        Assert.False(Assert.Single(await TasksAsync(campaignId)).IsCompleted);
    }

    [Fact]
    public async Task Deleting_a_campaign_removes_open_tasks_and_keeps_completed_ones()
    {
        var doneProject = await AddProjectAsync("DoneOne");
        var openProject = await AddProjectAsync("OpenOne");
        var campaignId = await Campaigns.CreateAsync(
            new Campaign { Name = "Spring cleaning", Kind = CampaignKind.General }, "Clean up", TaskPriority.Normal, [doneProject, openProject]);
        var doneTaskId = (await TasksAsync(campaignId)).Single(t => t.ProjectId == doneProject).Id;
        await factory.WithDbAsync(db => db.Tasks.Where(t => t.Id == doneTaskId)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.CompletedAt, DateTimeOffset.UtcNow)));

        await Campaigns.DeleteAsync(campaignId);

        var remaining = await factory.WithDbAsync(db => db.Tasks
            .Where(t => t.ProjectId == doneProject || t.ProjectId == openProject).AsNoTracking().ToListAsync());
        var kept = Assert.Single(remaining);
        Assert.Equal(doneTaskId, kept.Id);
        Assert.Null(kept.CampaignId);
        Assert.False(await factory.WithDbAsync(db => db.Campaigns.AnyAsync(c => c.Id == campaignId)));
    }

    [Fact]
    public async Task Campaign_pages_show_progress_and_targets()
    {
        RepoAt("PageOld", OldCommit("PageOld"), "net8.0");
        RepoAt("PageNew", OldCommit("PageNew"), "net11.0");
        var oldProject = await AddProjectAsync("PageOld", "PageOld");
        var newProject = await AddProjectAsync("PageNew", "PageNew");
        await Sync.SyncNowAsync([oldProject, newProject]);
        var campaignId = await Campaigns.CreateAsync(Upgrade("Page check upgrade"), "Upgrade to net11.0", TaskPriority.Normal, [oldProject, newProject]);
        var client = factory.CreateClientAs(AppFactory.AllowedUserId);

        var list = await client.GetStringAsync("/campaigns");
        Assert.Contains("Page check upgrade", list);
        Assert.Contains("Upgrade to net11.0", list);
        Assert.Contains("1 of 2", list);

        var details = await client.GetStringAsync($"/campaigns/{campaignId}");
        Assert.Contains("Page check upgrade", details);
        Assert.Contains(">net8.0</span>", details);
        Assert.Contains("Completed automatically", details);

        var newPage = await client.GetStringAsync("/campaigns/new");
        Assert.Contains("PageOld", newPage);
        Assert.Contains("Already on net11.0", newPage);

        var dashboard = await client.GetStringAsync("/");
        Assert.Contains($"href=\"campaigns/{campaignId}\">Page check upgrade</a>", dashboard);

        var project = await client.GetStringAsync($"/projects/{oldProject}");
        Assert.Contains($"href=\"campaigns/{campaignId}\">Page check upgrade</a>", project);
    }
}
