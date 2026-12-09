using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using ProjectManagerWeb.Data;
using static Microsoft.Playwright.Assertions;

namespace ProjectManagerWeb.E2ETests;

/// <summary>
/// Real-browser checks of the interactive (Blazor Server) UI: things the HTTP-only
/// integration tests can't see, such as the circuit connecting and forms reacting.
/// Needs Playwright's Chromium (see the README) and the same database as the
/// integration tests (LocalDB, or TEST_SQL_CONNECTION).
/// </summary>
[Trait("Category", "E2E")]
[Collection(BrowserCollection.Name)]
public class TaskFlowTests(BrowserFixture fixture)
{
    [Fact]
    public async Task Signed_in_dashboard_loads_and_circuit_connects()
    {
        var projectId = await AddProjectAsync("Dashboard project", [new ProjectTask { Title = "Overdue thing", DueDate = Today.AddDays(-1) }]);
        var page = await fixture.NewPageAsync();
        var circuit = page.WaitForWebSocketAsync(new() { Predicate = ws => ws.Url.Contains("/_blazor") });

        await page.GotoAsync("");

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Dashboard", Level = 1 })).ToBeVisibleAsync();
        var item = page.Locator("li", new() { Has = page.GetByText("Overdue thing") });
        await Expect(item).ToBeVisibleAsync();

        // The circuit runs over a websocket, which only opens if the handshake was
        // signed in (the hub refuses anyone not on the allow-list).
        var socket = await circuit;
        Assert.False(socket.IsClosed);

        // Interactive: ticking the box is handled by the server, which completes the
        // task and re-renders "Needs attention" without it. (Click rather than Check:
        // a click before the circuit is up only flips the box in the browser.)
        await WhenInteractiveAsync(() => item.GetByRole(AriaRole.Checkbox).ClickAsync(), () => Expect(item).ToHaveCountAsync(0));

        Assert.NotNull(await TaskCompletedAtAsync(projectId, "Overdue thing"));
        await ExpectNoErrorsAsync(page);
    }

    [Fact]
    public async Task Add_task_with_due_date_then_check_it_off()
    {
        var projectId = await AddProjectAsync("Browser test project", []);
        var page = await fixture.NewPageAsync();
        await page.GotoAsync($"projects/{projectId}");

        await WhenInteractiveAsync(
            () => page.GetByRole(AriaRole.Button, new() { Name = "Add task" }).ClickAsync(),
            () => Expect(page.GetByRole(AriaRole.Heading, new() { Name = "New task" })).ToBeVisibleAsync());

        var due = Today.AddDays(5);
        await page.GetByLabel("Title").FillAsync("Renew the certificate");
        await page.GetByLabel("Due date").FillAsync(due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        // Saved: the editor closes and the task is listed as open, with its due date.
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "New task" })).ToHaveCountAsync(0);
        var task = page.Locator("li", new() { Has = page.GetByText("Renew the certificate") });
        await Expect(task).ToBeVisibleAsync();
        await Expect(task.Locator(".badge")).ToHaveAttributeAsync("title", due.ToString("D", CultureInfo.CurrentCulture));
        await Expect(task.GetByRole(AriaRole.Checkbox, new() { Name = "Mark done" })).Not.ToBeCheckedAsync();

        var saved = await fixture.App.WithDbAsync(db => db.Tasks.SingleAsync(t => t.ProjectId == projectId));
        Assert.Equal(due, saved.DueDate);

        // Check it off: it leaves the open list and shows up under completed.
        await task.GetByRole(AriaRole.Checkbox, new() { Name = "Mark done" }).CheckAsync();
        await Expect(page.GetByText("No open tasks.")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Show 1 completed" }).ClickAsync();

        var completed = page.Locator("li", new() { Has = page.GetByText("Renew the certificate") });
        await Expect(completed.GetByRole(AriaRole.Checkbox, new() { Name = "Mark not done" })).ToBeCheckedAsync();
        await Expect(completed.GetByText("Renew the certificate")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("text-decoration-line-through"));

        Assert.NotNull(await TaskCompletedAtAsync(projectId, "Renew the certificate"));
        await ExpectNoErrorsAsync(page);
    }

    /// <summary>Blazor's error bar and the reconnect dialog stay hidden.</summary>
    private static async Task ExpectNoErrorsAsync(IPage page)
    {
        await Expect(page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
        await Expect(page.Locator("#components-reconnect-modal")).Not.ToBeVisibleAsync();
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>
    /// Pages are prerendered, so for a moment after loading they show but don't respond
    /// until the circuit is up. Repeat <paramref name="act"/> until <paramref name="check"/> passes.
    /// </summary>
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

    private Task<int> AddProjectAsync(string name, List<ProjectTask> tasks) => fixture.App.WithDbAsync(async db =>
    {
        var project = new Project { Name = name, AreaId = 1, Tasks = tasks };
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        return project.Id;
    });

    private Task<DateTimeOffset?> TaskCompletedAtAsync(int projectId, string title) => fixture.App.WithDbAsync(db =>
        db.Tasks.Where(t => t.ProjectId == projectId && t.Title == title).Select(t => t.CompletedAt).SingleAsync());
}
