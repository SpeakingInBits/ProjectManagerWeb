using Bunit;
using ProjectManagerWeb.Components.Shared;
using ProjectManagerWeb.Data;

namespace ProjectManagerWeb.Tests.Components;

/// <summary>The task form's repeat fields, rendered without a browser.</summary>
public class TaskEditorTests : BunitContext
{
    private ProjectTask? saved;

    private IRenderedComponent<TaskEditor> RenderEditor(ProjectTask model) =>
        Render<TaskEditor>(ps => ps
            .Add(p => p.Model, model)
            .Add(p => p.OnSave, (ProjectTask task) => saved = task));

    [Fact]
    public void New_task_does_not_repeat_and_hides_the_repeat_details()
    {
        var editor = RenderEditor(new ProjectTask { ProjectId = 1 });

        Assert.Equal("", editor.Find("#task-repeat").GetAttribute("value") ?? "");
        Assert.Empty(editor.FindAll("#task-repeat-every"));
        Assert.Empty(editor.FindAll("#task-repeat-from"));
    }

    [Fact]
    public void Choosing_a_unit_shows_every_and_counted_from_with_a_summary()
    {
        var editor = RenderEditor(new ProjectTask { ProjectId = 1 });

        editor.Find("#task-repeat").Change("Month");

        Assert.NotNull(editor.Find("#task-repeat-every"));
        Assert.NotNull(editor.Find("#task-repeat-from"));
        Assert.Contains("Every month.", editor.Find(".form-text").TextContent);
    }

    [Fact]
    public void Summary_follows_every_and_counted_from()
    {
        var editor = RenderEditor(new ProjectTask { ProjectId = 1 });

        editor.Find("#task-repeat").Change("Month");
        editor.Find("#task-repeat-every").Change("3");
        editor.Find("#task-repeat-from").Change(nameof(RepeatFrom.Completion));

        Assert.Contains("Every 3 months after completion.", editor.Find(".form-text").TextContent);
    }

    [Fact]
    public void Choosing_doesnt_repeat_hides_the_details_again()
    {
        var editor = RenderEditor(new ProjectTask { ProjectId = 1, RepeatUnit = RepeatUnit.Week });
        Assert.NotNull(editor.Find("#task-repeat-every"));

        editor.Find("#task-repeat").Change("");

        Assert.Empty(editor.FindAll("#task-repeat-every"));
    }

    [Fact]
    public void Saving_sends_the_chosen_rule()
    {
        var editor = RenderEditor(new ProjectTask { ProjectId = 1 });

        editor.Find("#task-title").Change("Oil change");
        editor.Find("#task-repeat").Change("Month");
        editor.Find("#task-repeat-every").Change("3");
        editor.Find("#task-repeat-from").Change(nameof(RepeatFrom.Completion));
        editor.Find("form").Submit();

        Assert.NotNull(saved);
        Assert.Equal("Oil change", saved.Title);
        Assert.Equal((RepeatUnit.Month, 3, RepeatFrom.Completion), (saved.RepeatUnit, saved.RepeatEvery, saved.RepeatFrom));
    }

    [Fact]
    public void Prep_step_asks_for_days_before_instead_of_a_date_or_repeat()
    {
        var editor = Render<TaskEditor>(ps => ps
            .Add(p => p.Model, new ProjectTask { ProjectId = 1, ParentTaskId = 9, PrepDaysBefore = 20 })
            .Add(p => p.ParentTitle, "Change the furnace filter")
            .Add(p => p.OnSave, (ProjectTask task) => saved = task));

        Assert.Contains("New prep step", editor.Find("h2").TextContent);
        Assert.Contains("for Change the furnace filter", editor.Find("h2").TextContent);
        Assert.Equal("20", editor.Find("#task-prep-days").GetAttribute("value"));
        Assert.Empty(editor.FindAll("#task-due"));
        Assert.Empty(editor.FindAll("#task-repeat"));
        Assert.Contains("Due 20 days before the task", editor.Find(".form-text").TextContent);

        editor.Find("#task-title").Change("Order a filter");
        editor.Find("#task-prep-days").Change("14");
        editor.Find("form").Submit();

        Assert.Equal(("Order a filter", 14, 9), (saved!.Title, saved.PrepDaysBefore, saved.ParentTaskId));
    }

    [Fact]
    public void Editing_a_repeating_task_shows_its_rule()
    {
        var editor = RenderEditor(new ProjectTask
        {
            Id = 5,
            ProjectId = 1,
            Title = "Registration",
            RepeatUnit = RepeatUnit.Year,
            RepeatEvery = 1,
            RepeatFrom = RepeatFrom.DueDate,
        });

        Assert.Equal("Year", editor.Find("#task-repeat").GetAttribute("value"));
        Assert.Equal("1", editor.Find("#task-repeat-every").GetAttribute("value"));
        Assert.Contains("Every year.", editor.Find(".form-text").TextContent);
    }
}
