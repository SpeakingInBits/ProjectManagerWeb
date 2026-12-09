using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Services;

namespace ProjectManagerWeb.Tests.Integration;

/// <summary>Completing, un-completing and editing repeating tasks against a real database.</summary>
[Trait("Category", "Integration")]
public class RecurringTaskTests(AppFactory factory) : IClassFixture<AppFactory>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 18, 0, 0, TimeSpan.Zero);

    private ProjectTaskService Service()
    {
        var time = new FixedTimeProvider(Now);
        var clock = new AppClock(time, Options.Create(new AppOptions { TimeZone = "UTC" }));
        return new ProjectTaskService(factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>(), time, clock);
    }

    private Task<int> AddTaskAsync(Action<ProjectTask> configure) => factory.WithDbAsync(async db =>
    {
        var project = new Project { Name = $"Chores {Guid.NewGuid():N}", AreaId = 1 };
        var task = new ProjectTask { Project = project, Title = "Oil change" };
        configure(task);
        db.Tasks.Add(task);
        await db.SaveChangesAsync();
        return task.Id;
    });

    private Task<List<ProjectTask>> SeriesAsync(int firstTaskId) => factory.WithDbAsync(async db =>
    {
        var projectId = await db.Tasks.Where(t => t.Id == firstTaskId).Select(t => t.ProjectId).SingleAsync();
        return await db.Tasks.Where(t => t.ProjectId == projectId).OrderBy(t => t.Id).AsNoTracking().ToListAsync();
    });

    [Fact]
    public async Task Completing_a_repeating_task_keeps_it_and_adds_the_next_one()
    {
        var id = await AddTaskAsync(t =>
        {
            t.DueDate = new DateOnly(2026, 12, 7);
            t.Priority = TaskPriority.High;
            t.Notes = "5W-30";
            t.RepeatUnit = RepeatUnit.Week;
            t.RepeatEvery = 2;
        });

        await Service().ToggleCompleteAsync(id);

        var series = await SeriesAsync(id);
        Assert.Equal(2, series.Count);
        Assert.Equal(Now, series[0].CompletedAt);
        var next = series[1];
        Assert.Null(next.CompletedAt);
        Assert.Equal(new DateOnly(2026, 12, 21), next.DueDate);
        Assert.Equal(("Oil change", "5W-30", TaskPriority.High), (next.Title, next.Notes, next.Priority));
        Assert.Equal((RepeatUnit.Week, 2, RepeatFrom.DueDate), (next.RepeatUnit, next.RepeatEvery, next.RepeatFrom));
        Assert.Equal(id, next.PreviousTaskId);
    }

    [Fact]
    public async Task Movable_task_is_next_due_counted_from_the_day_it_was_done()
    {
        var id = await AddTaskAsync(t =>
        {
            t.DueDate = new DateOnly(2026, 10, 1);
            t.RepeatUnit = RepeatUnit.Month;
            t.RepeatEvery = 3;
            t.RepeatFrom = RepeatFrom.Completion;
        });

        await Service().ToggleCompleteAsync(id);

        Assert.Equal(new DateOnly(2027, 3, 9), (await SeriesAsync(id))[1].DueDate);
    }

    [Fact]
    public async Task Marking_it_not_done_again_removes_the_open_next_one()
    {
        var id = await AddTaskAsync(t =>
        {
            t.DueDate = new DateOnly(2026, 12, 7);
            t.RepeatUnit = RepeatUnit.Day;
        });
        var service = Service();

        await service.ToggleCompleteAsync(id);
        await service.ToggleCompleteAsync(id);

        var series = Assert.Single(await SeriesAsync(id));
        Assert.Null(series.CompletedAt);
    }

    [Fact]
    public async Task Marking_it_not_done_keeps_a_next_one_that_was_already_done()
    {
        var id = await AddTaskAsync(t =>
        {
            t.DueDate = new DateOnly(2026, 12, 7);
            t.RepeatUnit = RepeatUnit.Day;
        });
        var service = Service();

        await service.ToggleCompleteAsync(id);
        var nextId = (await SeriesAsync(id))[1].Id;
        await service.ToggleCompleteAsync(nextId);
        await service.ToggleCompleteAsync(id);

        var series = await SeriesAsync(id);
        Assert.Equal(3, series.Count);
        Assert.Null(series[0].CompletedAt);
        Assert.NotNull(series[1].CompletedAt);
    }

    [Fact]
    public async Task Non_repeating_task_adds_nothing()
    {
        var id = await AddTaskAsync(t => t.DueDate = new DateOnly(2026, 12, 7));

        await Service().ToggleCompleteAsync(id);

        Assert.NotNull(Assert.Single(await SeriesAsync(id)).CompletedAt);
    }

    [Fact]
    public async Task Monthly_series_keeps_its_day_through_short_months_until_the_date_is_moved()
    {
        var projectId = await factory.WithDbAsync(async db =>
        {
            var project = new Project { Name = $"Bills {Guid.NewGuid():N}", AreaId = 1 };
            db.Projects.Add(project);
            await db.SaveChangesAsync();
            return project.Id;
        });
        var service = Service();
        await service.SaveAsync(new ProjectTask
        {
            ProjectId = projectId,
            Title = "Rent",
            DueDate = new DateOnly(2027, 1, 31),
            RepeatUnit = RepeatUnit.Month,
        });
        var rent = await factory.WithDbAsync(db => db.Tasks.AsNoTracking().SingleAsync(t => t.ProjectId == projectId));
        Assert.Equal(31, rent.RepeatAnchorDay);

        // Editing the title alone keeps the day; moving the date moves the series.
        await service.SaveAsync(new ProjectTask
        {
            Id = rent.Id,
            ProjectId = projectId,
            Title = "Rent!",
            DueDate = rent.DueDate,
            RepeatUnit = RepeatUnit.Month,
            RepeatEvery = 1,
        });
        Assert.Equal(31, await factory.WithDbAsync(db => db.Tasks.Where(t => t.Id == rent.Id).Select(t => t.RepeatAnchorDay).SingleAsync()));

        await service.SaveAsync(new ProjectTask
        {
            Id = rent.Id,
            ProjectId = projectId,
            Title = "Rent!",
            DueDate = new DateOnly(2027, 1, 15),
            RepeatUnit = RepeatUnit.Month,
            RepeatEvery = 1,
        });
        Assert.Equal(15, await factory.WithDbAsync(db => db.Tasks.Where(t => t.Id == rent.Id).Select(t => t.RepeatAnchorDay).SingleAsync()));
    }

    [Fact]
    public async Task Anchor_day_carries_to_the_next_occurrence()
    {
        // Feb 28 standing in for the 31st: done early, next is Mar 31.
        var id = await AddTaskAsync(t =>
        {
            t.DueDate = new DateOnly(2027, 2, 28);
            t.RepeatUnit = RepeatUnit.Month;
            t.RepeatAnchorDay = 31;
        });

        await Service().ToggleCompleteAsync(id);

        var next = (await SeriesAsync(id))[1];
        Assert.Equal(new DateOnly(2027, 3, 31), next.DueDate);
        Assert.Equal(31, next.RepeatAnchorDay);
    }

    [Fact]
    public async Task Task_lists_show_how_a_task_repeats()
    {
        var id = await AddTaskAsync(t =>
        {
            t.Title = "Rotate tires";
            t.DueDate = new DateOnly(2026, 12, 20);
            t.RepeatUnit = RepeatUnit.Month;
            t.RepeatEvery = 6;
            t.RepeatFrom = RepeatFrom.Completion;
        });
        var projectId = await factory.WithDbAsync(db => db.Tasks.Where(t => t.Id == id).Select(t => t.ProjectId).SingleAsync());
        var client = factory.CreateClientAs(AppFactory.AllowedUserId);

        Assert.Contains("Every 6 months after completion", await client.GetStringAsync($"/projects/{projectId}"));
        Assert.Contains("Every 6 months after completion", await client.GetStringAsync("/tasks"));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
