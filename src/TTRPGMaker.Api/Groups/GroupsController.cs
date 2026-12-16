using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

/// <summary>
/// Groups: anyone can create one and becomes its owner (and a GM). Only
/// members see a group. Any GM can rename it; only the owner can delete it or
/// hand it to another member.
/// </summary>
[ApiController]
[Route("api/groups")]
[Authorize]
public class GroupsController : ControllerBase
{
    private static readonly string[] PatchableFields = { "name", "description" };

    private readonly TTRPGMakerDbContext _db;
    private readonly TimeProvider _clock;

    public GroupsController(TTRPGMakerDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>The groups you're in, by name.</summary>
    [HttpGet]
    public async Task<ActionResult<List<GroupResponse>>> List()
    {
        var userId = User.RequireUserId();
        return await GroupAccess.Responses(_db, _db.Groups, userId);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<GroupResponse>> Get(Guid id)
    {
        var response = await GroupAccess.Load(_db, id, User.RequireUserId());
        return response is null ? NotFound() : response;
    }

    /// <summary>{ name, description? }. You become the owner and a GM; the group gets its default "Player" role.</summary>
    [HttpPost]
    public async Task<ActionResult<GroupResponse>> Create(CreateGroupRequest request)
    {
        var error = Validate(request.Name, request.Description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();
        var now = _clock.GetUtcNow();
        var group = new Group { Name = request.Name, Description = request.Description, OwnerId = userId, CreatedAt = now };
        var role = new PlayerRole { Group = group, Name = GroupAccess.DefaultRoleName, IsDefault = true, CreatedAt = now };
        _db.Groups.Add(group);
        _db.PlayerRoles.Add(role);
        _db.GroupMembers.Add(new GroupMember
        {
            Group = group,
            UserId = userId,
            Status = GroupMemberStatus.Active,
            Role = GroupRole.Gm,
            GmSince = now,
            PlayerRole = role,
            JoinedAt = now,
        });
        await _db.SaveChangesAsync();

        var response = (await GroupAccess.Load(_db, group.Id, userId))!;
        return CreatedAtAction(nameof(Get), new { id = group.Id }, response);
    }

    /// <summary>{ name, description } (both required, description may be null). GMs.</summary>
    [HttpPut("{id:guid}")]
    public Task<ActionResult<GroupResponse>> Update(Guid id, UpdateGroupRequest request) =>
        Apply(id, _ => (request.Name, request.Description, null));

    /// <summary>Any of { name, description }. GMs.</summary>
    [HttpPatch("{id:guid}")]
    public Task<ActionResult<GroupResponse>> Patch(Guid id, JsonElement body)
    {
        var patch = PatchBody.TryParse(body, PatchableFields, out var parseError);
        if (patch is null)
        {
            return Task.FromResult<ActionResult<GroupResponse>>(BadRequest(parseError));
        }

        return Apply(id, group =>
        {
            var name = group.Name;
            var description = group.Description;
            if (patch.Has("name") && !patch.TryGetString("name", allowNull: false, out name, out var nameError))
            {
                return (group.Name, group.Description, nameError);
            }

            if (patch.Has("description") && !patch.TryGetString("description", allowNull: true, out description, out var descriptionError))
            {
                return (group.Name, group.Description, descriptionError);
            }

            return (name!, description, null);
        });
    }

    private async Task<ActionResult<GroupResponse>> Apply(Guid id, Func<Group, (string Name, string? Description, string? Error)> change)
    {
        var userId = User.RequireUserId();
        var member = await GroupAccess.Membership(_db, id, userId);
        var group = await _db.Groups.FirstOrDefaultAsync(g => g.Id == id);
        if (member is null || group is null)
        {
            return NotFound();
        }

        if (member.Role != GroupRole.Gm)
        {
            return GroupAccess.NotGm();
        }

        var (name, description, error) = change(group);
        error ??= Validate(name, description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        group.Name = name;
        group.Description = description;
        await _db.SaveChangesAsync();
        return (await GroupAccess.Load(_db, id, userId))!;
    }

    /// <summary>Deletes the group and everything in it. Owner only.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = User.RequireUserId();
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, id);
        if (group is null || await GroupAccess.Membership(_db, id, userId) is null)
        {
            return NotFound();
        }

        if (group.OwnerId != userId)
        {
            return GroupAccess.NotOwner(group);
        }

        await _db.Groups.Where(g => g.Id == id).ExecuteDeleteAsync();
        await transaction.CommitAsync();
        return NoContent();
    }

    /// <summary>
    /// { userId }: makes another member the owner. Owner only. You become a
    /// player (with the player role you last had); they become a GM if they
    /// weren't one, and are notified.
    /// </summary>
    [HttpPost("{id:guid}/transfer-ownership")]
    public async Task<ActionResult<GroupResponse>> TransferOwnership(Guid id, TransferOwnershipRequest request)
    {
        var userId = User.RequireUserId();
        var now = _clock.GetUtcNow();
        await using var transaction = await _db.Database.BeginTransactionAsync();
        var group = await GroupAccess.Lock(_db, id);
        var me = group is null ? null : await GroupAccess.Membership(_db, id, userId);
        if (group is null || me is null)
        {
            return NotFound();
        }

        if (group.OwnerId != userId)
        {
            return GroupAccess.NotOwner(group);
        }

        if (request.UserId == userId)
        {
            return BadRequest("You already own this group.");
        }

        var heir = await GroupAccess.Membership(_db, id, request.UserId);
        if (heir is null)
        {
            return BadRequest("That user isn't a member of this group.");
        }

        group.OwnerId = heir.UserId;
        if (heir.Role != GroupRole.Gm)
        {
            heir.Role = GroupRole.Gm;
            heir.GmSince = now;
        }

        me.Role = GroupRole.Player;
        me.GmSince = null;
        me.PlayerRoleId ??= (await GroupAccess.DefaultRole(_db, id)).Id;
        await Selections.AddPlayer(_db, id, userId);
        GroupAccess.Notify(_db, heir.UserId, NotificationType.GroupOwnershipTransferred, id, userId);
        await _db.SaveChangesAsync();
        await transaction.CommitAsync();
        return (await GroupAccess.Load(_db, id, userId))!;
    }

    private string? Validate(string? name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        return FieldValidation.FirstError(
            FieldValidation.CheckText<Group>(_db, nameof(Group.Name), name, "Name"),
            FieldValidation.CheckText<Group>(_db, nameof(Group.Description), description, "Description"));
    }
}
