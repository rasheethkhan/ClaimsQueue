using System.Data;
using ClaimsQueue.Api.Data;
using ClaimsQueue.Api.Domain;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ClaimsQueue.Api.Services;

public class QueueService
{
    private readonly AppDbContext _db;
    private readonly TimeSpan _lockDuration;

    public QueueService(AppDbContext db, IConfiguration config)
    {
        _db = db;
        var minutes = config.GetValue<int?>("QueueSettings:LockDurationMinutes") ?? 15;
        _lockDuration = TimeSpan.FromMinutes(minutes);
    }

    public async Task<PagedResult<ReviewTaskDto>> GetQueueTasksAsync(int queueId, int page = 1, int pageSize = 50)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);

        var query = _db.ReviewTasks
            .AsNoTracking()
            .Where(t => t.QueueId == queueId && t.Status == "Open")
            .OrderByDescending(t => t.Priority)
            .ThenBy(t => t.DueDate)
            .ThenBy(t => t.ClaimNumber);

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .Select(t => new ReviewTaskDto(
                t.TaskId, t.ClaimNumber, t.QueueName, t.Priority,
                t.DueDate, t.AssignedTo, t.AssignedBy, t.LockedBy, t.LockedOn, t.LockExpiresAt))
            .ToListAsync();

        var hasMore = items.Count > pageSize;
        if (hasMore) items.RemoveAt(items.Count - 1);

        return new PagedResult<ReviewTaskDto>(items, page, pageSize, hasMore);
    }

    public async Task<ReviewTaskDto?> GetNextClaimAsync(int queueId, string userId)
    {
        var now = DateTime.UtcNow;

        return await _db.ReviewTasks
            .AsNoTracking()
            .Where(t => t.QueueId == queueId
                        && t.Status == "Open"
                        && (t.LockedBy == null || t.LockExpiresAt <= now || t.LockedBy == userId)
                        && (t.AssignedTo == null || t.AssignedTo == userId))
            .OrderByDescending(t => t.AssignedTo == userId ? 1 : 0)
            .ThenByDescending(t => t.Priority)
            .ThenBy(t => t.DueDate)
            .ThenBy(t => t.ClaimNumber)
            .Select(t => new ReviewTaskDto(
                t.TaskId, t.ClaimNumber, t.QueueName, t.Priority,
                t.DueDate, t.AssignedTo, t.AssignedBy, t.LockedBy, t.LockedOn, t.LockExpiresAt))
            .FirstOrDefaultAsync();
    }

    public async Task<(bool Success, int StatusCode, string Message, ReviewTaskDto? Task)> AcquireLockAsync(long taskId, string userId)
    {
        var now = DateTime.UtcNow;
        var expiresAt = now.Add(_lockDuration);
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync();

        const string sql = @"
            UPDATE dbo.review_task
            SET locked_by = @UserId,
                locked_on = CASE WHEN locked_by = @UserId AND lock_expires_at > @Now THEN locked_on ELSE @Now END,
                lock_expires_at = @ExpiresAt,
                first_reviewed_at = COALESCE(first_reviewed_at, @Now)
            OUTPUT INSERTED.task_id AS TaskId,
                   INSERTED.claim_number AS ClaimNumber,
                   INSERTED.queue_name AS Queue,
                   INSERTED.priority AS Priority,
                   INSERTED.due_date AS DueDate,
                   INSERTED.assigned_to AS AssignedTo,
                   INSERTED.assigned_by AS AssignedBy,
                   INSERTED.locked_by AS LockedBy,
                   INSERTED.locked_on AS LockedOn,
                   INSERTED.lock_expires_at AS LockExpiresAt,
                   INSERTED.claim_id AS ClaimId,
                   INSERTED.queue_id AS QueueId
            WHERE task_id = @TaskId
              AND status = 'Open'
              AND (locked_by IS NULL OR lock_expires_at <= @Now OR locked_by = @UserId);";

        var lockedRow = await conn.QueryFirstOrDefaultAsync<dynamic>(sql, new
        {
            TaskId = taskId,
            UserId = userId,
            Now = now,
            ExpiresAt = expiresAt
        });

        if (lockedRow == null)
        {
            var existing = await _db.ReviewTasks.AsNoTracking().FirstOrDefaultAsync(t => t.TaskId == taskId);
            if (existing == null || existing.Status != "Open")
                return (false, 404, "Task not found or already closed.", null);

            return (false, 409, $"Task is currently locked by {existing.LockedBy} until {existing.LockExpiresAt:O}.", null);
        }

        await conn.ExecuteAsync(@"
            INSERT INTO dbo.task_event (task_id, claim_id, queue_id, user_id, event_type, occurred_at)
            VALUES (@TaskId, @ClaimId, @QueueId, @UserId, 'Locked', @Now);",
            new { TaskId = (long)lockedRow.TaskId, ClaimId = (long)lockedRow.ClaimId, QueueId = (int)lockedRow.QueueId, UserId = userId, Now = now });

        var dto = new ReviewTaskDto(
            lockedRow.TaskId, lockedRow.ClaimNumber, lockedRow.Queue, lockedRow.Priority,
            lockedRow.DueDate, lockedRow.AssignedTo, lockedRow.AssignedBy, lockedRow.LockedBy,
            lockedRow.LockedOn, lockedRow.LockExpiresAt);

        return (true, 200, "Lock acquired.", dto);
    }

    public async Task<(bool Success, int StatusCode, string Message)> ReleaseLockAsync(long taskId, string userId)
    {
        var now = DateTime.UtcNow;
        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync();

        const string sql = @"
            UPDATE dbo.review_task
            SET locked_by = NULL,
                locked_on = NULL,
                lock_expires_at = NULL
            OUTPUT DELETED.claim_id AS ClaimId, DELETED.queue_id AS QueueId, DELETED.locked_on AS LockedOn
            WHERE task_id = @TaskId
              AND status = 'Open'
              AND locked_by = @UserId;";

        var released = await conn.QueryFirstOrDefaultAsync<dynamic>(sql, new { TaskId = taskId, UserId = userId });
        if (released == null)
            return (false, 409, "Cannot release lock: task is not locked by you or is already closed.");

        int activeSec = released.LockedOn != null ? (int)Math.Max(0, (now - (DateTime)released.LockedOn).TotalSeconds) : 0;

        await conn.ExecuteAsync(@"
            INSERT INTO dbo.task_event (task_id, claim_id, queue_id, user_id, event_type, occurred_at, active_seconds)
            VALUES (@TaskId, @ClaimId, @QueueId, @UserId, 'Released', @Now, @ActiveSec);",
            new { TaskId = taskId, ClaimId = (long)released.ClaimId, QueueId = (int)released.QueueId, UserId = userId, Now = now, ActiveSec = activeSec });

        return (true, 200, "Lock released.");
    }

    public async Task<(bool Success, int StatusCode, string Message)> ForwardTaskAsync(long taskId, string callerUserId, string targetUserId)
    {
        var now = DateTime.UtcNow;
        var targetExists = await _db.AppUsers.AnyAsync(u => u.UserId == targetUserId);
        if (!targetExists)
            return (false, 400, $"Target user '{targetUserId}' does not exist.");

        var conn = _db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync();

        const string sql = @"
            UPDATE dbo.review_task
            SET assigned_to = @TargetUserId,
                assigned_by = @CallerUserId,
                locked_by = NULL,
                locked_on = NULL,
                lock_expires_at = NULL
            OUTPUT DELETED.claim_id AS ClaimId, DELETED.queue_id AS QueueId, DELETED.locked_on AS LockedOn
            WHERE task_id = @TaskId
              AND status = 'Open'
              AND (locked_by IS NULL OR lock_expires_at <= @Now OR locked_by = @CallerUserId);";

        var updated = await conn.QueryFirstOrDefaultAsync<dynamic>(sql, new
        {
            TaskId = taskId,
            CallerUserId = callerUserId,
            TargetUserId = targetUserId,
            Now = now
        });

        if (updated == null)
            return (false, 409, "Task is locked by another reviewer or already closed.");

        int activeSec = updated.LockedOn != null ? (int)Math.Max(0, (now - (DateTime)updated.LockedOn).TotalSeconds) : 0;

        await conn.ExecuteAsync(@"
            INSERT INTO dbo.task_event (task_id, claim_id, queue_id, user_id, event_type, occurred_at, active_seconds)
            VALUES (@TaskId, @ClaimId, @QueueId, @UserId, 'Forwarded', @Now, @ActiveSec);",
            new { TaskId = taskId, ClaimId = (long)updated.ClaimId, QueueId = (int)updated.QueueId, UserId = callerUserId, Now = now, ActiveSec = activeSec });

        return (true, 200, $"Task forwarded to {targetUserId}.");
    }

    public async Task<(bool Success, int StatusCode, string Message)> CompleteReviewAsync(long taskId, string userId, string outcome, string? note)
    {
        var validOutcomes = new[] { "Complete - Approve", "Complete - Partial Denial", "Complete - Deny", "Pend" };
        if (!validOutcomes.Contains(outcome))
            return (false, 400, "Invalid outcome. Allowed: Complete - Approve, Complete - Partial Denial, Complete - Deny, Pend.");

        var now = DateTime.UtcNow;
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var conn = _db.Database.GetDbConnection();
        var dbTx = tx.GetDbTransaction();

        const string closePrimarySql = @"
            UPDATE dbo.review_task
            SET status = 'Closed',
                closed_at = @Now,
                closed_by = @UserId,
                closure_type = @ClosureType,
                outcome = @Outcome,
                note = @Note,
                locked_by = NULL,
                locked_on = NULL,
                lock_expires_at = NULL
            OUTPUT DELETED.claim_id AS ClaimId,
                   DELETED.claim_number AS ClaimNumber,
                   DELETED.queue_id AS QueueId,
                   DELETED.priority AS Priority,
                   DELETED.due_date AS DueDate,
                   DELETED.locked_on AS LockedOn
            WHERE task_id = @TaskId
              AND status = 'Open'
              AND locked_by = @UserId
              AND lock_expires_at > @Now;";

        var closureType = outcome == "Pend" ? "Pended" : "Direct";
        var primary = await conn.QueryFirstOrDefaultAsync<dynamic>(closePrimarySql, new
        {
            TaskId = taskId,
            UserId = userId,
            Now = now,
            ClosureType = closureType,
            Outcome = outcome,
            Note = note
        }, transaction: dbTx);

        if (primary == null)
        {
            await tx.RollbackAsync();
            return (false, 409, "You must hold an active lock on this task to complete it.");
        }

        int activeSec = primary.LockedOn != null ? (int)Math.Max(0, (now - (DateTime)primary.LockedOn).TotalSeconds) : 0;

        await conn.ExecuteAsync(@"
            INSERT INTO dbo.task_event (task_id, claim_id, queue_id, user_id, event_type, occurred_at, active_seconds)
            VALUES (@TaskId, @ClaimId, @QueueId, @UserId, @EventType, @Now, @ActiveSec);",
            new
            {
                TaskId = taskId,
                ClaimId = (long)primary.ClaimId,
                QueueId = (int)primary.QueueId,
                UserId = userId,
                EventType = outcome == "Pend" ? "Pended" : "Completed",
                Now = now,
                ActiveSec = activeSec
            }, transaction: dbTx);

        if (outcome == "Complete - Deny")
        {
            const string cascadeSql = @"
                UPDATE dbo.review_task
                SET status = 'Closed',
                    closed_at = @Now,
                    closed_by = @UserId,
                    closure_type = 'CascadeDeny',
                    outcome = 'Complete - Deny (Cascade)',
                    note = @Note,
                    locked_by = NULL,
                    locked_on = NULL,
                    lock_expires_at = NULL
                OUTPUT INSERTED.task_id AS TaskId, INSERTED.queue_id AS QueueId
                WHERE claim_id = @ClaimId
                  AND task_id <> @TaskId
                  AND status = 'Open';";

            var siblings = await conn.QueryAsync<dynamic>(cascadeSql, new
            {
                ClaimId = (long)primary.ClaimId,
                TaskId = taskId,
                UserId = userId,
                Now = now,
                Note = $"Auto-closed due to denial on task {taskId}."
            }, transaction: dbTx);

            foreach (var sib in siblings)
            {
                await conn.ExecuteAsync(@"
                    INSERT INTO dbo.task_event (task_id, claim_id, queue_id, user_id, event_type, occurred_at, active_seconds)
                    VALUES (@TaskId, @ClaimId, @QueueId, @UserId, 'CascadeClosed', @Now, 0);",
                    new { TaskId = (long)sib.TaskId, ClaimId = (long)primary.ClaimId, QueueId = (int)sib.QueueId, UserId = userId, Now = now },
                    transaction: dbTx);
            }
        }
        else if (outcome == "Pend")
        {
            var pendQueue = await conn.QueryFirstOrDefaultAsync<dynamic>(
                "SELECT TOP 1 queue_id AS QueueId, queue_name AS QueueName FROM dbo.queue WHERE queue_name = 'Pend';",
                transaction: dbTx);

            if (pendQueue == null)
            {
                await tx.RollbackAsync();
                return (false, 500, "Pend queue is not configured in dbo.queue.");
            }

            await conn.ExecuteAsync(@"
                INSERT INTO dbo.review_task (claim_id, claim_number, queue_id, queue_name, priority, due_date, status, assigned_by, created_at)
                VALUES (@ClaimId, @ClaimNumber, @QueueId, @QueueName, @Priority, @DueDate, 'Open', @UserId, @Now);",
                new
                {
                    ClaimId = (long)primary.ClaimId,
                    ClaimNumber = (string)primary.ClaimNumber,
                    QueueId = (int)pendQueue.QueueId,
                    QueueName = (string)pendQueue.QueueName,
                    Priority = (int)primary.Priority,
                    DueDate = (DateTime)primary.DueDate,
                    UserId = userId,
                    Now = now
                }, transaction: dbTx);
        }

        await tx.CommitAsync();
        return (true, 200, $"Review completed with outcome '{outcome}'.");
    }
}