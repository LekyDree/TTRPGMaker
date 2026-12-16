using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

/// <summary>
/// Getting into a group. GMs invite users by username (the user accepts or
/// declines; these don't expire), or make join codes that anyone signed in
/// can use for 24 hours (an invite link is the code in a URL). Either way,
/// someone kicked after the invite or code was made can't use it.
/// </summary>
[ApiController]
[Authorize]
public class GroupInvitesController : ControllerBase
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int CodeLength = 10;

    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public GroupInvitesController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    // ----- Username invites -----

    /// <summary>Pending invites to the group, oldest first. GMs.</summary>
    [HttpGet("api/groups/{groupId:guid}/invites")]
    public async Task<ActionResult<List<GroupInviteResponse>>> List(Guid groupId)
    {
        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        return await Responses(_db.GroupInvites.Where(i => i.GroupId == groupId && i.Status == GroupInviteStatus.Pending));
    }

    /// <summary>
    /// { username }: invites a user. GMs. 409 AlreadyMember, 409 AlreadyInvited
    /// (a pending invite exists). The user is notified.
    /// </summary>
    [HttpPost("api/groups/{groupId:guid}/invites")]
    public async Task<ActionResult<GroupInviteResponse>> Invite(Guid groupId, InviteUserRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Username))
        {
            return BadRequest("A username is required.");
        }

        var actorId = User.RequireUserId();
        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await GroupAccess.Lock(_db, groupId) is null)
        {
            return NotFound();
        }

        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        var invitee = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username == request.Username);
        if (invitee is null)
        {
            return BadRequest($"There's no user named '{request.Username}'.");
        }

        if (await GroupAccess.Membership(_db, groupId, invitee.Id) is not null)
        {
            return Conflict(new ConflictResponse("AlreadyMember", $"{invitee.Username} is already in this group."));
        }

        if (await _db.GroupInvites.AnyAsync(i => i.GroupId == groupId && i.UserId == invitee.Id && i.Status == GroupInviteStatus.Pending))
        {
            return Conflict(new ConflictResponse("AlreadyInvited", $"{invitee.Username} already has an invite waiting."));
        }

        var invite = new GroupInvite
        {
            GroupId = groupId,
            UserId = invitee.Id,
            InvitedById = actorId,
            Status = GroupInviteStatus.Pending,
            CreatedAt = _clock.GetUtcNow(),
        };
        _db.GroupInvites.Add(invite);
        GroupAccess.Notify(_db, invitee.Id, NotificationType.GroupInvite, groupId, actorId);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        var response = (await Responses(_db.GroupInvites.Where(i => i.Id == invite.Id))).Single();
        return CreatedAtAction(nameof(Get), new { id = invite.Id }, response);
    }

    /// <summary>Takes back a pending invite. GMs. Its notification is removed.</summary>
    [HttpDelete("api/groups/{groupId:guid}/invites/{id:guid}")]
    public async Task<IActionResult> Cancel(Guid groupId, Guid id)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await GroupAccess.Lock(_db, groupId) is null)
        {
            return NotFound();
        }

        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        var invite = await _db.GroupInvites.FirstOrDefaultAsync(i => i.Id == id && i.GroupId == groupId);
        if (invite is null)
        {
            return NotFound();
        }

        if (invite.Status == GroupInviteStatus.Pending)
        {
            invite.Status = GroupInviteStatus.Canceled;
            invite.RespondedAt = _clock.GetUtcNow();
            await _db.Notifications
                .Where(n => n.UserId == invite.UserId && n.GroupId == groupId && n.Type == NotificationType.GroupInvite)
                .ExecuteDeleteAsync();
            await _db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return NoContent();
    }

    /// <summary>Your pending invites, newest first.</summary>
    [HttpGet("api/users/me/group-invites")]
    public async Task<ActionResult<List<GroupInviteResponse>>> Mine()
    {
        var userId = User.RequireUserId();
        var rows = await Responses(_db.GroupInvites.Where(i => i.UserId == userId && i.Status == GroupInviteStatus.Pending));
        rows.Reverse();
        return rows;
    }

    /// <summary>One of your invites (any status).</summary>
    [HttpGet("api/group-invites/{id:guid}")]
    public async Task<ActionResult<GroupInviteResponse>> Get(Guid id)
    {
        var userId = User.RequireUserId();
        var rows = await Responses(_db.GroupInvites.Where(i => i.Id == id && i.UserId == userId));
        return rows.Count == 0 ? NotFound() : rows[0];
    }

    /// <summary>
    /// Accepts your invite and joins the group (as a player; with your old
    /// player role if you were in it before). Returns the group. 409
    /// InviteClosed if it was declined or canceled, 409 KickedSinceInvite.
    /// </summary>
    [HttpPost("api/group-invites/{id:guid}/accept")]
    public async Task<ActionResult<GroupResponse>> Accept(Guid id)
    {
        var userId = User.RequireUserId();
        var groupId = await _db.GroupInvites.Where(i => i.Id == id && i.UserId == userId).Select(i => (Guid?)i.GroupId).FirstOrDefaultAsync();
        if (groupId is null)
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, groupId.Value);
        var invite = await _db.GroupInvites.FirstOrDefaultAsync(i => i.Id == id);
        if (group is null || invite is null)
        {
            return NotFound();
        }

        if (invite.Status == GroupInviteStatus.Accepted && await GroupAccess.Membership(_db, group.Id, userId) is not null)
        {
            return (await GroupAccess.Load(_db, group.Id, userId))!;
        }

        if (invite.Status != GroupInviteStatus.Pending)
        {
            return Conflict(new ConflictResponse("InviteClosed", "This invite is no longer open."));
        }

        if (await GroupAccess.KickedSince(_db, group.Id, userId, invite.CreatedAt))
        {
            return Conflict(GroupAccess.KickedProblem());
        }

        var now = _clock.GetUtcNow();
        await GroupAccess.Join(_db, group, userId, now);
        invite.Status = GroupInviteStatus.Accepted;
        invite.RespondedAt = now;
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return (await GroupAccess.Load(_db, group.Id, userId))!;
    }

    /// <summary>Declines your invite. 409 InviteClosed unless it's pending (declining twice is fine).</summary>
    [HttpPost("api/group-invites/{id:guid}/decline")]
    public async Task<ActionResult<GroupInviteResponse>> Decline(Guid id)
    {
        var userId = User.RequireUserId();
        var status = await _db.GroupInvites.Where(i => i.Id == id && i.UserId == userId).Select(i => (GroupInviteStatus?)i.Status).FirstOrDefaultAsync();
        if (status is null)
        {
            return NotFound();
        }

        // Only a pending invite changes (an accept in a race wins).
        var now = _clock.GetUtcNow();
        var updated = status == GroupInviteStatus.Pending && await _db.GroupInvites
            .Where(i => i.Id == id && i.Status == GroupInviteStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Status, GroupInviteStatus.Declined)
                .SetProperty(i => i.RespondedAt, now)) == 1;
        if (!updated && status != GroupInviteStatus.Declined)
        {
            return Conflict(new ConflictResponse("InviteClosed", "This invite is no longer open."));
        }

        return (await Responses(_db.GroupInvites.Where(i => i.Id == id))).Single();
    }

    // ----- Join codes and links -----

    /// <summary>The group's codes that haven't expired, newest first. GMs.</summary>
    [HttpGet("api/groups/{groupId:guid}/invite-codes")]
    public async Task<ActionResult<List<InviteCodeResponse>>> Codes(Guid groupId)
    {
        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        var now = _clock.GetUtcNow();
        return await CodeResponses(_db.GroupInviteCodes.Where(c => c.GroupId == groupId && c.ExpiresAt > now));
    }

    /// <summary>Makes a code that works for 24 hours. GMs. At most 20 unexpired codes per group.</summary>
    [HttpPost("api/groups/{groupId:guid}/invite-codes")]
    public async Task<ActionResult<InviteCodeResponse>> CreateCode(Guid groupId)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await GroupAccess.Lock(_db, groupId) is null)
        {
            return NotFound();
        }

        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        var now = _clock.GetUtcNow();
        await _db.GroupInviteCodes.Where(c => c.GroupId == groupId && c.ExpiresAt <= now).ExecuteDeleteAsync();
        if (await _db.GroupInviteCodes.CountAsync(c => c.GroupId == groupId) >= GroupAccess.MaxActiveCodes)
        {
            return BadRequest($"A group can have at most {GroupAccess.MaxActiveCodes} codes at a time. Revoke one first.");
        }

        var code = new GroupInviteCode
        {
            GroupId = groupId,
            Code = RandomNumberGenerator.GetString(CodeAlphabet, CodeLength),
            CreatedById = User.RequireUserId(),
            CreatedAt = now,
            ExpiresAt = now + GroupAccess.CodeLifetime,
        };
        _db.GroupInviteCodes.Add(code);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something went wrong making the code. Please try again."));
        }

        await transaction.CommitAsync();
        var response = (await CodeResponses(_db.GroupInviteCodes.Where(c => c.Id == code.Id))).Single();
        return Created($"/api/invite-codes/{code.Code}", response);
    }

    /// <summary>Revokes a code. GMs. Idempotent.</summary>
    [HttpDelete("api/groups/{groupId:guid}/invite-codes/{id:guid}")]
    public async Task<IActionResult> RevokeCode(Guid groupId, Guid id)
    {
        if (await RequireGm(groupId) is { } problem)
        {
            return problem;
        }

        await _db.GroupInviteCodes.Where(c => c.Id == id && c.GroupId == groupId).ExecuteDeleteAsync();
        return NoContent();
    }

    /// <summary>
    /// What a code or link leads to, for the accept/decline popup. Any signed-in
    /// user. 404 if it doesn't exist or has expired; 409 KickedSinceInvite.
    /// Declining needs no request.
    /// </summary>
    [HttpGet("api/invite-codes/{code}")]
    public async Task<ActionResult<InviteCodePreview>> PreviewCode(string code)
    {
        var userId = User.RequireUserId();
        var row = await FindCode(code);
        if (row is null)
        {
            return NotFound();
        }

        if (await GroupAccess.KickedSince(_db, row.GroupId, userId, row.CreatedAt))
        {
            return Conflict(GroupAccess.KickedProblem());
        }

        return new InviteCodePreview(row.Code, await GroupAccess.Preview(_db, row.GroupId), row.ExpiresAt,
            await GroupAccess.Membership(_db, row.GroupId, userId) is not null);
    }

    /// <summary>
    /// Joins the group with a code (as a player; with your old player role if
    /// you were in it before). Returns the group; already being a member is fine.
    /// </summary>
    [HttpPost("api/invite-codes/{code}/accept")]
    public async Task<ActionResult<GroupResponse>> AcceptCode(string code)
    {
        var userId = User.RequireUserId();
        var found = await FindCode(code);
        if (found is null)
        {
            return NotFound();
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, found.GroupId);
        var row = await FindCode(code); // still there once the group is locked (not revoked or expired meanwhile)
        if (group is null || row is null)
        {
            return NotFound();
        }

        if (await GroupAccess.KickedSince(_db, group.Id, userId, row.CreatedAt))
        {
            return Conflict(GroupAccess.KickedProblem());
        }

        await GroupAccess.Join(_db, group, userId, _clock.GetUtcNow());
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return (await GroupAccess.Load(_db, group.Id, userId))!;
    }

    // ----- Helpers -----

    private async Task<GroupInviteCode?> FindCode(string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length == 0 || normalized.Length > CodeLength || normalized.Any(ch => !CodeAlphabet.Contains(ch)))
        {
            return null;
        }

        var now = _clock.GetUtcNow();
        return await _db.GroupInviteCodes.AsNoTracking().FirstOrDefaultAsync(c => c.Code == normalized && c.ExpiresAt > now);
    }

    /// <summary>404 unless the caller is an active member, 403 NotGm unless a GM; otherwise null.</summary>
    private async Task<ActionResult?> RequireGm(Guid groupId)
    {
        var me = await GroupAccess.Membership(_db, groupId, User.RequireUserId());
        if (me is null)
        {
            return NotFound();
        }

        return me.Role == GroupRole.Gm ? null : GroupAccess.NotGm();
    }

    private async Task<List<GroupInviteResponse>> Responses(IQueryable<GroupInvite> invites)
    {
        var rows = await invites
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => new
            {
                i.Id, i.GroupId, GroupName = i.Group.Name, GroupDescription = i.Group.Description,
                MemberCount = i.Group.Members.Count(m => m.Status == GroupMemberStatus.Active), Orphaned = i.Group.OwnerId == null,
                i.UserId, Username = i.User.Username, i.InvitedById, InvitedByName = i.InvitedBy!.Username,
                i.Status, i.CreatedAt, i.RespondedAt,
            })
            .ToListAsync();
        return rows.Select(r => new GroupInviteResponse(r.Id,
            new GroupPreview(r.GroupId, r.GroupName, r.GroupDescription, r.MemberCount, r.Orphaned),
            new UserRef(r.UserId, r.Username),
            r.InvitedById is { } by ? new UserRef(by, r.InvitedByName) : null,
            r.Status, r.CreatedAt, r.RespondedAt)).ToList();
    }

    private async Task<List<InviteCodeResponse>> CodeResponses(IQueryable<GroupInviteCode> codes)
    {
        var rows = await codes
            .OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Code, c.CreatedById, CreatedByName = c.CreatedBy!.Username, c.CreatedAt, c.ExpiresAt })
            .ToListAsync();
        return rows.Select(r => new InviteCodeResponse(r.Id, r.Code,
            r.CreatedById is { } by ? new UserRef(by, r.CreatedByName) : null, r.CreatedAt, r.ExpiresAt)).ToList();
    }
}
