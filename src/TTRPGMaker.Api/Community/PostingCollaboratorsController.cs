using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

/// <summary>
/// Collaborators on a posting. The publisher invites them on a draft (or a
/// pending version); each must accept before it can be published.
/// Collaborators can only accept, decline, or remove themselves.
/// </summary>
[ApiController]
[Authorize]
public class PostingCollaboratorsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public PostingCollaboratorsController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Accepted collaborators (everyone, in every state, for the publisher and collaborators).</summary>
    [HttpGet("api/postings/{id:guid}/collaborators")]
    [AllowAnonymous]
    public async Task<ActionResult<List<CollaboratorResponse>>> List(Guid id)
    {
        var userId = User.GetUserId();
        if (!await PostingQueries.Visible(_db, userId).AnyAsync(p => p.Id == id))
        {
            return NotFound();
        }

        var insider = await PostingQueries.IsInsider(_db, id, userId);
        var rows = await _db.PostingCollaborators.AsNoTracking()
            .Include(c => c.User)
            .Where(c => c.PostingId == id && (insider || c.Status == CollaboratorStatus.Accepted))
            .OrderBy(c => c.InvitedAt).ThenBy(c => c.Id)
            .ToListAsync();
        return rows.Select(PostingQueries.ToResponse).ToList();
    }

    /// <summary>Invites a user: { "username": "..." }. Only while the posting has a draft waiting to be published.</summary>
    [HttpPost("api/postings/{id:guid}/collaborators")]
    public async Task<ActionResult<CollaboratorResponse>> Invite(Guid id, InviteCollaboratorRequest request)
    {
        var userId = User.RequireUserId();
        var posting = await _db.Postings.FirstOrDefaultAsync(p => p.Id == id && p.PublisherId == userId && p.Status != PostingStatus.Deleted);
        if (posting is null)
        {
            return NotFound();
        }

        if (posting.Status == PostingStatus.Removed)
        {
            return Conflict(new ConflictResponse("PostingRemoved", "Moderators removed this posting, so it can't be changed."));
        }

        if (await Moderation.Suspensions.Check(_db, userId, _clock) is { } suspended)
        {
            return suspended;
        }

        if (!await _db.PostingVersions.AnyAsync(v => v.PostingId == id && v.PublishedAt == null))
        {
            return Conflict(new ConflictResponse("NothingToPublish",
                "Collaborators are invited with a draft. Add a new version that invites them instead."));
        }

        var (users, error) = await PostingPublishing.FindCollaborators(_db, userId,
            request.Username is null ? null : new List<string> { request.Username }, _clock.GetUtcNow(), id);
        if (error is not null || users.Count == 0)
        {
            return BadRequest(error ?? "A username is required.");
        }

        if (await _db.PostingCollaborators.CountAsync(c => c.PostingId == id) >= PostingPublishing.MaxCollaborators)
        {
            return BadRequest($"A posting can have at most {PostingPublishing.MaxCollaborators} collaborators.");
        }

        await PostingPublishing.Invite(_db, id, userId, users);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation() || ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while inviting. Please try again."));
        }

        var row = await _db.PostingCollaborators.AsNoTracking().Include(c => c.User)
            .FirstAsync(c => c.PostingId == id && c.UserId == users[0].Id);
        return PostingQueries.ToResponse(row);
    }

    /// <summary>Accepts your invite. Only while there's a draft waiting.</summary>
    [HttpPost("api/postings/{id:guid}/collaborators/me/accept")]
    public Task<ActionResult<CollaboratorResponse>> Accept(Guid id) => Respond(id, CollaboratorStatus.Accepted);

    /// <summary>Declines your invite. An accepted collaborator removes themself instead (DELETE).</summary>
    [HttpPost("api/postings/{id:guid}/collaborators/me/decline")]
    public Task<ActionResult<CollaboratorResponse>> Decline(Guid id) => Respond(id, CollaboratorStatus.Declined);

    private async Task<ActionResult<CollaboratorResponse>> Respond(Guid id, CollaboratorStatus status)
    {
        var userId = User.RequireUserId();
        var row = await _db.PostingCollaborators
            .Include(c => c.User)
            .Include(c => c.Posting)
            .FirstOrDefaultAsync(c => c.PostingId == id && c.UserId == userId && c.Posting.Status != PostingStatus.Deleted);
        if (row is null)
        {
            return NotFound();
        }

        if (row.Status == status)
        {
            return PostingQueries.ToResponse(row);
        }

        if (row.Status == CollaboratorStatus.Accepted)
        {
            return Conflict(new ConflictResponse("AlreadyAccepted",
                "You've already accepted. To stop being a collaborator, remove yourself instead."));
        }

        if (!await _db.PostingVersions.AnyAsync(v => v.PostingId == id && v.PublishedAt == null))
        {
            return Conflict(new ConflictResponse("NothingToPublish", "This invite is no longer waiting on anything."));
        }

        row.Status = status;
        row.RespondedAt = DateTimeOffset.UtcNow;

        if (row.Posting.PublisherId is { } publisherId)
        {
            _db.Notifications.Add(new Notification
            {
                UserId = publisherId,
                Type = status == CollaboratorStatus.Accepted ? NotificationType.CollaborationAccepted : NotificationType.CollaborationDeclined,
                PostingId = id,
                ActorId = userId,
            });
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound();
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return NotFound(); // the draft was discarded meanwhile
        }

        return PostingQueries.ToResponse(row);
    }

    /// <summary>
    /// Removes a collaborator. You can always remove yourself, which also
    /// removes your credit for this posting (everywhere it was passed on to).
    /// The publisher can remove collaborators who haven't accepted.
    /// </summary>
    [HttpDelete("api/postings/{id:guid}/collaborators/{collaboratorId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid collaboratorId)
    {
        var userId = User.RequireUserId();
        var row = await _db.PostingCollaborators
            .Include(c => c.Posting)
            .FirstOrDefaultAsync(c => c.PostingId == id && c.UserId == collaboratorId);
        if (row is null)
        {
            return NotFound();
        }

        var self = collaboratorId == userId;
        var isPublisher = row.Posting.PublisherId == userId;
        if (!self && !isPublisher)
        {
            return NotFound();
        }

        if (!self && row.Status == CollaboratorStatus.Accepted)
        {
            return Conflict(new ConflictResponse("CollaboratorAccepted",
                "An accepted collaborator can only be removed by themself."));
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        await _db.PostingCollaborators.Where(c => c.Id == row.Id).ExecuteDeleteAsync();

        if (self)
        {
            await _db.PostingCredits
                .Where(c => c.ViaPostingId == id && c.CreditedUserId == userId && c.Role == CreditRole.Collaborator)
                .ExecuteDeleteAsync();

            if (row.Status == CollaboratorStatus.Accepted && row.Posting.PublisherId is { } publisherId)
            {
                _db.Notifications.Add(new Notification
                {
                    UserId = publisherId, Type = NotificationType.CollaboratorLeft, PostingId = id, ActorId = userId,
                });
                await _db.SaveChangesAsync();
            }
        }

        await transaction.CommitAsync();
        return NoContent();
    }

    /// <summary>Postings you've been invited to collaborate on. ?status=Pending|Accepted|Declined filters.</summary>
    [HttpGet("api/users/me/collaborations")]
    public async Task<ActionResult<List<CollaborationInvite>>> Mine([FromQuery] CollaboratorStatus? status = null)
    {
        var userId = User.RequireUserId();
        var query = _db.PostingCollaborators.Where(c => c.UserId == userId && c.Posting.Status != PostingStatus.Deleted);
        if (status is not null)
        {
            query = query.Where(c => c.Status == status);
        }

        var rows = await query
            .OrderByDescending(c => c.InvitedAt).ThenBy(c => c.Id)
            .Select(c => new
            {
                c.PostingId, c.Posting.Kind, c.Posting.Name, PostingStatus = c.Posting.Status, c.Status, c.InvitedAt,
                PublisherId = (Guid?)c.Posting.Publisher!.Id, PublisherName = c.Posting.Publisher!.Username,
            })
            .ToListAsync();
        return rows.Select(r => new CollaborationInvite(r.PostingId, r.Kind,
            PostingQueries.NameFor(r.PostingStatus, r.PublisherId, r.Name, userId),
            r.PublisherId is { } pid ? new UserRef(pid, r.PublisherName) : null, r.Status, r.InvitedAt)).ToList();
    }
}
