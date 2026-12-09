using Bunit;
using ProjectManagerWeb.Components.Shared;
using ProjectManagerWeb.Data;

namespace ProjectManagerWeb.Tests.Components;

/// <summary>The repeat badge and the done checkbox in task lists.</summary>
public class TaskListTests : BunitContext
{
    private static readonly DateOnly Today = new(2026, 12, 9);

    private IRenderedComponent<TaskList> RenderList(IReadOnlyList<ProjectTask> tasks, Action<ProjectTask>? onToggle = null) =>
        Render<TaskList>(ps => ps
            .Add(p => p.Tasks, tasks)
            .Add(p => p.Today, Today)
            .Add(p => p.OnToggleComplete, (ProjectTask task) => onToggle?.Invoke(task)));

    [Fact]
    public void Repeating_task_shows_its_rule()
    {
        var list = RenderList([new ProjectTask { Id = 1, Title = "Rotate tires", RepeatUnit = RepeatUnit.Month, RepeatEvery = 6, RepeatFrom = RepeatFrom.Completion }]);

        Assert.Contains("↻ Every 6 months after completion", list.Find(".list-group-item").TextContent);
    }

    [Fact]
    public void One_off_task_has_no_repeat_badge()
    {
        var list = RenderList([new ProjectTask { Id = 1, Title = "Fix the gate" }]);

        Assert.DoesNotContain("↻", list.Markup);
    }

    [Fact]
    public void Nesting_lists_prep_steps_under_their_task_with_add_prep_only_on_tasks()
    {
        var filter = new ProjectTask { Id = 1, Title = "Change the furnace filter", DueDate = Today.AddDays(20) };
        var gutters = new ProjectTask { Id = 2, Title = "Clean the gutters", DueDate = Today.AddDays(5) };
        var order = new ProjectTask { Id = 3, Title = "Order a filter", ParentTaskId = 1, ParentTask = filter, PrepDaysBefore = 20, DueDate = Today };
        var list = Render<TaskList>(ps => ps
            .Add(p => p.Tasks, [order, gutters, filter]) // work order: the prep step is due first
            .Add(p => p.Today, Today)
            .Add(p => p.NestPrepSteps, true)
            .Add(p => p.OnAddPrep, (ProjectTask _) => { }));

        var rows = list.FindAll(".list-group-item");
        Assert.Equal(["Clean the gutters", "Change the furnace filter", "Order a filter"],
            rows.Select(r => r.QuerySelector("span")!.TextContent));
        Assert.Contains("ps-5", rows[2].ClassName);
        Assert.Contains("Prep · 20 days before", rows[2].TextContent);
        Assert.DoesNotContain("Prep for", rows[2].TextContent);
        Assert.Contains("Add prep", rows[1].TextContent);
        Assert.DoesNotContain("Add prep", rows[2].TextContent);
    }

    [Fact]
    public void Without_nesting_a_prep_step_names_its_task()
    {
        var filter = new ProjectTask { Id = 1, Title = "Change the furnace filter" };
        var list = RenderList([new ProjectTask { Id = 3, Title = "Order a filter", ParentTaskId = 1, ParentTask = filter, PrepDaysBefore = 1 }]);

        Assert.Contains("Prep for: Change the furnace filter", list.Markup);
        Assert.Contains("Prep · 1 day before", list.Markup);
    }

    [Fact]
    public void Checking_a_task_reports_which_one()
    {
        ProjectTask? toggled = null;
        var tasks = new[]
        {
            new ProjectTask { Id = 1, Title = "First" },
            new ProjectTask { Id = 2, Title = "Second", RepeatUnit = RepeatUnit.Week },
        };
        var list = RenderList(tasks, t => toggled = t);

        list.FindAll("input[type=checkbox]")[1].Change(true);

        Assert.Equal(2, toggled?.Id);
    }
}
