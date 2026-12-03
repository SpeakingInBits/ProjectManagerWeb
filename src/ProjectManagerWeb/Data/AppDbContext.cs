using Microsoft.EntityFrameworkCore;

namespace ProjectManagerWeb.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Area> Areas => Set<Area>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectTask> Tasks => Set<ProjectTask>();

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTimes();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimes();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    private void StampTimes()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<Project>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }

        foreach (var entry in ChangeTracker.Entries<ProjectTask>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Area>(area =>
        {
            area.HasIndex(a => a.Name).IsUnique();

            area.HasData(
                new Area { Id = 1, Name = "Software", SortOrder = 1 },
                new Area { Id = 2, Name = "Car", SortOrder = 2 },
                new Area { Id = 3, Name = "Home", SortOrder = 3 });
        });

        modelBuilder.Entity<Project>(project =>
        {
            project.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);

            // An area can only be deleted once it has no projects.
            project.HasOne(p => p.Area)
                .WithMany(a => a.Projects)
                .HasForeignKey(p => p.AreaId)
                .OnDelete(DeleteBehavior.Restrict);

            project.HasIndex(p => new { p.GitHubOwner, p.GitHubRepo });
        });

        modelBuilder.Entity<ProjectTask>(task =>
        {
            task.ToTable("Tasks");
            task.Property(t => t.Priority).HasConversion<string>().HasMaxLength(20);

            task.HasOne(t => t.Project)
                .WithMany(p => p.Tasks)
                .HasForeignKey(t => t.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            task.HasIndex(t => new { t.CompletedAt, t.DueDate });
        });
    }
}
