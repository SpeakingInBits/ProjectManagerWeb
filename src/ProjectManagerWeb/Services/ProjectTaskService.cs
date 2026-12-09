using Microsoft.EntityFrameworkCore;
using ProjectManagerWeb.Data;
using ProjectManagerWeb.Domain;

namespace ProjectManagerWeb.Services;

/// <summary>
/// Task changes shared by the dashboard, the task list and the project page.
/// </summary>
public class ProjectTaskService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider timeProvider, AppClock clock)
{
    /// <summary>
    /// Marks the task done, or not done again. Completing a repeating task keeps it as
    /// history and adds the next occurrence; marking it not done again removes that
    /// occurrence while it's still open.
    /// </summary>
    public async Task ToggleCompleteAsync(int taskId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var task = await db.Tasks.FindAsync(taskId);
        if (task is null)
        {
            return;
        }

        if (task.CompletedAt is null)
        {
            task.CompletedAt = timeProvider.GetUtcNow();
            if (task.RepeatUnit is { } unit)
            {
                db.Tasks.Add(NextOccurrence(task, unit));
            }
        }
        else
        {
            task.CompletedAt = null;
            var next = await db.Tasks.Where(t => t.PreviousTaskId == task.Id && t.CompletedAt == null).ToListAsync();
            db.Tasks.RemoveRange(next);
        }

        await db.SaveChangesAsync();
    }

    public async Task SaveAsync(ProjectTask task)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var target = task.Id == 0
            ? db.Tasks.Add(new ProjectTask { ProjectId = task.ProjectId }).Entity
            : await db.Tasks.FindAsync(task.Id) ?? throw new InvalidOperationException($"Task {task.Id} no longer exists.");

        // A monthly or yearly series falls on its due date's day. Moving the due date
        // moves the series; leaving it alone keeps the day (e.g. the 31st on Feb 28).
        var dueDateMoved = target.DueDate != task.DueDate;

        target.Title = task.Title.Trim();
        target.Notes = NullIfBlank(task.Notes);
        target.Priority = task.Priority;
        target.DueDate = task.DueDate;
        target.RepeatUnit = task.RepeatUnit;
        target.RepeatEvery = Math.Clamp(task.RepeatEvery, 1, Recurrence.MaxEvery);
        target.RepeatFrom = task.RepeatFrom;
        if (task.RepeatUnit is null || task.DueDate is null)
        {
            target.RepeatAnchorDay = null;
        }
        else if (dueDateMoved || target.RepeatAnchorDay is null)
        {
            target.RepeatAnchorDay = task.DueDate.Value.Day;
        }

        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int taskId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Tasks.Where(t => t.Id == taskId).ExecuteDeleteAsync();
    }

    /// <summary>Open tasks first by due date (no date last), then by priority.</summary>
    public static IEnumerable<ProjectTask> InWorkOrder(IEnumerable<ProjectTask> tasks) =>
        tasks.OrderBy(t => t.DueDate is null)
            .ThenBy(t => t.DueDate)
            .ThenByDescending(t => t.Priority)
            .ThenBy(t => t.Title);

    private ProjectTask NextOccurrence(ProjectTask task, RepeatUnit unit)
    {
        var dueDate = Recurrence.NextDueDate(unit, task.RepeatEvery, task.RepeatFrom, task.DueDate, task.RepeatAnchorDay, clock.Today);
        return new ProjectTask
        {
            ProjectId = task.ProjectId,
            Title = task.Title,
            Notes = task.Notes,
            Priority = task.Priority,
            DueDate = dueDate,
            RepeatUnit = unit,
            RepeatEvery = task.RepeatEvery,
            RepeatFrom = task.RepeatFrom,
            RepeatAnchorDay = task.RepeatAnchorDay ?? task.DueDate?.Day ?? dueDate.Day,
            PreviousTaskId = task.Id,
        };
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
