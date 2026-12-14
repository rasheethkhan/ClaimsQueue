using ClaimsQueue.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace ClaimsQueue.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<QueueEntity> Queues => Set<QueueEntity>();
    public DbSet<ClaimEntity> Claims => Set<ClaimEntity>();
    public DbSet<AppUserEntity> AppUsers => Set<AppUserEntity>();
    public DbSet<UserSessionEntity> UserSessions => Set<UserSessionEntity>();
    public DbSet<ReviewTaskEntity> ReviewTasks => Set<ReviewTaskEntity>();
    public DbSet<TaskEventEntity> TaskEvents => Set<TaskEventEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReviewTaskEntity>()
            .HasIndex(t => new { t.QueueId, t.Status, t.AssignedTo, t.Priority, t.DueDate, t.ClaimNumber })
            .HasDatabaseName("IX_ReviewTask_QueueSelection");

        modelBuilder.Entity<ReviewTaskEntity>()
            .HasIndex(t => new { t.ClaimId, t.Status })
            .HasDatabaseName("IX_ReviewTask_ClaimId_Status");

        modelBuilder.Entity<ReviewTaskEntity>()
            .HasIndex(t => new { t.Status, t.ClosedAt, t.ClosedBy })
            .HasDatabaseName("IX_ReviewTask_Reporting");

        modelBuilder.Entity<TaskEventEntity>()
            .HasIndex(e => new { e.UserId, e.OccurredAt, e.EventType })
            .HasDatabaseName("IX_TaskEvent_UserMetrics");
    }
}
