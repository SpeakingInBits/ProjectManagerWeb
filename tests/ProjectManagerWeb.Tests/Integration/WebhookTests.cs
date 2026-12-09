using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>GitHub webhook deliveries end to end: signature check, then a background refresh.</summary>
[Trait("Category", "Integration")]
public class WebhookTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private Task<int> AddLinkedProjectAsync(string repo) => factory.WithDbAsync(async db =>
    {
        var project = new Project { Name = repo, AreaId = 1, GitHubOwner = FakeGitHub.InstallationOwner, GitHubRepo = repo };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    });

    private Task<RepoSnapshot?> SnapshotAsync(int projectId) =>
        factory.WithDbAsync(db => db.RepoSnapshots.AsNoTracking().FirstOrDefaultAsync(s => s.ProjectId == projectId));

    /// <summary>Waits for the background refresh to store data for the project.</summary>
    private async Task<RepoSnapshot?> WaitForSyncAsync(int projectId)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await SnapshotAsync(projectId) is { SyncedAt: not null } snapshot)
            {
                return snapshot;
            }
            await Task.Delay(100);
        }
        return null;
    }

    private static string Payload(string fullName) =>
        System.Text.Json.JsonSerializer.Serialize(new { action = "opened", repository = new { full_name = fullName } });

    private static HttpRequestMessage Delivery(string eventName, string body, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, GitHubWebhooks.Path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-GitHub-Event", eventName);
        request.Headers.Add("X-GitHub-Delivery", Guid.NewGuid().ToString());
        if (signature is not null)
        {
            request.Headers.Add("X-Hub-Signature-256", signature);
        }
        return request;
    }

    private static HttpRequestMessage Signed(string eventName, string body) =>
        Delivery(eventName, body, GitHubWebhooks.Sign(AppFactory.WebhookSecret, Encoding.UTF8.GetBytes(body)));

    [Fact]
    public async Task Signed_push_refreshes_the_linked_project()
    {
        factory.GitHub.Repos["SpeakingInBits/HookedRepo"] = FakeGitHub.Repo(openIssues: 3, openPullRequests: 1, FakeGitHub.Issue(4, "Webhook issue"));
        var projectId = await AddLinkedProjectAsync("HookedRepo");
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Signed("push", Payload("SpeakingInBits/HookedRepo")));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var snapshot = await WaitForSyncAsync(projectId);
        Assert.NotNull(snapshot);
        Assert.Equal(3, snapshot.OpenIssueCount);
    }

    [Fact]
    public async Task Repo_names_match_without_regard_to_case()
    {
        factory.GitHub.Repos["SpeakingInBits/CaseRepo"] = FakeGitHub.Repo(openIssues: 2, openPullRequests: 0);
        var projectId = await AddLinkedProjectAsync("CaseRepo");
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Signed("issues", Payload("speakinginbits/caserepo")));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(2, (await WaitForSyncAsync(projectId))?.OpenIssueCount);
    }

    [Fact]
    public async Task Unsigned_delivery_is_rejected_without_a_redirect()
    {
        var projectId = await AddLinkedProjectAsync("UnsignedRepo");
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Delivery("push", Payload("SpeakingInBits/UnsignedRepo"), signature: null));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        await Task.Delay(500);
        Assert.Null(await SnapshotAsync(projectId));
    }

    [Fact]
    public async Task Delivery_signed_with_another_secret_is_rejected()
    {
        var body = Payload("SpeakingInBits/ForgedRepo");
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Delivery("push", body, GitHubWebhooks.Sign("not-the-secret", Encoding.UTF8.GetBytes(body))));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Ping_gets_a_reply()
    {
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Signed("ping", """{"zen":"Keep it logically awesome.","hook_id":1}"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Events_that_change_nothing_shown_are_ignored()
    {
        var projectId = await AddLinkedProjectAsync("StarredRepo");
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Signed("star", Payload("SpeakingInBits/StarredRepo")));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await Task.Delay(500);
        Assert.Null(await SnapshotAsync(projectId));
    }

    [Fact]
    public async Task Delivery_for_an_untracked_repo_is_accepted_and_does_nothing()
    {
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Signed("push", Payload("SpeakingInBits/NotTracked")));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task Delivery_without_a_repository_is_ignored()
    {
        var client = factory.CreateClientAs(null);

        var response = await client.SendAsync(Signed("push", """{"action":"created"}"""));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }
}

/// <summary>Without a webhook secret the endpoint doesn't exist.</summary>
[Trait("Category", "Integration")]
public class WebhooksOffTests(WebhooksOffTests.Factory factory) : IClassFixture<WebhooksOffTests.Factory>
{
    public class Factory : AppFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("GitHub:WebhookSecret", "");
        }
    }

    [Fact]
    public async Task Endpoint_is_not_found_and_does_not_redirect()
    {
        var client = factory.CreateClientAs(null);
        var body = """{"repository":{"full_name":"SpeakingInBits/Anything"}}""";
        var request = new HttpRequestMessage(HttpMethod.Post, GitHubWebhooks.Path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-GitHub-Event", "push");
        request.Headers.Add("X-Hub-Signature-256", GitHubWebhooks.Sign(AppFactory.WebhookSecret, Encoding.UTF8.GetBytes(body)));

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }
}
