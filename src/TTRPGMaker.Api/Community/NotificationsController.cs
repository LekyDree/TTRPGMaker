using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Data;

namespace TTRPGMaker.Api.Community;

/// <summary>Your notifications (collaboration invites and responses so far), newest first.</summary>
[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController : ControllerBase
{
    private const int MaxNotifications = 200;

    private readonly TTRPGMakerDbContext _db;

    public NotificationsController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    /// <summary>The newest 200. ?unreadOnly=true leaves out read ones.</summary>
    [HttpGet]
    public async Task<ActionResult<List<NotificationResponse>>> List([FromQuery] bool unreadOnly = false)
    {
        var userId = User.RequireUserId();
        var query = _db.Notifications.Where(n => n.UserId == userId);
        if (unreadOnly)
        {
            query = query.Where(n => n.ReadAt == null);
        }

        var rows = await query
            .OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id)
            .Take(MaxNotifications)
            .Select(n => new
            {
                n.Id, n.Type, n.PostingId, PostingName = n.Posting == null ? null : n.Posting.Name,
                ActorId = (Guid?)n.Actor!.Id, ActorName = n.Actor!.Username, n.CreatedAt, n.ReadAt,
            })
            .ToListAsync();

        return rows.Select(r => new NotificationResponse(r.Id, r.Type, r.PostingId, r.PostingName,
            r.ActorId is { } a ? new UserRef(a, r.ActorName) : null, r.CreatedAt, r.ReadAt)).ToList();
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<int>> UnreadCount()
    {
        var userId = User.RequireUserId();
        return await _db.Notifications.CountAsync(n => n.UserId == userId && n.ReadAt == null);
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id)
    {
        var userId = User.RequireUserId();
        var found = await _db.Notifications.AnyAsync(n => n.Id == id && n.UserId == userId);
        if (!found)
        {
            return NotFound();
        }

        await _db.Notifications.Where(n => n.Id == id && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, DateTimeOffset.UtcNow));
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead()
    {
        var userId = User.RequireUserId();
        await _db.Notifications.Where(n => n.UserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, DateTimeOffset.UtcNow));
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = User.RequireUserId();
        var removed = await _db.Notifications.Where(n => n.Id == id && n.UserId == userId).ExecuteDeleteAsync();
        return removed == 0 ? NotFound() : NoContent();
    }
}
