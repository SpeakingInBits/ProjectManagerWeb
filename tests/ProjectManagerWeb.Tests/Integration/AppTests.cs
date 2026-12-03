using System.Net;
using ProjectManagerWeb.Data;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>
/// End-to-end checks of sign-in rules and page rendering. Needs SQL Server LocalDB
/// (installed with Visual Studio on Windows), or a SQL Server named by the
/// TEST_SQL_CONNECTION environment variable.
/// </summary>
[Trait("Category", "Integration")]
public class AppTests(AppFactory factory) : IClassFixture<AppFactory>
{
    [Fact]
    public async Task Signed_out_visitor_is_sent_to_GitHub()
    {
        var response = await factory.CreateClientAs(null).GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith("https://github.com/login/oauth/authorize", location);
        Assert.Contains("client_id=test-client-id", location);
    }

    [Fact]
    public async Task Signed_in_user_not_on_allow_list_is_denied()
    {
        var response = await factory.CreateClientAs(AppFactory.OtherUserId).GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/access-denied", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Blazor_hub_requires_allowed_user()
    {
        const string negotiate = "/_blazor/negotiate?negotiateVersion=1";

        var anonymous = await factory.CreateClientAs(null).PostAsync(negotiate, null);
        var other = await factory.CreateClientAs(AppFactory.OtherUserId).PostAsync(negotiate, null);
        var owner = await factory.CreateClientAs(AppFactory.AllowedUserId).PostAsync(negotiate, null);

        // Anonymous: challenged (sent to GitHub). Signed in but not allowed: refused.
        // (.NET 10+ cookie auth answers hub requests with 403 rather than a redirect;
        // the status-code page may turn that into 400. Either way, no circuit.)
        Assert.Equal(HttpStatusCode.Redirect, anonymous.StatusCode);
        Assert.False(other.IsSuccessStatusCode, $"Expected refusal, got {other.StatusCode}.");
        Assert.Equal(HttpStatusCode.OK, owner.StatusCode);
    }

    [Theory]
    [InlineData("/signed-out")]
    [InlineData("/access-denied")]
    public async Task Signed_out_pages_work_without_signing_in(string path)
    {
        var response = await factory.CreateClientAs(null).GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        // Rendered as static HTML: no interactive Blazor markers for a circuit that would be refused.
        Assert.DoesNotContain("<!--Blazor:{\"type\":\"server\"", html);
    }

    [Fact]
    public async Task Static_assets_load_without_signing_in()
    {
        var response = await factory.CreateClientAs(null).GetAsync("/favicon.png");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Logout_without_antiforgery_token_is_rejected()
    {
        var response = await factory.CreateClientAs(AppFactory.AllowedUserId)
            .PostAsync("/account/logout", new FormUrlEncodedContent([]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_endpoint_ignores_offsite_return_urls()
    {
        var response = await factory.CreateClientAs(null).GetAsync("/account/login?returnUrl=//evil.example");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Uri.UnescapeDataString(response.Headers.Location!.ToString());
        Assert.StartsWith("https://github.com/login/oauth/authorize", location);
        Assert.DoesNotContain("evil.example", location);
    }

    [Theory]
    [InlineData("/", "Dashboard")]
    [InlineData("/projects", "Projects")]
    [InlineData("/tasks", "Tasks")]
    [InlineData("/areas", "Areas")]
    [InlineData("/projects/new", "New project")]
    public async Task Allowed_user_can_open_each_page(string path, string heading)
    {
        var response = await factory.CreateClientAs(AppFactory.AllowedUserId).GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains($">{heading}</h1>", html);
        Assert.Contains("test-user-1001", html);
    }

    [Fact]
    public async Task Seeded_areas_exist()
    {
        var names = await factory.WithDbAsync(db =>
            Task.FromResult(db.Areas.OrderBy(a => a.SortOrder).Select(a => a.Name).ToList()));

        Assert.Equal(["Software", "Car", "Home"], names);
    }

    [Fact]
    public async Task Dashboard_and_project_page_show_tasks()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var projectId = await factory.WithDbAsync(async db =>
        {
            var project = new Project
            {
                Name = "Upgrade sample app",
                AreaId = 1,
                GitHubOwner = "SpeakingInBits",
                GitHubRepo = "Sample",
                Tasks =
                [
                    new ProjectTask { Title = "Move to net11.0", DueDate = today.AddDays(-2), Priority = TaskPriority.High },
                    new ProjectTask { Title = "Update NuGet packages", DueDate = today.AddDays(3) },
                    new ProjectTask { Title = "Someday cleanup" },
                    new ProjectTask { Title = "Already finished", CompletedAt = DateTimeOffset.UtcNow },
                ],
            };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });

        var client = factory.CreateClientAs(AppFactory.AllowedUserId);

        var dashboard = await client.GetStringAsync("/");
        Assert.Contains("Move to net11.0", dashboard);
        Assert.Contains("2 days overdue", dashboard);
        Assert.Contains("Update NuGet packages", dashboard);
        Assert.DoesNotContain("Someday cleanup", dashboard); // no due date: not "needs attention"
        Assert.Contains("SpeakingInBits/Sample", dashboard);

        var details = await client.GetStringAsync($"/projects/{projectId}");
        Assert.Contains("Upgrade sample app", details);
        Assert.Contains("Someday cleanup", details);
        Assert.Contains("Show 1 completed", details);
        Assert.Contains("https://github.com/SpeakingInBits/Sample", details);
    }
}
