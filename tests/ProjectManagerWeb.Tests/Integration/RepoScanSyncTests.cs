using System.Net;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>Code scans through a full sync against the fake GitHub API.</summary>
[Trait("Category", "Integration")]
public class RepoScanSyncTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private const string CommitA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string CommitB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    private GitHubSyncService Sync => factory.Services.GetRequiredService<GitHubSyncService>();

    private Task<int> AddProjectAsync(string repo) => factory.WithDbAsync(async db =>
    {
        var project = new Project { Name = repo, AreaId = 1, GitHubOwner = FakeGitHub.InstallationOwner, GitHubRepo = repo };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    });

    private Task<RepoSnapshot> LoadAsync(int projectId) =>
        factory.WithDbAsync(db => db.RepoSnapshots.AsNoTracking().SingleAsync(s => s.ProjectId == projectId));

    /// <summary>Makes the project's synced data old enough for SyncStaleAsync to refresh it.</summary>
    private Task<int> ExpireAsync(int projectId) => factory.WithDbAsync(db => db.RepoSnapshots
        .Where(s => s.ProjectId == projectId)
        .ExecuteUpdateAsync(set => set
            .SetProperty(s => s.SyncedAt, DateTimeOffset.UtcNow.AddHours(-1))
            .SetProperty(s => s.LastAttemptAt, DateTimeOffset.UtcNow.AddHours(-1))));

    [Fact]
    public async Task Scans_from_an_older_scanner_version_are_redone()
    {
        SetUpRepo("OldScan", CommitA);
        var projectId = await AddProjectAsync("OldScan");
        await Sync.SyncNowAsync([projectId]);
        await factory.WithDbAsync(db => db.RepoSnapshots.Where(s => s.ProjectId == projectId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.ScanVersion, RepoScanner.Version - 1)));

        await ExpireAsync(projectId);
        await Sync.SyncStaleAsync([projectId]);

        Assert.Equal(2, factory.GitHub.Count("GET /repos/SpeakingInBits/OldScan/git/trees/" + CommitA));
        Assert.Equal(RepoScanner.Version, (await LoadAsync(projectId)).ScanVersion);
    }

    private static string TreePath(string repo, string commit) => $"/repos/SpeakingInBits/{repo}/git/trees/{commit}?recursive=1";

    /// <summary>A repo with an app project on net8.0 + net10.0 using user-secrets, and Dependabot set up.</summary>
    private void SetUpRepo(string repo, string commit)
    {
        factory.GitHub.Repos[$"SpeakingInBits/{repo}"] = FakeGitHub.Repo(0, 0, "SUCCESS", hasWorkflows: true, commit);
        factory.GitHub.Rest[TreePath(repo, commit)] = new(HttpStatusCode.OK, FakeTree.Of(
            "README.md", "global.json", "Directory.Build.props", ".github/dependabot.yml",
            "src/App/App.csproj", "tests/App.Tests/App.Tests.csproj"));
        factory.GitHub.Files[$"{commit}:global.json"] = """{ "sdk": { "version": "10.0.403" } }""";
        factory.GitHub.Files[$"{commit}:Directory.Build.props"] = "<Project><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>";
        factory.GitHub.Files[$"{commit}:src/App/App.csproj"] = """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
                <UserSecretsId>abc-123</UserSecretsId>
              </PropertyGroup>
            </Project>
            """;
        factory.GitHub.Files[$"{commit}:tests/App.Tests/App.Tests.csproj"] =
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
    }

    [Fact]
    public async Task Sync_scans_project_files_at_the_head_commit()
    {
        SetUpRepo("ScannedApp", CommitA);
        var projectId = await AddProjectAsync("ScannedApp");

        await Sync.SyncNowAsync([projectId]);

        var snapshot = await LoadAsync(projectId);
        Assert.Equal(CommitA, snapshot.ScannedCommit);
        Assert.Equal(["net10.0", "net8.0"], snapshot.TargetFrameworkList);
        Assert.Equal("10.0.403", snapshot.SdkVersion);
        Assert.Equal(2, snapshot.ProjectFileCount);
        Assert.True(snapshot.UsesUserSecrets);
        Assert.False(snapshot.UsesKeyVault);
        Assert.True(snapshot.HasDependabotConfig);
        Assert.Empty(snapshot.ScanNoteList);
    }

    [Fact]
    public async Task Unchanged_commit_is_not_rescanned_but_a_new_one_is()
    {
        SetUpRepo("MovingApp", CommitA);
        var projectId = await AddProjectAsync("MovingApp");

        await Sync.SyncNowAsync([projectId]);
        await ExpireAsync(projectId);
        await Sync.SyncStaleAsync([projectId]);
        Assert.Equal(1, factory.GitHub.Count("GET /repos/SpeakingInBits/MovingApp/git/trees/" + CommitA));

        // A manual refresh rescans even when the commit is the same.
        await Sync.SyncNowAsync([projectId]);
        Assert.Equal(2, factory.GitHub.Count("GET /repos/SpeakingInBits/MovingApp/git/trees/" + CommitA));

        // A push moves the default branch; the new commit drops net8.0.
        SetUpRepo("MovingApp", CommitB);
        factory.GitHub.Files[$"{CommitB}:src/App/App.csproj"] =
            "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>";
        await ExpireAsync(projectId);
        await Sync.SyncStaleAsync([projectId]);

        var snapshot = await LoadAsync(projectId);
        Assert.Equal(CommitB, snapshot.ScannedCommit);
        Assert.Equal(["net10.0", "net11.0"], snapshot.TargetFrameworkList);
        Assert.False(snapshot.UsesUserSecrets);
    }

    [Fact]
    public async Task Unreadable_files_leave_a_note_and_retry_later()
    {
        const string repo = "NoContents";
        factory.GitHub.Repos[$"SpeakingInBits/{repo}"] = FakeGitHub.Repo(0, 0, "SUCCESS", hasWorkflows: true, CommitA);
        factory.GitHub.Rest[TreePath(repo, CommitA)] = new(HttpStatusCode.Forbidden,
            new JsonObject { ["message"] = "Resource not accessible by integration" });
        var projectId = await AddProjectAsync(repo);

        await Sync.SyncNowAsync([projectId]);

        var snapshot = await LoadAsync(projectId);
        Assert.Null(snapshot.ScannedCommit); // so the next sync tries again
        Assert.Contains("read access to Contents", snapshot.ScanNotes);
        Assert.NotNull(snapshot.SyncedAt); // issues/PRs/health still synced
    }

    [Fact]
    public async Task Pages_show_out_of_support_frameworks_and_local_secrets()
    {
        SetUpRepo("OldFramework", CommitA);
        var projectId = await AddProjectAsync("OldFramework");
        await Sync.SyncNowAsync([projectId]);
        var client = factory.CreateClientAs(AppFactory.AllowedUserId);

        var dashboard = await client.GetStringAsync("/");
        Assert.Contains("On out-of-support .NET", dashboard);
        Assert.Contains($"href=\"projects/{projectId}\">OldFramework</a>", dashboard);
        Assert.Contains("out of support since Nov 10, 2026", dashboard);
        Assert.Contains("Secrets only in user-secrets", dashboard);

        var details = await client.GetStringAsync($"/projects/{projectId}");
        Assert.Contains("Code scan", details);
        Assert.Contains(".NET 8.0 (LTS) out of support since Nov 10, 2026", details);
        Assert.Contains(".NET 10.0 (LTS) supported until Nov 14, 2028", details);
        Assert.Contains("global.json pins 10.0.403", details);
        Assert.Contains("User-secrets (local only)", details);

        var list = await client.GetStringAsync("/projects");
        Assert.Contains(">net8.0</span>", list);
    }
}
