using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

/// <summary>
/// Player roles: named kinds of player that GMs create, so the group's rules
/// can treat them differently. Every group has a default role (created as
/// "Player") that new members get; it can be renamed but not deleted. Any
/// member can list them; GMs manage them.
/// </summary>
[ApiController]
[Route("api/groups/{groupId:guid}/player-roles")]
[Authorize]
public class PlayerRolesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public PlayerRolesController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>The default role first, then the rest oldest first.</summary>
    [HttpGet]
    public async Task<ActionResult<List<PlayerRoleResponse>>> List(Guid groupId)
    {
        if (await GroupAccess.Membership(_db, groupId, User.RequireUserId()) is null)
        {
            return NotFound();
        }

        return await Query(_db.PlayerRoles.Where(r => r.GroupId == groupId)
            .OrderByDescending(r => r.IsDefault).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id)).ToListAsync();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PlayerRoleResponse>> Get(Guid groupId, Guid id)
    {
        if (await GroupAccess.Membership(_db, groupId, User.RequireUserId()) is null)
        {
            return NotFound();
        }

        var role = await Query(_db.PlayerRoles.Where(r => r.Id == id && r.GroupId == groupId)).FirstOrDefaultAsync();
        return role is null ? NotFound() : role;
    }

    /// <summary>{ name }. GMs. Names are unique in the group (case-sensitive).</summary>
    [HttpPost]
    public async Task<ActionResult<PlayerRoleResponse>> Create(Guid groupId, PlayerRoleRequest request)
    {
        var error = Validate(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await LockAsGm(groupId) is { } problem)
        {
            return problem;
        }

        if (await _db.PlayerRoles.CountAsync(r => r.GroupId == groupId) >= GroupAccess.MaxPlayerRoles)
        {
            return BadRequest($"A group can have at most {GroupAccess.MaxPlayerRoles} player roles.");
        }

        if (await _db.PlayerRoles.AnyAsync(r => r.GroupId == groupId && r.Name == request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        var role = new PlayerRole { GroupId = groupId, Name = request.Name, CreatedAt = _clock.GetUtcNow() };
        _db.PlayerRoles.Add(role);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();

        var response = await Query(_db.PlayerRoles.Where(r => r.Id == role.Id)).FirstAsync();
        return CreatedAtAction(nameof(Get), new { groupId, id = role.Id }, response);
    }

    /// <summary>{ name }: renames a role (the default one too). GMs.</summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PlayerRoleResponse>> Rename(Guid groupId, Guid id, PlayerRoleRequest request)
    {
        var error = Validate(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await LockAsGm(groupId) is { } problem)
        {
            return problem;
        }

        var role = await _db.PlayerRoles.FirstOrDefaultAsync(r => r.Id == id && r.GroupId == groupId);
        if (role is null)
        {
            return NotFound();
        }

        if (role.Name != request.Name)
        {
            if (await _db.PlayerRoles.AnyAsync(r => r.GroupId == groupId && r.Name == request.Name))
            {
                return Conflict(NameTaken(request.Name));
            }

            role.Name = request.Name;
            await _db.SaveChangesAsync();
        }

        await transaction.CommitAsync();
        return await Query(_db.PlayerRoles.Where(r => r.Id == id)).FirstAsync();
    }

    /// <summary>
    /// Deletes a role. GMs. Not the default role (409 DefaultRole). Its players
    /// get the default role and are notified.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid groupId, Guid id)
    {
        await using var transaction = await _db.Database.BeginTransactionAsync();
        if (await LockAsGm(groupId) is { } problem)
        {
            return problem;
        }

        var role = await _db.PlayerRoles.FirstOrDefaultAsync(r => r.Id == id && r.GroupId == groupId);
        if (role is null)
        {
            return NotFound();
        }

        if (role.IsDefault)
        {
            return Conflict(new ConflictResponse("DefaultRole", "The default player role can't be deleted. You can rename it."));
        }

        var defaultRole = await GroupAccess.DefaultRole(_db, groupId);
        var holders = await _db.GroupMembers.Where(m => m.GroupId == groupId && m.PlayerRoleId == id).ToListAsync();
        var actorId = User.RequireUserId();
        foreach (var member in holders)
        {
            member.PlayerRoleId = defaultRole.Id;
            if (member.Status == GroupMemberStatus.Active && member.Role == GroupRole.Player)
            {
                GroupAccess.Notify(_db, member.UserId, NotificationType.GroupRoleChanged, groupId, actorId);
            }
        }

        _db.PlayerRoles.Remove(role);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    /// <summary>Locks the group; returns a 404 or 403 NotGm if the caller isn't an active GM of it.</summary>
    private async Task<ActionResult?> LockAsGm(Guid groupId)
    {
        var group = await GroupAccess.Lock(_db, groupId);
        var me = group is null ? null : await GroupAccess.Membership(_db, groupId, User.RequireUserId());
        if (me is null)
        {
            return NotFound();
        }

        return me.Role == GroupRole.Gm ? null : GroupAccess.NotGm();
    }

    private IQueryable<PlayerRoleResponse> Query(IQueryable<PlayerRole> roles) =>
        roles.Select(r => new PlayerRoleResponse(r.Id, r.Name, r.IsDefault,
            _db.GroupMembers.Count(m => m.PlayerRoleId == r.Id && m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Player),
            r.CreatedAt));

    private string? Validate(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? "Name is required."
            : FieldValidation.CheckText<PlayerRole>(_db, nameof(PlayerRole.Name), name, "Name");

    private static ConflictResponse NameTaken(string name) =>
        new("NameConflict", $"This group already has a player role named '{name}'.");
}
