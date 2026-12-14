namespace ClaimsQueue.Api.Domain;

public record ReviewTaskDto(
    long TaskId,
    string ClaimNumber,
    string Queue,
    int Priority,
    DateTime DueDate,
    string? AssignedTo,
    string? AssignedBy,
    string? LockedBy,
    DateTime? LockedOn,
    DateTime? LockExpiresAt
);

public record ForwardRequest(string TargetUserId);

public record CompleteReviewRequest(string Outcome, string? Note);

public record PagedResult<T>(IEnumerable<T> Items, int Page, int PageSize, bool HasMore);
