using Microsoft.EntityFrameworkCore;
using ProjectManagerWeb.Data;

namespace ProjectManagerWeb.Services;

/// <summary>
/// Task changes shared by the dashboard, the task list and the project page.
/// </summary>
public class ProjectTaskService(IDbContextFactory<AppDbContext> dbFactory, TimeProvider timeProvider)
{
    public async Task ToggleCompleteAsync(int taskId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var task = await db.Tasks.FindAsync(taskId);
        if (task is null)
        {
            return;
        }

        task.CompletedAt = task.CompletedAt is null ? timeProvider.GetUtcNow() : null;
        await db.SaveChangesAsync();
    }

    public async Task SaveAsync(ProjectTask task)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        if (task.Id == 0)
        {
            db.Tasks.Add(new ProjectTask
            {
                ProjectId = task.ProjectId,
                Title = task.Title.Trim(),
                Notes = NullIfBlank(task.Notes),
                Priority = task.Priority,
                DueDate = task.DueDate,
            });
        }
        else
        {
            var existing = await db.Tasks.FindAsync(task.Id)
                ?? throw new InvalidOperationException($"Task {task.Id} no longer exists.");
            existing.Title = task.Title.Trim();
            existing.Notes = NullIfBlank(task.Notes);
            existing.Priority = task.Priority;
            existing.DueDate = task.DueDate;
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

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
