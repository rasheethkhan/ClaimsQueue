using ClaimsQueue.Api.Data;
using ClaimsQueue.Api.Domain;
using ClaimsQueue.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ClaimsQueue.Tests;

public class QueueConcurrencyTests : IAsyncLifetime
{
    private const string TestConnString = "Server=localhost;Database=ClaimsQueueTestDb;Trusted_Connection=True;TrustServerCertificate=True;";
    private AppDbContext _setupContext = null!;
    private IConfiguration _config = null!;

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(TestConnString).Options;
        _setupContext = new AppDbContext(options);
        await _setupContext.Database.EnsureDeletedAsync();
        await _setupContext.Database.EnsureCreatedAsync();

        _config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["QueueSettings:LockDurationMinutes"] = "15" })
            .Build();

        _setupContext.Queues.Add(new QueueEntity { QueueId = 1, QueueName = "Duplicate Check" });
        _setupContext.AppUsers.AddRange(
            new AppUserEntity { UserId = "ereyes", DisplayName = "E. Reyes", Role = "Reviewer" },
            new AppUserEntity { UserId = "jchen", DisplayName = "J. Chen", Role = "Reviewer" }
        );
        await _setupContext.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _setupContext.DisposeAsync();

    private QueueService CreateService()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(TestConnString).Options;
        return new QueueService(new AppDbContext(options), _config);
    }

    [Fact]
    public async Task GetNextClaim_FollowsPriorityRules_AndSkipsActiveLocks()
    {
        var now = DateTime.UtcNow;
        _setupContext.ReviewTasks.AddRange(
            new ReviewTaskEntity { ClaimId = 10, ClaimNumber = "CLM-001", QueueId = 1, QueueName = "Duplicate Check", Priority = 10, DueDate = now.AddHours(1), Status = "Open", LockedBy = "jchen", LockedOn = now, LockExpiresAt = now.AddMinutes(10), CreatedAt = now },
            new ReviewTaskEntity { ClaimId = 11, ClaimNumber = "CLM-002", QueueId = 1, QueueName = "Duplicate Check", Priority = 5, DueDate = now.AddHours(5), Status = "Open", CreatedAt = now },
            new ReviewTaskEntity { ClaimId = 12, ClaimNumber = "CLM-003", QueueId = 1, QueueName = "Duplicate Check", Priority = 1, DueDate = now.AddHours(10), Status = "Open", AssignedTo = "ereyes", CreatedAt = now }
        );
        await _setupContext.SaveChangesAsync();

        var svc = CreateService();
        var next = await svc.GetNextClaimAsync(1, "ereyes");

        Assert.NotNull(next);
        Assert.Equal("CLM-003", next.ClaimNumber);
    }

    [Fact]
    public async Task ConcurrentReviewCalls_ExactlyOneWins_LoserGets409Conflict()
    {
        var now = DateTime.UtcNow;
        var task = new ReviewTaskEntity
        {
            ClaimId = 99,
            ClaimNumber = "CLM-RACE",
            QueueId = 1,
            QueueName = "Duplicate Check",
            Priority = 5,
            DueDate = now.AddHours(2),
            Status = "Open",
            CreatedAt = now
        };
        _setupContext.ReviewTasks.Add(task);
        await _setupContext.SaveChangesAsync();

        var svc1 = CreateService();
        var svc2 = CreateService();

        var call1 = svc1.AcquireLockAsync(task.TaskId, "ereyes");
        var call2 = svc2.AcquireLockAsync(task.TaskId, "jchen");

        var results = await Task.WhenAll(call1, call2);

        Assert.Single(results, r => r.Success && r.StatusCode == 200);
        Assert.Single(results, r => !r.Success && r.StatusCode == 409);
    }
}
