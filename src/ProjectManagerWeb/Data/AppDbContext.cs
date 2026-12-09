using Microsoft.EntityFrameworkCore;

namespace ProjectManagerWeb.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Area> Areas => Set<Area>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectTask> Tasks => Set<ProjectTask>();
    public DbSet<RepoSnapshot> RepoSnapshots => Set<RepoSnapshot>();
    public DbSet<RepoItem> RepoItems => Set<RepoItem>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();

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

        foreach (var entry in ChangeTracker.Entries<Campaign>().Where(e => e.State == EntityState.Added))
        {
            entry.Entity.CreatedAt = now;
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
            project.Property(p => p.SecretsStorageOverride).HasConversion<string>().HasMaxLength(30);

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
            task.Property(t => t.RepeatUnit).HasConversion<string>().HasMaxLength(20);
            task.Property(t => t.RepeatFrom).HasConversion<string>().HasMaxLength(20);

            // A plain column, not a foreign key: deleting an occurrence must not be blocked
            // by, or cascade to, the one after it.
            task.HasIndex(t => t.PreviousTaskId);

            // No database cascade (SQL Server refuses a second cascade path into Tasks
            // besides the project's); ProjectTaskService deletes a task's prep steps with it.
            task.HasOne(t => t.ParentTask)
                .WithMany(t => t.PrepSteps)
                .HasForeignKey(t => t.ParentTaskId)
                .OnDelete(DeleteBehavior.ClientCascade);

            task.HasOne(t => t.Project)
                .WithMany(p => p.Tasks)
                .HasForeignKey(t => t.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            task.HasIndex(t => new { t.CompletedAt, t.DueDate });

            // Deleting a campaign keeps its tasks' history; CampaignService removes open ones.
            task.HasOne(t => t.Campaign)
                .WithMany(c => c.Tasks)
                .HasForeignKey(t => t.CampaignId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Campaign>(campaign =>
        {
            campaign.Property(c => c.Kind).HasConversion<string>().HasMaxLength(30);
        });

        modelBuilder.Entity<RepoSnapshot>(snapshot =>
        {
            snapshot.HasKey(s => s.ProjectId);
            snapshot.Property(s => s.DefaultBranch).HasMaxLength(255);
            snapshot.Property(s => s.LastError).HasMaxLength(1000);
            snapshot.Property(s => s.BranchRules).HasMaxLength(1000);
            snapshot.Property(s => s.CiState).HasMaxLength(20);
            snapshot.Property(s => s.HealthNotes).HasMaxLength(2000);
            snapshot.Property(s => s.ScannedCommit).HasMaxLength(64);
            snapshot.Property(s => s.TargetFrameworks).HasMaxLength(500);
            snapshot.Property(s => s.SdkVersion).HasMaxLength(50);
            snapshot.Property(s => s.ScanNotes).HasMaxLength(2000);

            snapshot.HasOne(s => s.Project)
                .WithOne(p => p.RepoSnapshot)
                .HasForeignKey<RepoSnapshot>(s => s.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RepoItem>(item =>
        {
            item.Property(i => i.Kind).HasConversion<string>().HasMaxLength(20);
            item.Property(i => i.Title).HasMaxLength(1000);
            item.Property(i => i.Url).HasMaxLength(500);
            item.Property(i => i.Author).HasMaxLength(100);

            item.HasOne(i => i.Snapshot)
                .WithMany(s => s.Items)
                .HasForeignKey(i => i.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);

            item.HasIndex(i => new { i.ProjectId, i.Kind, i.Number }).IsUnique();
        });
    }
}
