using ClaimsQueue.Api.Data;
using ClaimsQueue.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace ClaimsQueue.Api.Controllers;

[ApiController]
[Route("api/supervisor")]
public class SupervisorController : ControllerBase
{
    private readonly QueueService _queueService;
    private readonly AppDbContext _db;

    public SupervisorController(QueueService queueService, AppDbContext db)
    {
        _queueService = queueService;
        _db = db;
    }

    [HttpGet("queues/{queueId:int}/tasks")]
    public async Task<IActionResult> GetTasks(int queueId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var userId = Request.Headers["X-User-Id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(userId))
            return Unauthorized("Missing X-User-Id header.");

        var user = _db.AppUsers.FirstOrDefault(u => u.UserId == userId);
        if (user == null || !user.Role.Equals("Supervisor", StringComparison.OrdinalIgnoreCase))
            return StatusCode(403, "Supervisor role required for the Supervisor List View.");

        var result = await _queueService.GetQueueTasksAsync(queueId, page, pageSize);
        return Ok(result);
    }
}
