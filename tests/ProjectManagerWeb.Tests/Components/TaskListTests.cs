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
