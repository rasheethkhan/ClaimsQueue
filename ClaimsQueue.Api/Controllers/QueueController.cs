using ClaimsQueue.Api.Data;
using ClaimsQueue.Api.Domain;
using ClaimsQueue.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;

namespace ClaimsQueue.Api.Controllers;

[ApiController]
[Route("api")]
public class QueueController : ControllerBase
{
    private readonly QueueService _queueService;
    private readonly AppDbContext _db;

    public QueueController(QueueService queueService, AppDbContext db)
    {
        _queueService = queueService;
        _db = db;
    }

    private string? GetUserId() => Request.Headers["X-User-Id"].FirstOrDefault();

   /* [HttpGet("queues")]
   public async Task<IActionResult> GetQueues() =>
        Ok(await _db.Queues.AsNoTracking().OrderBy(q => q.QueueId).ToListAsync());

    [HttpGet("users")]
    public async Task<IActionResult> GetUsers() =>
        Ok(await _db.AppUsers.AsNoTracking().OrderBy(u => u.UserId).ToListAsync());
        */

    [HttpGet("queues/{queueId:int}/next")]
    public async Task<IActionResult> GetNext(int queueId)
    {
        var userId = GetUserId();
        if (string.IsNullOrWhiteSpace(userId)) return Unauthorized("Missing X-User-Id header.");

        var next = await _queueService.GetNextClaimAsync(queueId, userId);
        if (next == null) return NoContent();
        return Ok(next);
    }

    [HttpPost("tasks/{taskId:long}/review")]
    public async Task<IActionResult> ReviewClaim(long taskId)
    {
        var userId = GetUserId();
        if (string.IsNullOrWhiteSpace(userId)) return Unauthorized("Missing X-User-Id header.");

        var (success, statusCode, message, task) = await _queueService.AcquireLockAsync(taskId, userId);
        return success ? Ok(task) : StatusCode(statusCode, new { error = message });
    }

    [HttpPost("tasks/{taskId:long}/release")]
    public async Task<IActionResult> ReleaseClaim(long taskId)
    {
        var userId = GetUserId();
        if (string.IsNullOrWhiteSpace(userId)) return Unauthorized("Missing X-User-Id header.");

        var (success, statusCode, message) = await _queueService.ReleaseLockAsync(taskId, userId);
        return success ? Ok(new { message }) : StatusCode(statusCode, new { error = message });
    }

    [HttpPost("tasks/{taskId:long}/forward")]
    public async Task<IActionResult> ForwardClaim(long taskId, [FromBody] ForwardRequest req)
    {
        var userId = GetUserId();
        if (string.IsNullOrWhiteSpace(userId)) return Unauthorized("Missing X-User-Id header.");

        var (success, statusCode, message) = await _queueService.ForwardTaskAsync(taskId, userId, req.TargetUserId);
        return success ? Ok(new { message }) : StatusCode(statusCode, new { error = message });
    }

    [HttpPost("tasks/{taskId:long}/complete")]
    public async Task<IActionResult> CompleteReview(long taskId, [FromBody] CompleteReviewRequest req)
    {
        var userId = GetUserId();
        if (string.IsNullOrWhiteSpace(userId)) return Unauthorized("Missing X-User-Id header.");

        var (success, statusCode, message) = await _queueService.CompleteReviewAsync(taskId, userId, req.Outcome, req.Note);
        return success ? Ok(new { message }) : StatusCode(statusCode, new { error = message });
    }
}
