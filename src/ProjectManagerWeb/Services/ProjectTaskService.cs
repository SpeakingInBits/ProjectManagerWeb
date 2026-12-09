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
    /// Marks the task done, or not done again.
    /// <list type="bullet">
    /// <item>Completing a task also closes its open prep steps.</item>
    /// <item>Completing a repeating task keeps it as history and adds the next occurrence,
    /// with fresh prep steps.</item>
    /// <item>Marking it not done again reopens the prep steps it closed, and removes the next
    /// occurrence while nothing in it has been done.</item>
    /// </list>
    /// </summary>
    public async Task ToggleCompleteAsync(int taskId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var task = await db.Tasks.Include(t => t.PrepSteps).FirstOrDefaultAsync(t => t.Id == taskId);
        if (task is null)
        {
            return;
        }

        if (task.CompletedAt is null)
        {
            var now = timeProvider.GetUtcNow();
            task.CompletedAt = now;
            foreach (var prep in task.PrepSteps.Where(p => p.CompletedAt is null))
            {
                prep.CompletedAt = now;
            }

            if (task.RepeatUnit is { } unit)
            {
                db.Tasks.Add(NextOccurrence(task, unit));
            }
        }
        else
        {
            // Prep steps closed along with the task have its exact completion time.
            var completedAt = task.CompletedAt;
            task.CompletedAt = null;
            foreach (var prep in task.PrepSteps.Where(p => p.CompletedAt == completedAt))
            {
                prep.CompletedAt = null;
            }

            var next = await db.Tasks
                .Include(t => t.PrepSteps)
                .Where(t => t.PreviousTaskId == task.Id && t.CompletedAt == null)
                .ToListAsync();
            foreach (var occurrence in next.Where(t => t.PrepSteps.All(p => p.CompletedAt is null)))
            {
                db.Tasks.RemoveRange(occurrence.PrepSteps);
                db.Tasks.Remove(occurrence);
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Adds or updates a task. A task with <see cref="ProjectTask.ParentTaskId"/> set is a
    /// prep step: it joins its task's project, is due <see cref="ProjectTask.PrepDaysBefore"/>
    /// days before it, and doesn't repeat on its own.
    /// </summary>
    public async Task SaveAsync(ProjectTask task)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var target = task.Id == 0
            ? db.Tasks.Add(new ProjectTask { ProjectId = task.ProjectId, ParentTaskId = task.ParentTaskId }).Entity
            : await db.Tasks.FindAsync(task.Id) ?? throw new InvalidOperationException($"Task {task.Id} no longer exists.");

        target.Title = task.Title.Trim();
        target.Notes = NullIfBlank(task.Notes);
        target.Priority = task.Priority;

        if (target.ParentTaskId is { } parentId)
        {
            var parent = await db.Tasks.FindAsync(parentId)
                ?? throw new InvalidOperationException($"Task {parentId} no longer exists.");
            if (parent.ParentTaskId is not null)
            {
                throw new InvalidOperationException("A prep step can't have prep steps of its own.");
            }

            target.ProjectId = parent.ProjectId;
            target.PrepDaysBefore = Math.Clamp(task.PrepDaysBefore, 0, ProjectTask.MaxPrepDaysBefore);
            target.DueDate = ProjectTask.PrepDueDate(parent.DueDate, target.PrepDaysBefore);
            target.RepeatUnit = null;
            target.RepeatAnchorDay = null;
            await db.SaveChangesAsync();
            return;
        }

        // A monthly or yearly series falls on its due date's day. Moving the due date
        // moves the series; leaving it alone keeps the day (e.g. the 31st on Feb 28).
        var dueDateMoved = target.DueDate != task.DueDate;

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

        // Open prep steps move with their task.
        if (dueDateMoved && target.Id != 0)
        {
            var openPrep = await db.Tasks.Where(t => t.ParentTaskId == target.Id && t.CompletedAt == null).ToListAsync();
            foreach (var prep in openPrep)
            {
                prep.DueDate = ProjectTask.PrepDueDate(target.DueDate, prep.PrepDaysBefore);
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Deletes the task and its prep steps.</summary>
    public async Task DeleteAsync(int taskId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.Tasks.Where(t => t.ParentTaskId == taskId).ExecuteDeleteAsync();
            await db.Tasks.Where(t => t.Id == taskId).ExecuteDeleteAsync();
            await transaction.CommitAsync();
        });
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
            PrepSteps = task.PrepSteps
                .OrderBy(p => p.Id)
                .Select(prep => new ProjectTask
                {
                    ProjectId = task.ProjectId,
                    Title = prep.Title,
                    Notes = prep.Notes,
                    Priority = prep.Priority,
                    PrepDaysBefore = prep.PrepDaysBefore,
                    DueDate = ProjectTask.PrepDueDate(dueDate, prep.PrepDaysBefore),
                })
                .ToList(),
        };
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
