using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>
/// Comments on live postings, nested to any depth. Reading is open to
/// everyone; each level is listed on its own (top-level comments by
/// posting, replies by comment). Comments exist only on Active postings
/// with comments turned on: turning them off hides them all.
/// <para>
/// Locking order, to avoid deadlocks: the posting row, then comment rows
/// from the child up to its ancestors.
/// </para>
/// </summary>
[ApiController]
[Authorize]
public class CommentsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ActivityNotifier _notifier;
    private readonly TimeProvider _clock;

    public CommentsController(TTRPGMakerDbContext db, ActivityNotifier notifier, TimeProvider clock)
    {
        _db = db;
        _notifier = notifier;
        _clock = clock;
    }

    // ----- Read -----

    /// <summary>
    /// A posting's top-level comments. ?sort=Newest|Oldest|Likes (default
    /// Newest), ?page=, ?pageSize= (default 20, max 100). Empty when the
    /// posting isn't live or its comments are turned off.
    /// </summary>
    [HttpGet("api/postings/{postingId:guid}/comments")]
    [AllowAnonymous]
    public async Task<ActionResult<CommentPage>> List(
        Guid postingId,
        [FromQuery] CommentSort sort = CommentSort.Newest,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PostingQueries.DefaultPageSize)
    {
        var error = PostingQueries.CheckPaging(page, pageSize);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.GetUserId();
        if (!await PostingQueries.Visible(_db, userId).AnyAsync(p => p.Id == postingId))
        {
            return NotFound();
        }

        var query = Readable().Where(c => c.PostingId == postingId && c.ParentId == null);
        IOrderedQueryable<Comment> ordered = sort switch
        {
            CommentSort.Oldest => query.OrderBy(c => c.CreatedAt),
            CommentSort.Likes => query.OrderByDescending(c => c.LikeCount).ThenByDescending(c => c.CreatedAt),
            _ => query.OrderByDescending(c => c.CreatedAt),
        };

        return await Page(query, ordered, page, pageSize, userId);
    }

    [HttpGet("api/comments/{id:guid}")]
    [AllowAnonymous]
    public async Task<ActionResult<CommentResponse>> Get(Guid id)
    {
        var comment = await Load(id, User.GetUserId());
        return comment is null ? NotFound() : comment;
    }

    /// <summary>A comment's direct replies, oldest first (?page=, ?pageSize=).</summary>
    [HttpGet("api/comments/{id:guid}/replies")]
    [AllowAnonymous]
    public async Task<ActionResult<CommentPage>> Replies(
        Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = PostingQueries.DefaultPageSize)
    {
        var error = PostingQueries.CheckPaging(page, pageSize);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (!await Readable().AnyAsync(c => c.Id == id))
        {
            return NotFound();
        }

        var query = Readable().Where(c => c.ParentId == id);
        return await Page(query, query.OrderBy(c => c.CreatedAt), page, pageSize, User.GetUserId());
    }

    // ----- Write -----

    /// <summary>
    /// Comments on a live posting: { "body": "..." }. 409 CommentsClosed if the
    /// posting isn't published (or was deleted); 409 CommentsDisabled if its
    /// publisher turned comments off.
    /// </summary>
    [HttpPost("api/postings/{postingId:guid}/comments")]
    public Task<ActionResult<CommentResponse>> Create(Guid postingId, CommentBodyRequest request) =>
        Add(postingId, null, request.Body);

    /// <summary>Replies to a comment: { "body": "..." }. 409 CommentDeleted if it was deleted; otherwise as commenting.</summary>
    [HttpPost("api/comments/{id:guid}/replies")]
    public async Task<ActionResult<CommentResponse>> Reply(Guid id, CommentBodyRequest request)
    {
        var postingId = await Readable().Where(c => c.Id == id).Select(c => (Guid?)c.PostingId).FirstOrDefaultAsync();
        return postingId is null ? NotFound() : await Add(postingId.Value, id, request.Body);
    }

    private async Task<ActionResult<CommentResponse>> Add(Guid postingId, Guid? parentId, string body)
    {
        var userId = User.RequireUserId();
        var (text, error) = CheckBody(body);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (!await PostingQueries.Visible(_db, userId).AnyAsync(p => p.Id == postingId))
        {
            return NotFound();
        }

        if (await Moderation.Suspensions.Check(_db, userId, _clock) is { } suspended)
        {
            return suspended;
        }

        var comment = new Comment { PostingId = postingId, ParentId = parentId, AuthorId = userId, Body = text };

        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            var posting = await LockPosting(postingId);
            if (posting is null)
            {
                return NotFound();
            }

            var closed = ClosedProblem(posting);
            if (closed is not null)
            {
                return closed;
            }

            if (parentId is { } parent)
            {
                var parentRow = await LockComment(parent);
                if (parentRow is null)
                {
                    return NotFound();
                }

                if (parentRow.DeletedAt is not null)
                {
                    return Conflict(new ConflictResponse("CommentDeleted", "That comment was deleted, so it can't be replied to."));
                }

                if (parentRow.RemovedAt is not null)
                {
                    return RemovedProblem();
                }

                await _db.Comments.Where(c => c.Id == parent)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.ReplyCount, c => c.ReplyCount + 1));
            }

            _db.Comments.Add(comment);
            await _db.SaveChangesAsync();
            await _db.Postings.Where(p => p.Id == postingId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => p.CommentCount + 1));
            await transaction.CommitAsync();
        }

        if (parentId is { } replyTo)
        {
            await _notifier.CommentActivity(NotificationType.CommentReplied, replyTo, userId, comment.Id);
        }
        else
        {
            await _notifier.PostingActivity(NotificationType.PostingCommented, postingId, userId, comment.Id);
        }

        return CreatedAtAction(nameof(Get), new { id = comment.Id }, await Load(comment.Id, userId));
    }

    /// <summary>Edits your comment: { "body": "..." }. Sets editedAt. 409 CommentRemoved if moderators removed it.</summary>
    [HttpPut("api/comments/{id:guid}")]
    public async Task<ActionResult<CommentResponse>> Edit(Guid id, CommentBodyRequest request)
    {
        var userId = User.RequireUserId();
        var (text, error) = CheckBody(request.Body);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var mine = Readable().Where(c => c.Id == id && c.AuthorId == userId && c.DeletedAt == null);
        var removedAt = await mine.Select(c => new { c.RemovedAt }).FirstOrDefaultAsync();
        if (removedAt is null)
        {
            return NotFound();
        }

        if (removedAt.RemovedAt is not null)
        {
            return RemovedProblem();
        }

        if (await Moderation.Suspensions.Check(_db, userId, _clock) is { } suspended)
        {
            return suspended;
        }

        var now = _clock.GetUtcNow();
        var changed = await mine.Where(c => c.RemovedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Body, text).SetProperty(c => c.EditedAt, now));
        return changed == 0 ? NotFound() : (await Load(id, userId))!;
    }

    /// <summary>
    /// Deletes your comment. With replies it stays as a "[deleted]"
    /// placeholder (no author, body or likes); without, it's removed, along
    /// with any placeholders above it that are left with no replies. A comment
    /// moderators removed can be deleted too (closing any appeal of it).
    /// </summary>
    [HttpDelete("api/comments/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = User.RequireUserId();
        var postingId = await Readable()
            .Where(c => c.Id == id && c.AuthorId == userId && c.DeletedAt == null)
            .Select(c => (Guid?)c.PostingId)
            .FirstOrDefaultAsync();
        if (postingId is null)
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var posting = await LockPosting(postingId.Value);
        var comment = await LockComment(id);
        if (posting is null || ClosedProblem(posting) is not null || comment is null
            || comment.AuthorId != userId || comment.DeletedAt is not null)
        {
            return NotFound();
        }

        // A removed comment was already taken off the count, and its appeal is moot.
        var counted = comment.RemovedAt is null;
        if (!counted)
        {
            var at = _clock.GetUtcNow();
            await _db.Appeals.Where(a => a.CommentId == id && a.Status == AppealStatus.Pending).ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, AppealStatus.Withdrawn)
                .SetProperty(a => a.DecidedAt, at));
        }

        if (comment.ReplyCount > 0)
        {
            await _db.CommentLikes.Where(l => l.CommentId == id).ExecuteDeleteAsync();
            await _db.NotificationTimers.Where(t => t.CommentId == id).ExecuteDeleteAsync();
            var now = _clock.GetUtcNow();
            await _db.Comments.Where(c => c.Id == id).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Body, (string?)null)
                .SetProperty(c => c.AuthorId, (Guid?)null)
                .SetProperty(c => c.LikeCount, 0)
                .SetProperty(c => c.DeletedAt, now)
                .SetProperty(c => c.RemovedAt, (DateTimeOffset?)null)
                .SetProperty(c => c.RemovalNote, (string?)null)
                .SetProperty(c => c.RemovedBySuspensionId, (Guid?)null));
        }
        else
        {
            await _db.Comments.Where(c => c.Id == id).ExecuteDeleteAsync();

            // Walk up: each parent loses a reply; a placeholder left with none goes too.
            var parentId = comment.ParentId;
            while (parentId is { } current)
            {
                var parent = await LockComment(current);
                if (parent is null)
                {
                    break;
                }

                if (parent.DeletedAt is not null && parent.ReplyCount <= 1)
                {
                    await _db.Comments.Where(c => c.Id == current).ExecuteDeleteAsync();
                    parentId = parent.ParentId;
                    continue;
                }

                await _db.Comments.Where(c => c.Id == current)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.ReplyCount, c => c.ReplyCount - 1));
                break;
            }
        }

        if (counted)
        {
            await _db.Postings.Where(p => p.Id == postingId)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.CommentCount, p => p.CommentCount - 1));
        }

        await transaction.CommitAsync();
        return NoContent();
    }

    // ----- Likes -----

    /// <summary>Likes a comment (your own included). Idempotent. 409 CommentDeleted on a placeholder.</summary>
    [HttpPut("api/comments/{id:guid}/like")]
    public async Task<ActionResult<LikeResponse>> Like(Guid id)
    {
        var userId = User.RequireUserId();
        if (!await Readable().AnyAsync(c => c.Id == id))
        {
            return NotFound();
        }

        bool added;
        await using (var transaction = await _db.Database.BeginTransactionAsync())
        {
            var comment = await LockComment(id);
            if (comment is null)
            {
                return NotFound();
            }

            if (comment.DeletedAt is not null)
            {
                return Conflict(new ConflictResponse("CommentDeleted", "That comment was deleted."));
            }

            if (comment.RemovedAt is not null)
            {
                return RemovedProblem();
            }

            added = await _db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"CommentLikes\" (\"UserId\", \"CommentId\") VALUES ({userId}, {id}) ON CONFLICT (\"UserId\", \"CommentId\") DO NOTHING") > 0;
            if (added)
            {
                await _db.Comments.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.LikeCount, c => c.LikeCount + 1));
            }

            await transaction.CommitAsync();
        }

        if (added)
        {
            await _notifier.CommentActivity(NotificationType.CommentLiked, id, userId);
        }

        return await LikeResult(id, true);
    }

    [HttpDelete("api/comments/{id:guid}/like")]
    public async Task<ActionResult<LikeResponse>> Unlike(Guid id)
    {
        var userId = User.RequireUserId();
        if (!await Readable().AnyAsync(c => c.Id == id))
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await LockComment(id) is null)
        {
            return NotFound();
        }

        var removed = await _db.CommentLikes.Where(l => l.CommentId == id && l.UserId == userId).ExecuteDeleteAsync();
        if (removed > 0)
        {
            await _db.Comments.Where(c => c.Id == id).ExecuteUpdateAsync(s => s.SetProperty(c => c.LikeCount, c => c.LikeCount - 1));
        }

        await transaction.CommitAsync();
        return await LikeResult(id, false);
    }

    private async Task<LikeResponse> LikeResult(Guid id, bool liked) =>
        new(liked, await _db.Comments.Where(c => c.Id == id).Select(c => c.LikeCount).FirstOrDefaultAsync());

    // ----- Helpers -----

    /// <summary>Comments that can be seen: on live postings with comments turned on.</summary>
    private IQueryable<Comment> Readable() =>
        _db.Comments.Where(c => c.Posting.Status == PostingStatus.Active && c.Posting.CommentsEnabled);

    private static ObjectResult? ClosedProblem(Posting posting) =>
        posting.Status != PostingStatus.Active
            ? new ConflictObjectResult(new ConflictResponse("CommentsClosed", "Comments open once a posting is published, and close when it's deleted."))
            : !posting.CommentsEnabled
                ? new ConflictObjectResult(new ConflictResponse("CommentsDisabled", "The publisher has turned comments off for this posting."))
                : null;

    private ConflictObjectResult RemovedProblem() =>
        Conflict(new ConflictResponse("CommentRemoved", "Moderators removed that comment."));

    private (string? Text, string? Error) CheckBody(string body)
    {
        var text = body.Trim();
        if (text.Length == 0)
        {
            return (null, "A comment can't be empty.");
        }

        return (text, FieldValidation.CheckText<Comment>(_db, nameof(Comment.Body), text, "Comment"));
    }

    private async Task<Posting?> LockPosting(Guid id) =>
        (await _db.Postings.FromSqlInterpolated($"SELECT * FROM \"Postings\" WHERE \"Id\" = {id} FOR UPDATE")
            .AsNoTracking().ToListAsync()).FirstOrDefault();

    private async Task<Comment?> LockComment(Guid id) =>
        (await _db.Comments.FromSqlInterpolated($"SELECT * FROM \"Comments\" WHERE \"Id\" = {id} FOR UPDATE")
            .AsNoTracking().ToListAsync()).FirstOrDefault();

    private async Task<CommentResponse?> Load(Guid id, Guid? userId)
    {
        var page = await Page(Readable().Where(c => c.Id == id), Readable().Where(c => c.Id == id).OrderBy(c => c.Id), 1, 1, userId);
        return page.Items.FirstOrDefault();
    }

    private async Task<CommentPage> Page(IQueryable<Comment> query, IOrderedQueryable<Comment> ordered, int page, int pageSize, Guid? userId)
    {
        var total = await query.CountAsync();
        var rows = await ordered
            .ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(c => new
            {
                c.Id, c.PostingId, c.ParentId, c.AuthorId, AuthorName = c.Author!.Username, c.Body,
                c.LikeCount, c.ReplyCount, c.CreatedAt, c.EditedAt, c.DeletedAt, c.RemovedAt, c.RemovalNote,
                Liked = userId != null && _db.CommentLikes.Any(l => l.CommentId == c.Id && l.UserId == userId),
            })
            .AsNoTracking()
            .ToListAsync();

        var items = rows.Select(r =>
        {
            // A removed comment is "[removed by moderators]" to everyone but its author.
            var removed = r.RemovedAt is not null;
            var shown = !removed || (userId is not null && r.AuthorId == userId);
            return new CommentResponse(
                r.Id, r.PostingId, r.ParentId,
                shown && r.AuthorId is { } a ? new UserRef(a, r.AuthorName) : null,
                r.DeletedAt is not null, shown ? r.Body : null, r.LikeCount, r.ReplyCount, r.CreatedAt, r.EditedAt,
                userId is null ? null : r.Liked,
                removed, removed && shown ? r.RemovalNote : null);
        }).ToList();
        return new CommentPage(items, page, pageSize, total);
    }
}
