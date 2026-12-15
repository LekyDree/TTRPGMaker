using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Moderation;

/// <summary>
/// Appealing a moderator's removal of your posting or comment, or your
/// suspension. One appeal per removal and per suspension: if it's denied,
/// that's final. Items removed only because of a permanent suspension can't
/// be appealed on their own (they come back if the suspension is lifted).
/// Suspended users can appeal.
/// </summary>
[ApiController]
[Authorize]
public class AppealsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ModerationService _moderation;

    public AppealsController(TTRPGMakerDbContext db, ModerationService moderation)
    {
        _db = db;
        _moderation = moderation;
    }

    /// <summary>{ "text": "..." }. 409 NotAppealable unless a moderator removed it; 409 AlreadyAppealed.</summary>
    [HttpPost("api/postings/{id:guid}/appeal")]
    public async Task<ActionResult<AppealResponse>> AppealPosting(Guid id, AppealRequest request)
    {
        var userId = User.RequireUserId();
        var (text, error) = CheckText(request.Text);
        if (error is not null)
        {
            return BadRequest(error);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var posting = await _moderation.LockPosting(id);
        if (posting is null || posting.PublisherId != userId)
        {
            return NotFound();
        }

        if (posting.Status != PostingStatus.Removed || posting.RemovedBySuspensionId is not null)
        {
            return NotAppealable();
        }

        var removedAt = posting.RemovedAt;
        if (await _db.Appeals.AnyAsync(a => a.PostingId == id && a.CommentId == null && a.CreatedAt >= removedAt))
        {
            return AlreadyAppealed();
        }

        return await Save(new Appeal { UserId = userId, PostingId = id, Text = text! }, transaction);
    }

    /// <summary>{ "text": "..." }. Same rules as appealing a posting.</summary>
    [HttpPost("api/comments/{id:guid}/appeal")]
    public async Task<ActionResult<AppealResponse>> AppealComment(Guid id, AppealRequest request)
    {
        var userId = User.RequireUserId();
        var (text, error) = CheckText(request.Text);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var postingId = await _db.Comments.Where(c => c.Id == id && c.AuthorId == userId).Select(c => (Guid?)c.PostingId).FirstOrDefaultAsync();
        if (postingId is null)
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        await _moderation.LockPosting(postingId.Value);
        var comment = await _moderation.LockComment(id);
        if (comment is null || comment.AuthorId != userId)
        {
            return NotFound();
        }

        if (comment.RemovedAt is null || comment.DeletedAt is not null || comment.RemovedBySuspensionId is not null)
        {
            return NotAppealable();
        }

        var removedAt = comment.RemovedAt;
        if (await _db.Appeals.AnyAsync(a => a.CommentId == id && a.CreatedAt >= removedAt))
        {
            return AlreadyAppealed();
        }

        return await Save(new Appeal { UserId = userId, PostingId = comment.PostingId, CommentId = id, Text = text! }, transaction);
    }

    /// <summary>{ "text": "..." }. Only an active suspension, once.</summary>
    [HttpPost("api/suspensions/{id:guid}/appeal")]
    public async Task<ActionResult<AppealResponse>> AppealSuspension(Guid id, AppealRequest request)
    {
        var userId = User.RequireUserId();
        var (text, error) = CheckText(request.Text);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var suspension = await _db.Suspensions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.UserId == userId);
        if (suspension is null)
        {
            return NotFound();
        }

        var now = _moderation.Now;
        if (suspension.LiftedAt is not null || suspension.EndsAt <= now)
        {
            return Conflict(new ConflictResponse("NotAppealable", "That suspension is already over."));
        }

        if (await _db.Appeals.AnyAsync(a => a.SuspensionId == id))
        {
            return AlreadyAppealed();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        return await Save(new Appeal { UserId = userId, SuspensionId = id, Text = text! }, transaction);
    }

    private async Task<ActionResult<AppealResponse>> Save(Appeal appeal, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        appeal.Status = AppealStatus.Pending;
        appeal.CreatedAt = _moderation.Now;
        _db.Appeals.Add(appeal);
        try
        {
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return AlreadyAppealed();
        }

        return Created($"/api/users/me/appeals", ModerationQueries.ToResponse(appeal));
    }

    /// <summary>Your appeals, newest first.</summary>
    [HttpGet("api/users/me/appeals")]
    public async Task<ActionResult<List<AppealResponse>>> Mine()
    {
        var userId = User.RequireUserId();
        var appeals = await _db.Appeals.AsNoTracking()
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .ToListAsync();
        return appeals.Select(ModerationQueries.ToResponse).ToList();
    }

    /// <summary>Your suspensions, newest first (isActive says whether one is in force now; canAppeal whether you still can).</summary>
    [HttpGet("api/users/me/suspensions")]
    public async Task<ActionResult<List<SuspensionResponse>>> Suspensions()
    {
        var userId = User.RequireUserId();
        var now = _moderation.Now;
        var suspensions = await _db.Suspensions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .ToListAsync();
        var appealed = (await _db.Appeals.Where(a => a.UserId == userId && a.SuspensionId != null).Select(a => a.SuspensionId).ToListAsync()).ToHashSet();
        return suspensions.Select(s => ModerationQueries.ToResponse(s, now, appealed.Contains(s.Id))).ToList();
    }

    private (string? Text, string? Error) CheckText(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return (null, "Please explain your appeal.");
        }

        return (trimmed, FieldValidation.CheckText<Appeal>(_db, nameof(Appeal.Text), trimmed, "Appeal"));
    }

    private ConflictObjectResult NotAppealable() =>
        Conflict(new ConflictResponse("NotAppealable",
            "Only things a moderator removed can be appealed. Things removed by a suspension come back if the suspension is lifted."));

    private ConflictObjectResult AlreadyAppealed() =>
        Conflict(new ConflictResponse("AlreadyAppealed", "You've already appealed this."));
}
