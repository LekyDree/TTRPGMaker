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
/// A group's members. The owner moves people between Player and GM; any GM
/// gives players their player role. GMs kick players; only the owner kicks
/// GMs. Anyone but the owner can leave. People who leave or are kicked keep
/// their membership row and get their player role back if they rejoin (as a
/// player).
/// </summary>
[ApiController]
[Route("api/groups/{groupId:guid}/members")]
[Authorize]
public class GroupMembersController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public GroupMembersController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Active members: the owner, then GMs (longest-serving first), then players by username.</summary>
    [HttpGet]
    public async Task<ActionResult<List<GroupMemberResponse>>> List(Guid groupId)
    {
        var userId = User.RequireUserId();
        if (await GroupAccess.Membership(_db, groupId, userId) is null)
        {
            return NotFound();
        }

        var ownerId = await _db.Groups.Where(g => g.Id == groupId).Select(g => g.OwnerId).FirstAsync();
        var rows = await Query(groupId).ToListAsync();
        return rows
            .OrderByDescending(m => m.User.Id == ownerId)
            .ThenByDescending(m => m.Role == GroupRole.Gm)
            .ThenBy(m => m.GmSince)
            .ThenBy(m => m.User.Username, StringComparer.Ordinal)
            .ToList();
    }

    [HttpGet("{userId:guid}")]
    public async Task<ActionResult<GroupMemberResponse>> Get(Guid groupId, Guid userId)
    {
        if (await GroupAccess.Membership(_db, groupId, User.RequireUserId()) is null)
        {
            return NotFound();
        }

        var response = await Respond(groupId, userId);
        return response is null ? NotFound() : response;
    }

    /// <summary>{ role: Player | Gm }. Owner only, not on themself. The member is notified.</summary>
    [HttpPut("{userId:guid}/role")]
    public async Task<ActionResult<GroupMemberResponse>> ChangeRole(Guid groupId, Guid userId, ChangeRoleRequest request)
    {
        var actorId = User.RequireUserId();
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, groupId);
        if (group is null || await GroupAccess.Membership(_db, groupId, actorId) is null)
        {
            return NotFound();
        }

        if (group.OwnerId != actorId)
        {
            return GroupAccess.NotOwner(group);
        }

        if (userId == actorId)
        {
            return BadRequest("The owner is always a GM.");
        }

        var member = await GroupAccess.Membership(_db, groupId, userId);
        if (member is null)
        {
            return NotFound();
        }

        if (member.Role != request.Role)
        {
            member.Role = request.Role;
            if (request.Role == GroupRole.Gm)
            {
                member.GmSince = _clock.GetUtcNow();
            }
            else
            {
                member.GmSince = null;
                member.PlayerRoleId ??= (await GroupAccess.DefaultRole(_db, groupId)).Id;
                await Selections.AddPlayer(_db, groupId, userId);
            }

            GroupAccess.Notify(_db, userId, NotificationType.GroupRoleChanged, groupId, actorId);
            await _db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return (await Respond(groupId, userId))!;
    }

    /// <summary>{ playerRoleId }: gives a player one of the group's player roles. GMs. The player is notified.</summary>
    [HttpPut("{userId:guid}/player-role")]
    public async Task<ActionResult<GroupMemberResponse>> ChangePlayerRole(Guid groupId, Guid userId, ChangePlayerRoleRequest request)
    {
        var actorId = User.RequireUserId();
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, groupId);
        var actor = group is null ? null : await GroupAccess.Membership(_db, groupId, actorId);
        if (group is null || actor is null)
        {
            return NotFound();
        }

        if (actor.Role != GroupRole.Gm)
        {
            return GroupAccess.NotGm();
        }

        var member = await GroupAccess.Membership(_db, groupId, userId);
        if (member is null)
        {
            return NotFound();
        }

        if (member.Role != GroupRole.Player)
        {
            return Conflict(new ConflictResponse("NotAPlayer", "GMs don't have a player role. Make them a player first."));
        }

        if (!await _db.PlayerRoles.AnyAsync(r => r.Id == request.PlayerRoleId && r.GroupId == groupId))
        {
            return BadRequest("That player role isn't in this group.");
        }

        if (member.PlayerRoleId != request.PlayerRoleId)
        {
            member.PlayerRoleId = request.PlayerRoleId;
            GroupAccess.Notify(_db, userId, NotificationType.GroupRoleChanged, groupId, actorId);
            await _db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return (await Respond(groupId, userId))!;
    }

    /// <summary>Leaves the group. The owner can't (transfer ownership or delete the group instead).</summary>
    [HttpDelete("me")]
    public async Task<IActionResult> Leave(Guid groupId)
    {
        var userId = User.RequireUserId();
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, groupId);
        var me = group is null ? null : await GroupAccess.Membership(_db, groupId, userId);
        if (group is null || me is null)
        {
            return NotFound();
        }

        if (group.OwnerId == userId)
        {
            return Conflict(new ConflictResponse("OwnerCantLeave",
                "The owner can't leave. Transfer ownership to another member, or delete the group."));
        }

        me.Status = GroupMemberStatus.Left;
        me.Role = GroupRole.Player;
        me.GmSince = null;
        me.LeftAt = _clock.GetUtcNow();
        await _db.SaveChangesAsync();
        await GroupAccess.DeleteAbandoned(_db, new[] { groupId });
        await transaction.CommitAsync();
        return NoContent();
    }

    /// <summary>
    /// Kicks a member. GMs can kick players; only the owner can kick GMs.
    /// Invites made before the kick stop working for them. They're notified.
    /// </summary>
    [HttpDelete("{userId:guid}")]
    public async Task<IActionResult> Kick(Guid groupId, Guid userId)
    {
        var actorId = User.RequireUserId();
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, groupId);
        var actor = group is null ? null : await GroupAccess.Membership(_db, groupId, actorId);
        if (group is null || actor is null)
        {
            return NotFound();
        }

        if (actor.Role != GroupRole.Gm)
        {
            return GroupAccess.NotGm();
        }

        if (userId == actorId)
        {
            return BadRequest("To leave the group, use DELETE .../members/me.");
        }

        var member = await GroupAccess.Membership(_db, groupId, userId);
        if (member is null)
        {
            return NotFound();
        }

        if (group.OwnerId == userId)
        {
            return Conflict(new ConflictResponse("CantKickOwner", "The owner can't be kicked."));
        }

        if (member.Role == GroupRole.Gm && group.OwnerId != actorId)
        {
            return GroupAccess.NotOwner(group);
        }

        var now = _clock.GetUtcNow();
        member.Status = GroupMemberStatus.Kicked;
        member.Role = GroupRole.Player;
        member.GmSince = null;
        member.LeftAt = now;
        member.KickedAt = now;
        GroupAccess.Notify(_db, userId, NotificationType.GroupKicked, groupId, actorId);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    private IQueryable<GroupMemberResponse> Query(Guid groupId) =>
        _db.GroupMembers
            .Where(m => m.GroupId == groupId && m.Status == GroupMemberStatus.Active)
            .Select(m => new GroupMemberResponse(
                new UserRef(m.UserId, m.User.Username),
                m.Role,
                m.Role == GroupRole.Player && m.PlayerRoleId != null ? new PlayerRoleRef(m.PlayerRole!.Id, m.PlayerRole.Name) : null,
                m.Group.OwnerId == m.UserId,
                m.JoinedAt,
                m.GmSince));

    private Task<GroupMemberResponse?> Respond(Guid groupId, Guid userId) =>
        _db.GroupMembers
            .Where(m => m.GroupId == groupId && m.UserId == userId && m.Status == GroupMemberStatus.Active)
            .Select(m => new GroupMemberResponse(
                new UserRef(m.UserId, m.User.Username),
                m.Role,
                m.Role == GroupRole.Player && m.PlayerRoleId != null ? new PlayerRoleRef(m.PlayerRole!.Id, m.PlayerRole.Name) : null,
                m.Group.OwnerId == m.UserId,
                m.JoinedAt,
                m.GmSince))
            .FirstOrDefaultAsync();
}
