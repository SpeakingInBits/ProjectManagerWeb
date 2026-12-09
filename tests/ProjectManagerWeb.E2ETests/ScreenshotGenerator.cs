using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.GitHub;
using ProjectManagerWeb.Services;
using ProjectManagerWeb.Tests.Integration;
using static Microsoft.Playwright.Assertions;

namespace ProjectManagerWeb.E2ETests;

/// <summary>
/// Takes the screenshots in docs/screenshots.md: the real app, in a real browser, with
/// made-up sample data and the fake GitHub API. It does nothing unless SCREENSHOTS_DIR is
/// set, so it never runs in CI. To refresh the images:
/// <code>
/// $env:SCREENSHOTS_DIR = "$PWD/docs/images"
/// dotnet test tests/ProjectManagerWeb.E2ETests --filter "Category=Screenshots"
/// Remove-Item Env:SCREENSHOTS_DIR
/// </code>
/// </summary>
[Trait("Category", "Screenshots")]
public class ScreenshotGenerator
{
    // Started only when screenshots are wanted (not as a class fixture): CI runs this test
    // in its non-browser step, before Chromium is installed, where it must not launch one.
    private BrowserFixture fixture = null!;

    private const string Owner = FakeGitHub.InstallationOwner;
    private const int Software = 1, Car = 2, Home = 3;

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    [Fact]
    public async Task Capture()
    {
        var outputDir = Environment.GetEnvironmentVariable("SCREENSHOTS_DIR");
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            return;
        }
        Directory.CreateDirectory(outputDir);

