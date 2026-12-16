using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>
/// Your notifications, newest first: collaboration invites and responses
/// (always sent), and likes, downloads, comments and replies (as often as
/// your notification settings say). Reading them first sends any summaries
/// that are due, so they're never late by more than a request.
/// </summary>
[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsController : ControllerBase
{
    private const int MaxNotifications = 200;

    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public NotificationsController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>The newest 200. ?unreadOnly=true leaves out read ones.</summary>
    [HttpGet]
    public async Task<ActionResult<List<NotificationResponse>>> List([FromQuery] bool unreadOnly = false)
    {
        var userId = User.RequireUserId();
        await NotificationTimers.FlushDue(_db, _clock.GetUtcNow(), userId);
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
                n.Id, n.Type, n.PostingId, PostingName = n.Posting == null || (n.Posting.Status == PostingStatus.Removed && n.Posting.PublisherId != n.UserId) ? null : n.Posting.Name, n.CommentId, n.ReplyId,
                ActorId = (Guid?)n.Actor!.Id, ActorName = n.Actor!.Username, n.Count, n.CreatedAt, n.ReadAt,
                n.Note, n.SuspensionId, n.AppealId, n.GroupId, GroupName = n.Group == null ? null : n.Group.Name,
            })
            .ToListAsync();

        return rows.Select(r => new NotificationResponse(r.Id, r.Type, r.PostingId, r.PostingName, r.CommentId, r.ReplyId,
            r.ActorId is { } a ? new UserRef(a, r.ActorName) : null, r.Count, r.CreatedAt, r.ReadAt,
            r.Note, r.SuspensionId, r.AppealId, r.GroupId, r.GroupName)).ToList();
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<int>> UnreadCount()
    {
        var userId = User.RequireUserId();
        await NotificationTimers.FlushDue(_db, _clock.GetUtcNow(), userId);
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

    // ----- Settings -----

    /// <summary>How often you hear about activity on your postings and comments, and whether you hear about postings you collaborated on.</summary>
    [HttpGet("~/api/users/me/notification-settings")]
    public async Task<ActionResult<NotificationSettingsResponse>> GetSettings()
    {
        var userId = User.RequireUserId();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
        return user is null ? NotFound() : ToSettings(user);
    }

    /// <summary>{ postNotifications, commentNotifications: Never|Sometimes|Often, collaborationNotifications: bool }, all required.</summary>
    [HttpPut("~/api/users/me/notification-settings")]
    public async Task<ActionResult<NotificationSettingsResponse>> PutSettings(NotificationSettingsRequest request)
    {
        var userId = User.RequireUserId();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return NotFound();
        }

        user.PostNotifications = request.PostNotifications;
        user.CommentNotifications = request.CommentNotifications;
        user.CollaborationNotifications = request.CollaborationNotifications;
        await _db.SaveChangesAsync();
        return ToSettings(user);
    }

    private static readonly string[] SettingsFields = { "postNotifications", "commentNotifications", "collaborationNotifications" };

    /// <summary>Changes only the settings sent.</summary>
    [HttpPatch("~/api/users/me/notification-settings")]
    public async Task<ActionResult<NotificationSettingsResponse>> PatchSettings(System.Text.Json.JsonElement body)
    {
        var patch = TTRPGMaker.Api.Abilities.PatchBody.TryParse(body, SettingsFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        var userId = User.RequireUserId();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user is null)
        {
            return NotFound();
        }

        string? error;
        if (patch.Has("postNotifications"))
        {
            if (!patch.TryGetEnum<NotificationFrequency>("postNotifications", out var value, out error))
            {
                return BadRequest(error);
            }

            user.PostNotifications = value;
        }

        if (patch.Has("commentNotifications"))
        {
            if (!patch.TryGetEnum<NotificationFrequency>("commentNotifications", out var value, out error))
            {
                return BadRequest(error);
            }

            user.CommentNotifications = value;
        }

        if (patch.Has("collaborationNotifications"))
        {
            if (!patch.TryGetBool("collaborationNotifications", out var value, out error))
            {
                return BadRequest(error);
            }

            user.CollaborationNotifications = value;
        }

        await _db.SaveChangesAsync();
        return ToSettings(user);
    }

    private static NotificationSettingsResponse ToSettings(User user) =>
        new(user.PostNotifications, user.CommentNotifications, user.CollaborationNotifications);
}
