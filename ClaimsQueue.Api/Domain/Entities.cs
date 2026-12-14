using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ClaimsQueue.Api.Domain;

[Table("queue", Schema = "dbo")]
public class QueueEntity
{
    [Key]
    [Column("queue_id")]
    public int QueueId { get; set; }

    [Column("queue_name")]
    public string QueueName { get; set; } = string.Empty;
}

[Table("claim", Schema = "dbo")]
public class ClaimEntity
{
    [Key]
    [Column("claim_id")]
    public long ClaimId { get; set; }

    [Column("claim_number")]
    public string ClaimNumber { get; set; } = string.Empty;
}

[Table("app_user", Schema = "dbo")]
public class AppUserEntity
{
    [Key]
    [Column("user_id")]
    public string UserId { get; set; } = string.Empty;

    [Column("display_name")]
    public string DisplayName { get; set; } = string.Empty;

    [Column("role")]
    public string Role { get; set; } = string.Empty; // "Supervisor" or "Reviewer"
}

[Table("user_session", Schema = "dbo")]
public class UserSessionEntity
{
    [Key]
    [Column("session_id")]
    public long SessionId { get; set; }

    [Column("user_id")]
    public string UserId { get; set; } = string.Empty;

    [Column("login_at")]
    public DateTime LoginAt { get; set; }

    [Column("logout_at")]
    public DateTime? LogoutAt { get; set; }
}

[Table("review_task", Schema = "dbo")]
public class ReviewTaskEntity
{
    [Key]
    [Column("task_id")]
    public long TaskId { get; set; }

    [Column("claim_id")]
    public long ClaimId { get; set; }

    [Column("claim_number")]
    public string ClaimNumber { get; set; } = string.Empty;

    [Column("queue_id")]
    public int QueueId { get; set; }

    [Column("queue_name")]
    public string QueueName { get; set; } = string.Empty;

    [Column("priority")]
    public int Priority { get; set; } // Higher number = higher priority

    [Column("due_date")]
    public DateTime DueDate { get; set; }

    [Column("status")]
    public string Status { get; set; } = "Open"; // Open, Closed

    [Column("assigned_to")]
    public string? AssignedTo { get; set; }

    [Column("assigned_by")]
    public string? AssignedBy { get; set; }

    [Column("locked_by")]
    public string? LockedBy { get; set; }

    [Column("locked_on")]
    public DateTime? LockedOn { get; set; }

    [Column("lock_expires_at")]
    public DateTime? LockExpiresAt { get; set; }

    [Column("created_at")]
    public DateTime CreatedAt { get; set; }

    [Column("first_reviewed_at")]
    public DateTime? FirstReviewedAt { get; set; }

    [Column("closed_at")]
    public DateTime? ClosedAt { get; set; }

    [Column("closed_by")]
    public string? ClosedBy { get; set; }

    [Column("closure_type")]
    public string? ClosureType { get; set; } // "Direct", "CascadeDeny", "Pended"

    [Column("outcome")]
    public string? Outcome { get; set; }

    [Column("note")]
    public string? Note { get; set; }
}

[Table("task_event", Schema = "dbo")]
public class TaskEventEntity
{
    [Key]
    [Column("event_id")]
    public long EventId { get; set; }

    [Column("task_id")]
    public long TaskId { get; set; }

    [Column("claim_id")]
    public long ClaimId { get; set; }

    [Column("queue_id")]
    public int QueueId { get; set; }

    [Column("user_id")]
    public string UserId { get; set; } = string.Empty;

    [Column("event_type")]
    public string EventType { get; set; } = string.Empty; // Locked, Released, Forwarded, Completed, Pended, CascadeClosed

    [Column("occurred_at")]
    public DateTime OccurredAt { get; set; }

    [Column("active_seconds")]
    public int? ActiveSeconds { get; set; }
}