        fixture = new BrowserFixture();
        await fixture.InitializeAsync();
        try
        {
            await CaptureAsync(outputDir);
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    private async Task CaptureAsync(string outputDir)
    {
        var ids = await SeedAsync();

        var page = await fixture.NewPageAsync(login: "sample-user");

        await ShootAsync(page, "", outputDir, "dashboard.png");
        await ShootAsync(page, "projects", outputDir, "projects.png");
        await ShootAsync(page, $"projects/{ids.RecipeBox}", outputDir, "project-github.png");
        await ShootAsync(page, $"projects/{ids.TrailTracker}", outputDir, "project-health.png");
        await ShootAsync(page, "tasks", outputDir, "tasks.png");
        await ShootAsync(page, $"projects/{ids.House}", outputDir, "project-prep.png");
        await ShootAsync(page, $"campaigns/{ids.Campaign}", outputDir, "campaign.png");

        // The task form with a repeat rule, open on the car project.
        await OpenAsync(page, $"projects/{ids.FamilyCar}");
        var oilChange = page.Locator("li", new() { Has = page.GetByText("Oil change", new() { Exact = true }) }).First;
        await WhenInteractiveAsync(
            () => oilChange.GetByRole(AriaRole.Button, new() { Name = "Edit" }).ClickAsync(),
            () => Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Edit task" })).ToBeVisibleAsync());
        await page.Locator("body").ClickAsync(new() { Position = new() { X = 5, Y = 5 } }); // clear the Edit button's focus ring
        await SaveAsync(page, outputDir, "task-repeat.png");
    }

    /// <summary>
    /// Grows the window to the page's height before taking the picture, rather than a
    /// full-page screenshot, so the full-height sidebar reaches the bottom.
    /// </summary>
    private static async Task SaveAsync(IPage page, string outputDir, string file)
    {
        await page.SetViewportSizeAsync(1280, 800);
        var height = await page.EvaluateAsync<int>("() => document.documentElement.scrollHeight");
        await page.SetViewportSizeAsync(1280, Math.Max(800, height));
        await page.WaitForTimeoutAsync(300);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outputDir, file) });
    }

    private static async Task OpenAsync(IPage page, string path)
    {
        await page.SetViewportSizeAsync(1280, 800);
        // The live connection keeps the network busy, so wait for it to open instead of
        // for the network to go idle, then for any background GitHub refresh to finish.
        var circuit = page.WaitForWebSocketAsync(new() { Predicate = ws => ws.Url.Contains("/_blazor") });
        await page.GotoAsync(path);
        await circuit;
        await page.WaitForTimeoutAsync(1_000);
        await Expect(page.GetByText("Refreshing GitHub data…")).ToHaveCountAsync(0, new() { Timeout = 15_000 });
    }

    private static async Task ShootAsync(IPage page, string path, string outputDir, string file)
    {
        await OpenAsync(page, path);
        await SaveAsync(page, outputDir, file);
    }

    private sealed record SampleIds(int RecipeBox, int TrailTracker, int FamilyCar, int House, int Campaign);

    private async Task<SampleIds> SeedAsync()
    {
        // Software projects linked to (fake) GitHub repos.
        Repo("RecipeBox", "net11.0", "SUCCESS", ["pull_request", "required_status_checks", "non_fast_forward"],
            dependabotAlerts: [], userSecrets: false, keyVault: true, dependabotConfig: true, pushedAt: Today.AddDays(-1),
            FakeGitHub.Issue(41, "Import recipes from a URL", "sam-cooks"),
            FakeGitHub.Issue(38, "Scale ingredient amounts by servings", "lee"),
            FakeGitHub.Issue(35, "Dark mode for the shopping list", "rivera"),
            FakeGitHub.PullRequest(44, "Add weekly meal planner view", "sam-cooks", reviewerId: AppFactory.AllowedUserId, createdAt: Iso(-2)),
            FakeGitHub.PullRequest(43, "Bump Microsoft.EntityFrameworkCore from 11.0.0 to 11.0.1", "dependabot", createdAt: Iso(-3)));
        Repo("TrailTracker", "net8.0", "FAILURE", [],
            dependabotAlerts: ["critical", "moderate"], userSecrets: true, keyVault: false, dependabotConfig: false, pushedAt: Today.AddDays(-20),
            FakeGitHub.Issue(12, "Map tiles don't load on mobile", "hiker42"),
            FakeGitHub.Issue(9, "Export a trail as GPX", "trailmix"),
            FakeGitHub.PullRequest(14, "Show elevation profile", "trailmix", createdAt: Iso(-30)));
        Repo("InvoiceCli", "net10.0", "SUCCESS", ["pull_request"],
            dependabotAlerts: [], userSecrets: true, keyVault: false, dependabotConfig: true, pushedAt: Today.AddDays(-240));
        Repo("TeamWebsite", "net11.0", "SUCCESS", ["pull_request", "non_fast_forward"],
            dependabotAlerts: [], userSecrets: false, keyVault: true, dependabotConfig: true, pushedAt: Today.AddDays(-4),
            FakeGitHub.PullRequest(27, "New team photos", "lee", draft: true, createdAt: Iso(-1)));

        var recipeBox = await AddProjectAsync("Recipe Box", Software, "Recipes, meal plans and a shared shopping list.", "RecipeBox",
            Task("Add meal planner view", 6, TaskPriority.High),
            Task("Write the import guide", null));
        var trailTracker = await AddProjectAsync("Trail Tracker", Software, "Hiking log with maps and elevation.", "TrailTracker",
            Task("Fix map tiles on mobile", -2, TaskPriority.High));
        var invoiceCli = await AddProjectAsync("Invoice CLI", Software, "Command-line invoices for freelance work.", "InvoiceCli");
        await AddProjectAsync("Team Website", Software, "Static site for the team.", "TeamWebsite",
            Task("Update the about page", 10));

        // Everyday projects with repeating tasks.
        var familyCar = await AddProjectAsync("Family car", Car, "2019 hatchback.", null,
            Repeating("Oil change", 12, RepeatUnit.Month, 3, RepeatFrom.Completion, notes: "Synthetic 0W-20, about 5,000 miles."),
            Repeating("Registration renewal", 40, RepeatUnit.Year, 1, RepeatFrom.DueDate),
            Repeating("Rotate tires", 3, RepeatUnit.Month, 6, RepeatFrom.Completion),
            Done("Oil change", -80));
        var house = await AddProjectAsync("House", Home, null, null,
            Repeating("Clean the gutters", -1, RepeatUnit.Month, 6, RepeatFrom.DueDate),
            Repeating("Replace smoke alarm batteries", 20, RepeatUnit.Year, 1, RepeatFrom.DueDate),
            WithPrep(Repeating("Change the furnace filter", 25, RepeatUnit.Month, 3, RepeatFrom.DueDate),
                ("Order a furnace filter", 20), ("Check the spare filter size", 21)),
            Task("Fix the squeaky gate", null, TaskPriority.Low));
        await AddProjectAsync("Kitchen remodel", Home, "Waiting on quotes.", null, ProjectStatus.OnHold,
            Task("Get three contractor quotes", 30));

        // Fetch every repo and scan its code, as the first page load would.
        await fixture.App.Services.GetRequiredService<GitHubSyncService>().SyncNowAsync(null);

        var campaignId = await fixture.App.Services.GetRequiredService<CampaignService>().CreateAsync(
            new Campaign
            {
                Name = ".NET 11 upgrade",
                Description = "Move every app to .NET 11.",
                Kind = CampaignKind.UpgradeTargetFramework,
                TargetFramework = "net11.0",
                DueDate = Today.AddDays(45),
            },
            "Upgrade to .NET 11", TaskPriority.Normal, [recipeBox, trailTracker, invoiceCli]);

        return new SampleIds(recipeBox, trailTracker, familyCar, house, campaignId);
    }

    private static string Iso(int days) => DateTimeOffset.UtcNow.AddDays(days).ToString("yyyy-MM-ddTHH:mm:ssZ");

    private void Repo(string name, string targetFramework, string ci, string[] branchRules, string[] dependabotAlerts,
        bool userSecrets, bool keyVault, bool dependabotConfig, DateOnly pushedAt, params JsonObject[] items)
    {
        var commit = $"{name.ToLowerInvariant()}0000000000000000000000000000000"[..40];
        var repo = FakeGitHub.Repo(
            items.Count(i => !i.ContainsKey("isDraft")), items.Count(i => i.ContainsKey("isDraft")), ci, hasWorkflows: true, commit, items);
        repo["pushedAt"] = pushedAt.ToDateTime(new TimeOnly(15, 0)).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var gitHub = fixture.App.GitHub;
        gitHub.Repos[$"{Owner}/{name}"] = repo;

        gitHub.Rest[$"/repos/{Owner}/{name}/rules/branches/main"] =
            new(HttpStatusCode.OK, new JsonArray(branchRules.Select(r => (JsonNode)new JsonObject { ["type"] = r }).ToArray()));
        gitHub.Rest[Alerts(name, "dependabot")] = new(HttpStatusCode.OK, FakeGitHub.DependabotAlerts(dependabotAlerts));
        gitHub.Rest[Alerts(name, "secret-scanning")] = new(HttpStatusCode.OK, new JsonArray());
        gitHub.Rest[Alerts(name, "code-scanning")] = new(HttpStatusCode.OK, new JsonArray());

        var files = new List<string> { $"src/{name}/{name}.csproj", "global.json" };
        if (dependabotConfig)
        {
            files.Add(".github/dependabot.yml");
        }
        gitHub.Rest[$"/repos/{Owner}/{name}/git/trees/{commit}?recursive=1"] = new(HttpStatusCode.OK, FakeTree.Of([.. files]));

        var sdk = targetFramework switch { "net8.0" => "8.0.416", "net10.0" => "10.0.100", _ => "11.0.100" };
        gitHub.Files[$"{commit}:global.json"] = $$"""{ "sdk": { "version": "{{sdk}}" } }""";
        gitHub.Files[$"{commit}:src/{name}/{name}.csproj"] = $"""
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>{targetFramework}</TargetFramework>
                {(userSecrets ? "<UserSecretsId>00000000-0000-0000-0000-000000000000</UserSecretsId>" : "")}
              </PropertyGroup>
              <ItemGroup>
                {(keyVault ? "<PackageReference Include=\"Azure.Extensions.AspNetCore.Configuration.Secrets\" Version=\"1.4.0\" />" : "")}
              </ItemGroup>
            </Project>
            """;
    }

    private static string Alerts(string repo, string kind) => $"/repos/{Owner}/{repo}/{kind}/alerts?state=open&per_page=100";

    private static ProjectTask Task(string title, int? dueInDays, TaskPriority priority = TaskPriority.Normal) => new()
    {
        Title = title,
        DueDate = dueInDays is { } days ? Today.AddDays(days) : null,
        Priority = priority,
    };

    private static ProjectTask Repeating(string title, int dueInDays, RepeatUnit unit, int every, RepeatFrom from, string? notes = null) => new()
    {
        Title = title,
        Notes = notes,
        DueDate = Today.AddDays(dueInDays),
        RepeatUnit = unit,
        RepeatEvery = every,
        RepeatFrom = from,
        RepeatAnchorDay = Today.AddDays(dueInDays).Day,
    };

    private static ProjectTask WithPrep(ProjectTask task, params (string Title, int DaysBefore)[] steps)
    {
        task.PrepSteps = steps.Select(s => new ProjectTask
        {
            Title = s.Title,
            PrepDaysBefore = s.DaysBefore,
            DueDate = ProjectTask.PrepDueDate(task.DueDate, s.DaysBefore),
        }).ToList();
        return task;
    }

    private static ProjectTask Done(string title, int doneDaysAgo) => new()
    {
        Title = title,
        DueDate = Today.AddDays(doneDaysAgo),
        CompletedAt = DateTimeOffset.Now.AddDays(doneDaysAgo),
    };

    private Task<int> AddProjectAsync(string name, int areaId, string? description, string? repo, params ProjectTask[] tasks) =>
        AddProjectAsync(name, areaId, description, repo, ProjectStatus.Active, tasks);

    private Task<int> AddProjectAsync(string name, int areaId, string? description, string? repo, ProjectStatus status, params ProjectTask[] tasks) =>
        fixture.App.WithDbAsync(async db =>
        {
            var project = new Project
            {
                Name = name,
                AreaId = areaId,
                Description = description,
                Status = status,
                GitHubOwner = repo is null ? null : Owner,
                GitHubRepo = repo,
                // Prep steps belong to the project too.
                Tasks = [.. tasks, .. tasks.SelectMany(t => t.PrepSteps)],
            };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });

    /// <summary>Pages are prerendered; repeat the action until the circuit is up and it takes.</summary>
    private static async Task WhenInteractiveAsync(Func<Task> act, Func<Task> check)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            await act();
            try
            {
                SetDefaultExpectTimeout(1_000);
                await check();
                return;
            }
            catch (PlaywrightException) when (DateTime.UtcNow < deadline)
            {
            }
            finally
            {
                SetDefaultExpectTimeout(5_000);
            }
        }
    }
}
