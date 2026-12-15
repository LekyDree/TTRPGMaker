using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Moderation;

/// <summary>
/// Moderation for admins: the report queue, item and user histories,
/// resolving reports (remove / reset username / suspend / dismiss),
/// restoring, suspensions and appeals. Everyone else gets 403 NotAdmin.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize]
[AdminOnly]
public class AdminController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ModerationService _moderation;

    public AdminController(TTRPGMakerDbContext db, ModerationService moderation)
    {
        _db = db;
        _moderation = moderation;
    }

    // ----- Queue and views -----

    /// <summary>
    /// Reported items with open reports, grouped per posting or comment: most
    /// open reports first, then the longest waiting. ?page=, ?pageSize=.
    /// </summary>
    [HttpGet("queue")]
    public async Task<ActionResult<QueuePage>> Queue([FromQuery] int page = 1, [FromQuery] int pageSize = PostingQueries.DefaultPageSize)
    {
        var error = PostingQueries.CheckPaging(page, pageSize);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var groups = _db.Reports
            .Where(r => r.Status == ReportStatus.Open)
            .GroupBy(r => new { r.PostingId, r.CommentId })
            .Select(g => new
            {
                g.Key.PostingId,
                g.Key.CommentId,
                Count = g.Count(),
                First = g.Min(r => r.CreatedAt),
                Last = g.Max(r => r.CreatedAt),
            });

        var total = await groups.CountAsync();
        var rows = await groups
            .OrderByDescending(x => x.Count).ThenBy(x => x.First).ThenBy(x => x.PostingId).ThenBy(x => x.CommentId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var postingIds = rows.Select(r => r.PostingId).Distinct().ToList();
        var commentIds = rows.Where(r => r.CommentId != null).Select(r => r.CommentId!.Value).ToList();
        var postings = await _db.Postings.AsNoTracking().Include(p => p.Publisher)
            .Where(p => postingIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var comments = await _db.Comments.AsNoTracking().Include(c => c.Author)
            .Where(c => commentIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id);
        var open = await _db.Reports.AsNoTracking().Include(r => r.ReportedUser)
            .Where(r => r.Status == ReportStatus.Open && postingIds.Contains(r.PostingId))
            .ToListAsync();

        var items = rows.Select(row =>
        {
            var posting = postings[row.PostingId];
            var reports = open.Where(r => r.PostingId == row.PostingId && r.CommentId == row.CommentId).OrderBy(r => r.CreatedAt).ToList();
            var latest = reports.LastOrDefault();
            UserRef? owner;
            string? body = null;
            if (row.CommentId is { } cid)
            {
                comments.TryGetValue(cid, out var comment);
                var author = comment?.Author ?? latest?.ReportedUser;
                owner = author is null ? null : new UserRef(author.Id, author.Username);
                body = comment?.Body ?? latest?.CommentBody;
            }
            else
            {
                owner = posting.Publisher is { } p ? new UserRef(p.Id, p.Username) : null;
            }

            var reasons = reports.GroupBy(r => r.Reason)
                .Select(g => new ReasonCount(g.Key, g.Count()))
                .OrderByDescending(r => r.Count).ThenBy(r => r.Reason)
                .ToList();
            return new QueueItem(row.PostingId, row.CommentId, posting.Name, posting.Kind, posting.Status, body, owner,
                row.Count, reasons, row.First, row.Last);
        }).ToList();

        return new QueuePage(items, page, pageSize, total);
    }

    /// <summary>A posting for review: content (even if removed), timeline, and its publisher's standing.</summary>
    [HttpGet("postings/{id:guid}")]
    public async Task<ActionResult<ItemModerationResponse>> Posting(Guid id)
    {
        var item = await ModerationQueries.Item(_db, id, null, _moderation.Now);
        return item is null ? NotFound() : item;
    }

    /// <summary>A comment for review (also one that has since been deleted, from its reports).</summary>
    [HttpGet("comments/{id:guid}")]
    public async Task<ActionResult<ItemModerationResponse>> Comment(Guid id)
    {
        var postingId = await CommentPostingId(id);
        var item = postingId is null ? null : await ModerationQueries.Item(_db, postingId.Value, id, _moderation.Now);
        return item is null ? NotFound() : item;
    }

    /// <summary>A user's standing: suspensions, reports about their things, and history.</summary>
    [HttpGet("users/{id:guid}")]
    public async Task<ActionResult<UserModerationResponse>> UserView(Guid id)
    {
        var user = await ModerationQueries.User(_db, id, _moderation.Now);
        return user is null ? NotFound() : user;
    }

    // ----- Resolving reports -----

    /// <summary>
    /// Resolves a posting's open reports (see <see cref="ResolveRequest"/>).
    /// Remove needs it live (or already removed); a deleted posting can only be
    /// dismissed. Reporters are told whether action was taken. 409
    /// NothingToResolve when there's nothing to do; 409 CantSuspend.
    /// </summary>
    [HttpPost("postings/{id:guid}/resolve")]
    public async Task<ActionResult<ItemModerationResponse>> ResolvePosting(Guid id, ResolveRequest request)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            var posting = await _moderation.LockPosting(id);
            if (posting is null || posting.Status == PostingStatus.Draft)
            {
                return NotFound();
            }

            if (request.Remove)
            {
                if (posting.Status == PostingStatus.Deleted)
                {
                    return Conflict(new ConflictResponse("ItemGone", "The publisher already deleted this posting."));
                }

                await _moderation.RemovePosting(posting, adminId, request.Note);
            }

            var problem = await ActOnOwner(posting.PublisherId, request, adminId, id, null);
            if (problem is not null)
            {
                return problem;
            }

            var actionTaken = request.Remove || request.ResetUsername || request.Suspend is not null;
            var resolved = await _moderation.ResolveReports(id, null, adminId, actionTaken, posting.PublisherId, request.Note);
            if (!actionTaken && resolved == 0)
            {
                return NothingToResolve();
            }

            await transaction.CommitAsync();
        }

        return await Posting(id);
    }

    /// <summary>Resolves a comment's open reports, like a posting's. A deleted comment can't be removed, but its reports can still be resolved.</summary>
    [HttpPost("comments/{id:guid}/resolve")]
    public async Task<ActionResult<ItemModerationResponse>> ResolveComment(Guid id, ResolveRequest request)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        var postingId = await CommentPostingId(id);
        if (postingId is null)
        {
            return NotFound();
        }

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _moderation.LockPosting(postingId.Value);
            var comment = await _moderation.LockComment(id);

            if (request.Remove)
            {
                if (comment is null || comment.DeletedAt is not null)
                {
                    return Conflict(new ConflictResponse("ItemGone", "The author already deleted this comment."));
                }

                await _moderation.RemoveComment(comment, adminId, request.Note);
            }

            var ownerId = comment?.AuthorId ?? await _db.Reports
                .Where(r => r.CommentId == id)
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => r.ReportedUserId)
                .FirstOrDefaultAsync();

            var problem = await ActOnOwner(ownerId, request, adminId, postingId, id);
            if (problem is not null)
            {
                return problem;
            }

            var actionTaken = request.Remove || request.ResetUsername || request.Suspend is not null;
            var resolved = await _moderation.ResolveReports(postingId.Value, id, adminId, actionTaken, ownerId, request.Note);
            if (!actionTaken && resolved == 0)
            {
                return NothingToResolve();
            }

            await transaction.CommitAsync();
        }

        return await Comment(id);
    }

    /// <summary>The username reset and suspension parts of resolving. A problem result means: return it (the transaction rolls back).</summary>
    private async Task<ActionResult?> ActOnOwner(Guid? ownerId, ResolveRequest request, Guid adminId, Guid? postingId, Guid? commentId)
    {
        if ((request.ResetUsername || request.Suspend is not null) && ownerId is null)
        {
            return BadRequest("The owner's account has been deleted.");
        }

        if (request.ResetUsername)
        {
            await _moderation.ResetUsername(ownerId!.Value, adminId, request.Note, postingId, commentId);
        }

        if (request.Suspend is { } kind)
        {
            var (_, error) = await _moderation.Suspend(ownerId!.Value, kind, request.Note, adminId, postingId, commentId);
            if (error is not null)
            {
                return Conflict(new ConflictResponse("CantSuspend", error));
            }
        }

        return null;
    }

    // ----- Restoring -----

    /// <summary>Puts a removed posting back. { "note": ... } is shown to the publisher. 409 NotRemoved.</summary>
    [HttpPost("postings/{id:guid}/restore")]
    public async Task<ActionResult<ItemModerationResponse>> RestorePosting(Guid id, NoteRequest request)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            var posting = await _moderation.LockPosting(id);
            if (posting is null || posting.Status == PostingStatus.Draft)
            {
                return NotFound();
            }

            if (posting.Status != PostingStatus.Removed)
            {
                return NotRemoved();
            }

            await _moderation.RestorePosting(posting, adminId, request.Note);
            await transaction.CommitAsync();
        }

        return await Posting(id);
    }

    /// <summary>Puts a removed comment back. 409 NotRemoved.</summary>
    [HttpPost("comments/{id:guid}/restore")]
    public async Task<ActionResult<ItemModerationResponse>> RestoreComment(Guid id, NoteRequest request)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        var postingId = await _db.Comments.Where(c => c.Id == id).Select(c => (Guid?)c.PostingId).FirstOrDefaultAsync();
        if (postingId is null)
        {
            return NotFound();
        }

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            await _moderation.LockPosting(postingId.Value);
            var comment = await _moderation.LockComment(id);
            if (comment is null)
            {
                return NotFound();
            }

            if (comment.RemovedAt is null || comment.DeletedAt is not null)
            {
                return NotRemoved();
            }

            await _moderation.RestoreComment(comment, adminId, request.Note);
            await transaction.CommitAsync();
        }

        return await Comment(id);
    }

    // ----- Users -----

    /// <summary>
    /// Suspends a user: { "kind": "Week" | "Permanent", "note": ... }. A
    /// permanent suspension removes all their live postings and comments.
    /// 409 CantSuspend (admins, or already suspended; a permanent one replaces
    /// an active week).
    /// </summary>
    [HttpPost("users/{id:guid}/suspensions")]
    public async Task<ActionResult<SuspensionResponse>> Suspend(Guid id, SuspendRequest request)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        if (!await _db.Users.AnyAsync(u => u.Id == id))
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var (suspension, error) = await _moderation.Suspend(id, request.Kind, request.Note, adminId);
        if (error is not null)
        {
            return Conflict(new ConflictResponse("CantSuspend", error));
        }

        await transaction.CommitAsync();
        return Created($"/api/admin/users/{id}", ModerationQueries.ToResponse(suspension!, _moderation.Now, false));
    }

    /// <summary>Lifts a suspension early, bringing back what it removed. 409 NotActive.</summary>
    [HttpPost("suspensions/{id:guid}/lift")]
    public async Task<ActionResult<SuspensionResponse>> Lift(Guid id, NoteRequest request)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var suspension = (await _db.Suspensions
            .FromSqlInterpolated($"SELECT * FROM \"Suspensions\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync()).FirstOrDefault();
        if (suspension is null)
        {
            return NotFound();
        }

        if (suspension.LiftedAt is not null || suspension.EndsAt <= _moderation.Now)
        {
            return Conflict(new ConflictResponse("NotActive", "That suspension is already over."));
        }

        await _moderation.Lift(suspension, adminId, request.Note);
        await transaction.CommitAsync();
        var appealed = await _db.Appeals.AnyAsync(a => a.SuspensionId == id);
        return ModerationQueries.ToResponse(suspension, _moderation.Now, appealed);
    }

    /// <summary>Gives a user a random username (they're notified, and can choose a new one).</summary>
    [HttpPost("users/{id:guid}/reset-username")]
    public async Task<ActionResult<UserRef>> ResetUsername(Guid id, NoteRequest request)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        var name = await _moderation.ResetUsername(id, adminId, request.Note);
        return name is null ? NotFound() : new UserRef(id, name);
    }

    // ----- Appeals -----

    /// <summary>Appeals, oldest first. ?status= (default Pending), ?page=, ?pageSize=.</summary>
    [HttpGet("appeals")]
    public async Task<ActionResult<AppealPage>> Appeals(
        [FromQuery] AppealStatus status = AppealStatus.Pending, [FromQuery] int page = 1, [FromQuery] int pageSize = PostingQueries.DefaultPageSize)
    {
        var error = PostingQueries.CheckPaging(page, pageSize);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var query = _db.Appeals.AsNoTracking().Where(a => a.Status == status);
        var total = await query.CountAsync();
        var appeals = await query.Include(a => a.User).Include(a => a.DecidedBy)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync();
        return new AppealPage(appeals.Select(ModerationQueries.ToAdmin).ToList(), page, pageSize, total);
    }

    /// <summary>An appeal with the item's (or, for a suspension, the user's) full history.</summary>
    [HttpGet("appeals/{id:guid}")]
    public async Task<ActionResult<AppealDetailResponse>> Appeal(Guid id)
    {
        var appeal = await _db.Appeals.AsNoTracking().Include(a => a.User).Include(a => a.DecidedBy).FirstOrDefaultAsync(a => a.Id == id);
        if (appeal is null)
        {
            return NotFound();
        }

        var now = _moderation.Now;
        var item = appeal.PostingId is { } postingId ? await ModerationQueries.Item(_db, postingId, appeal.CommentId, now) : null;
        var user = appeal.SuspensionId is not null ? await ModerationQueries.User(_db, appeal.UserId, now) : null;
        return new AppealDetailResponse(ModerationQueries.ToAdmin(appeal), item, user);
    }

    /// <summary>Approves an appeal: restores the item, or lifts the suspension (with what it removed). 409 AppealDecided.</summary>
    [HttpPost("appeals/{id:guid}/approve")]
    public Task<ActionResult<AppealDetailResponse>> Approve(Guid id, NoteRequest request) => Decide(id, request, approve: true);

    /// <summary>Denies an appeal: nothing changes, and it can't be appealed again. 409 AppealDecided.</summary>
    [HttpPost("appeals/{id:guid}/deny")]
    public Task<ActionResult<AppealDetailResponse>> Deny(Guid id, NoteRequest request) => Decide(id, request, approve: false);

    private async Task<ActionResult<AppealDetailResponse>> Decide(Guid id, NoteRequest request, bool approve)
    {
        var adminId = User.RequireUserId();
        var noteError = CheckNote(request.Note);
        if (noteError is not null)
        {
            return BadRequest(noteError);
        }

        var postingId = await _db.Appeals.Where(a => a.Id == id).Select(a => a.PostingId).FirstOrDefaultAsync();

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            // Lock order: the posting (for item appeals) before anything else.
            if (postingId is { } locked)
            {
                await _moderation.LockPosting(locked);
            }

            var appeal = (await _db.Appeals
                .FromSqlInterpolated($"SELECT * FROM \"Appeals\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync()).FirstOrDefault();
            if (appeal is null)
            {
                return NotFound();
            }

            if (appeal.Status != AppealStatus.Pending)
            {
                return Conflict(new ConflictResponse("AppealDecided", "That appeal has already been decided."));
            }

            Guid? commentForNotice = null;
            if (approve)
            {
                if (appeal.SuspensionId is { } suspensionId)
                {
                    var suspension = await _db.Suspensions.FirstAsync(s => s.Id == suspensionId);
                    if (suspension.LiftedAt is null && !(suspension.EndsAt <= _moderation.Now))
                    {
                        await _moderation.Lift(suspension, adminId, request.Note, notify: false);
                    }
                }
                else if (appeal.CommentId is { } commentId)
                {
                    var comment = await _moderation.LockComment(commentId);
                    if (comment is not null && comment.RemovedAt is not null && comment.DeletedAt is null)
                    {
                        await _moderation.RestoreComment(comment, adminId, request.Note, notify: false);
                    }

                    commentForNotice = comment is null ? null : commentId;
                }
                else
                {
                    var posting = await _db.Postings.FirstAsync(p => p.Id == appeal.PostingId);
                    if (posting.Status == PostingStatus.Removed)
                    {
                        await _moderation.RestorePosting(posting, adminId, request.Note, notify: false);
                    }
                }
            }
            else if (appeal.CommentId is { } commentId && await _db.Comments.AnyAsync(c => c.Id == commentId))
            {
                commentForNotice = commentId;
            }

            appeal.Status = approve ? AppealStatus.Approved : AppealStatus.Denied;
            appeal.DecidedAt = _moderation.Now;
            appeal.DecidedById = adminId;
            appeal.DecisionNote = request.Note;
            _moderation.Notify(approve ? NotificationType.AppealApproved : NotificationType.AppealDenied, appeal.UserId,
                appeal.PostingId, commentForNotice, request.Note, appeal.SuspensionId, appeal.Id);
            _moderation.Log(approve ? ModerationActionType.ApproveAppeal : ModerationActionType.DenyAppeal, adminId, appeal.UserId,
                appeal.PostingId, appeal.CommentId, request.Note, appeal.SuspensionId, appeal.Id);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        return await Appeal(id);
    }

    // ----- Helpers -----

    /// <summary>The comment's posting, also for a comment that's gone (from its reports or appeals).</summary>
    private async Task<Guid?> CommentPostingId(Guid commentId) =>
        await _db.Comments.Where(c => c.Id == commentId).Select(c => (Guid?)c.PostingId).FirstOrDefaultAsync()
        ?? await _db.Reports.Where(r => r.CommentId == commentId).Select(r => (Guid?)r.PostingId).FirstOrDefaultAsync()
        ?? await _db.Appeals.Where(a => a.CommentId == commentId).Select(a => a.PostingId).FirstOrDefaultAsync();

    private string? CheckNote(string? note) =>
        FieldValidation.CheckText<ModerationAction>(_db, nameof(ModerationAction.Note), note, "Note");

    private ConflictObjectResult NothingToResolve() =>
        Conflict(new ConflictResponse("NothingToResolve", "There are no open reports to dismiss. Choose an action instead."));

    private ConflictObjectResult NotRemoved() =>
        Conflict(new ConflictResponse("NotRemoved", "That isn't removed."));
}
