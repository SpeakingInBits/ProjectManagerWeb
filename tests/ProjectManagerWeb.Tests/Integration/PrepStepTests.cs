using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Services;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>Prep steps against a real database: due dates, completing, repeating, deleting.</summary>
[Trait("Category", "Integration")]
public class PrepStepTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 18, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly FilterDay = new(2027, 1, 10);

    private ProjectTaskService Service(FixedTimeProvider? time = null)
    {
        time ??= new FixedTimeProvider(Now);
        var clock = new AppClock(time, Options.Create(new AppOptions { TimeZone = "UTC" }));
        return new ProjectTaskService(factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>(), time, clock);
    }

    /// <summary>A furnace filter task every 3 months, with a prep step 20 days before.</summary>
    private async Task<(int ProjectId, int TaskId, int PrepId)> FurnaceAsync(RepeatUnit? repeat = RepeatUnit.Month)
    {
        var projectId = await factory.WithDbAsync(async db =>
        {
            var project = new Project { Name = $"House {Guid.NewGuid():N}", AreaId = 3 };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });

        var service = Service();
        await service.SaveAsync(new ProjectTask
        {
            ProjectId = projectId,
            Title = "Change the furnace filter",
            DueDate = FilterDay,
            RepeatUnit = repeat,
            RepeatEvery = 3,
        });
        var taskId = await TaskIdAsync(projectId, "Change the furnace filter");

        await service.SaveAsync(new ProjectTask
        {
            ProjectId = projectId,
            ParentTaskId = taskId,
            Title = "Order a furnace filter",
            PrepDaysBefore = 20,
            Notes = "16x25x1",
            // Ignored for prep steps: they follow their task.
            DueDate = new DateOnly(2030, 1, 1),
            RepeatUnit = RepeatUnit.Week,
        });
        return (projectId, taskId, await TaskIdAsync(projectId, "Order a furnace filter"));
    }

    private Task<int> TaskIdAsync(int projectId, string title) => factory.WithDbAsync(db =>
        db.Tasks.Where(t => t.ProjectId == projectId && t.Title == title).OrderBy(t => t.Id).Select(t => t.Id).FirstAsync());

    private Task<List<ProjectTask>> TasksAsync(int projectId) => factory.WithDbAsync(db =>
        db.Tasks.Where(t => t.ProjectId == projectId).OrderBy(t => t.Id).AsNoTracking().ToListAsync());

    [Fact]
    public async Task Prep_step_is_due_days_before_its_task_and_does_not_repeat()
    {
        var (projectId, taskId, prepId) = await FurnaceAsync();

        var prep = (await TasksAsync(projectId)).Single(t => t.Id == prepId);

        Assert.Equal(taskId, prep.ParentTaskId);
        Assert.Equal(20, prep.PrepDaysBefore);
        Assert.Equal(new DateOnly(2026, 12, 21), prep.DueDate);
        Assert.Null(prep.RepeatUnit);
        Assert.Equal("16x25x1", prep.Notes);
    }

    [Fact]
    public async Task Moving_the_task_moves_its_open_prep_steps()
    {
        var (projectId, taskId, prepId) = await FurnaceAsync();

        await Service().SaveAsync(new ProjectTask
        {
            Id = taskId,
            ProjectId = projectId,
            Title = "Change the furnace filter",
            DueDate = new DateOnly(2027, 2, 1),
            RepeatUnit = RepeatUnit.Month,
            RepeatEvery = 3,
        });

        Assert.Equal(new DateOnly(2027, 1, 12), (await TasksAsync(projectId)).Single(t => t.Id == prepId).DueDate);
    }

    [Fact]
    public async Task Changing_days_before_moves_the_prep_step()
    {
        var (projectId, taskId, prepId) = await FurnaceAsync();

        await Service().SaveAsync(new ProjectTask { Id = prepId, ProjectId = projectId, ParentTaskId = taskId, Title = "Order a furnace filter", PrepDaysBefore = 30 });

        Assert.Equal(new DateOnly(2026, 12, 11), (await TasksAsync(projectId)).Single(t => t.Id == prepId).DueDate);
    }

    [Fact]
    public async Task Completing_the_task_closes_its_open_prep_steps()
    {
        var (projectId, taskId, prepId) = await FurnaceAsync(repeat: null);

        await Service().ToggleCompleteAsync(taskId);

        var tasks = await TasksAsync(projectId);
        Assert.All(tasks, t => Assert.Equal(Now, t.CompletedAt));
        Assert.Equal(2, tasks.Count);
    }

    [Fact]
    public async Task Repeating_task_comes_back_with_fresh_prep_steps()
    {
        var (projectId, taskId, prepId) = await FurnaceAsync();

        await Service().ToggleCompleteAsync(taskId);

        var tasks = await TasksAsync(projectId);
        Assert.Equal(4, tasks.Count);
        var next = tasks.Single(t => t.PreviousTaskId == taskId);
        var nextPrep = tasks.Single(t => t.ParentTaskId == next.Id);
        Assert.Equal(new DateOnly(2027, 4, 10), next.DueDate);
        Assert.Null(nextPrep.CompletedAt);
        Assert.Equal(("Order a furnace filter", "16x25x1", 20), (nextPrep.Title, nextPrep.Notes, nextPrep.PrepDaysBefore));
        Assert.Equal(new DateOnly(2027, 3, 21), nextPrep.DueDate);
        Assert.NotNull(tasks.Single(t => t.Id == prepId).CompletedAt);
    }

    [Fact]
    public async Task Marking_the_task_not_done_reopens_its_prep_and_removes_the_next_occurrence()
    {
        var (projectId, taskId, prepId) = await FurnaceAsync();
        var service = Service();

        await service.ToggleCompleteAsync(taskId);
        await service.ToggleCompleteAsync(taskId);

        var tasks = await TasksAsync(projectId);
        Assert.Equal([taskId, prepId], tasks.Select(t => t.Id));
        Assert.All(tasks, t => Assert.Null(t.CompletedAt));
    }

    [Fact]
    public async Task Marking_it_not_done_keeps_a_prep_step_done_before_the_task()
    {
        var (projectId, taskId, prepId) = await FurnaceAsync(repeat: null);
        var time = new FixedTimeProvider(Now);
        var service = Service(time);
        await service.ToggleCompleteAsync(prepId); // the filter came last week

        time.Now = Now.AddDays(7);
        await service.ToggleCompleteAsync(taskId);
        await service.ToggleCompleteAsync(taskId);

        var tasks = await TasksAsync(projectId);
        Assert.Null(tasks.Single(t => t.Id == taskId).CompletedAt);
        Assert.Equal(Now, tasks.Single(t => t.Id == prepId).CompletedAt);
    }

    [Fact]
    public async Task Next_occurrence_with_prep_already_done_is_kept()
    {
        var (projectId, taskId, _) = await FurnaceAsync();
        var service = Service();
        await service.ToggleCompleteAsync(taskId);
        var nextPrepId = (await TasksAsync(projectId)).Single(t => t.ParentTaskId != null && t.CompletedAt == null).Id;
        await service.ToggleCompleteAsync(nextPrepId); // ordered the next filter already

        await service.ToggleCompleteAsync(taskId);

        Assert.Equal(4, (await TasksAsync(projectId)).Count);
    }

    [Fact]
    public async Task Deleting_a_task_deletes_its_prep_steps()
    {
        var (projectId, taskId, _) = await FurnaceAsync();

        await Service().DeleteAsync(taskId);

        Assert.Empty(await TasksAsync(projectId));
    }

    [Fact]
    public async Task Deleting_the_project_deletes_tasks_with_prep_steps()
    {
        var (projectId, _, _) = await FurnaceAsync();

        await factory.WithDbAsync(db => db.Projects.Where(p => p.Id == projectId).ExecuteDeleteAsync());

        Assert.Empty(await TasksAsync(projectId));
    }

    [Fact]
    public async Task Prep_steps_cannot_have_prep_steps()
    {
        var (projectId, _, prepId) = await FurnaceAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service().SaveAsync(new ProjectTask { ProjectId = projectId, ParentTaskId = prepId, Title = "Too deep" }));
    }

    [Fact]
    public async Task Deleting_a_campaign_removes_prep_steps_of_its_open_tasks()
    {
        var (projectId, taskId, _) = await FurnaceAsync(repeat: null);
        var campaignId = await factory.WithDbAsync(async db =>
        {
            var campaign = new Campaign { Name = $"Winter prep {Guid.NewGuid():N}", Kind = CampaignKind.General };
            db.Campaigns.Add(campaign);
            await db.SaveChangesAsync();
            await db.Tasks.Where(t => t.Id == taskId).ExecuteUpdateAsync(s => s.SetProperty(t => t.CampaignId, campaign.Id));
            return campaign.Id;
        });

        await factory.Services.GetRequiredService<CampaignService>().DeleteAsync(campaignId);

        Assert.Empty(await TasksAsync(projectId));
    }

    [Fact]
    public async Task Pages_show_prep_steps_under_their_task_and_on_their_own()
    {
        var (projectId, _, _) = await FurnaceAsync();
        var client = factory.CreateClientAs(AppFactory.AllowedUserId);

        var details = await client.GetStringAsync($"/projects/{projectId}");
        var tasks = await client.GetStringAsync("/tasks");

        Assert.True(details.IndexOf("Change the furnace filter", StringComparison.Ordinal) < details.IndexOf("Order a furnace filter", StringComparison.Ordinal),
            "the prep step is listed after its task");
        Assert.Contains("Prep · 20 days before", details);
        Assert.Contains("Prep for: Change the furnace filter", tasks);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
