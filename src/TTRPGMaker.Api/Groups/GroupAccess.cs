using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

/// <summary>
/// Shared group logic: who is a member, locking, joining, responses, and what
/// happens to groups when an account is deleted. Groups are private, so a
/// group you're not an active member of is a 404. Every write that changes
/// membership or roles runs in a transaction and locks the group row first
/// (<see cref="Lock"/>), so two changes to the same group take turns.
/// </summary>
public static class GroupAccess
{
    public const int MaxPlayerRoles = 50;
    public const int MaxActiveCodes = 20;
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromHours(24);
    public const string DefaultRoleName = "Player";

    /// <summary>The group row, locked FOR UPDATE and tracked.</summary>
    public static async Task<Group?> Lock(TTRPGMakerDbContext db, Guid id) =>
        (await db.Groups.FromSqlInterpolated($"SELECT * FROM \"Groups\" WHERE \"Id\" = {id} FOR UPDATE").ToListAsync()).FirstOrDefault();

    /// <summary>The user's active membership (tracked), or null.</summary>
    public static Task<GroupMember?> Membership(TTRPGMakerDbContext db, Guid groupId, Guid userId) =>
        db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId && m.Status == GroupMemberStatus.Active);

    public static Task<PlayerRole> DefaultRole(TTRPGMakerDbContext db, Guid groupId) =>
        db.PlayerRoles.FirstAsync(r => r.GroupId == groupId && r.IsDefault);

    public static ObjectResult Forbidden(string code, string message) =>
        new(new ConflictResponse(code, message)) { StatusCode = StatusCodes.Status403Forbidden };

    public static ObjectResult NotGm() => Forbidden("NotGm", "Only GMs can do this.");

    public static ObjectResult NotOwner(Group group) => Forbidden("NotOwner", group.OwnerId is null
        ? "This group has no owner (the owner deleted their account), so nobody can do this."
        : "Only the group's owner can do this.");

    public static void Notify(TTRPGMakerDbContext db, Guid userId, NotificationType type, Guid groupId, Guid? actorId) =>
        db.Notifications.Add(new Notification { UserId = userId, Type = type, GroupId = groupId, ActorId = actorId });

    /// <summary>
    /// Adds the user to the locked group, or brings them back: they rejoin as a
    /// player with the player role they had. Their other pending invites to
    /// the group are canceled. Returns false if they're already a member.
    /// Doesn't save.
    /// </summary>
    public static async Task<bool> Join(TTRPGMakerDbContext db, Group group, Guid userId, DateTimeOffset now)
    {
        var member = await db.GroupMembers.FirstOrDefaultAsync(m => m.GroupId == group.Id && m.UserId == userId);
        if (member?.Status == GroupMemberStatus.Active)
        {
            return false;
        }

        var defaultRoleId = (await DefaultRole(db, group.Id)).Id;
        if (member is null)
        {
            db.GroupMembers.Add(new GroupMember
            {
                GroupId = group.Id,
                UserId = userId,
                Status = GroupMemberStatus.Active,
                Role = GroupRole.Player,
                PlayerRoleId = defaultRoleId,
                JoinedAt = now,
            });
        }
        else
        {
            member.Status = GroupMemberStatus.Active;
            member.Role = GroupRole.Player;
            member.GmSince = null;
            member.PlayerRoleId ??= defaultRoleId;
            member.JoinedAt = now;
            member.LeftAt = null;
        }

        await db.GroupInvites
            .Where(i => i.GroupId == group.Id && i.UserId == userId && i.Status == GroupInviteStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Status, GroupInviteStatus.Canceled)
                .SetProperty(i => i.RespondedAt, now));

        // Player Selection settings that list players one by one: a newcomer gets
        // the "new players" side; someone rejoining keeps their old place.
        await Selections.AddPlayer(db, group.Id, userId);
        return true;
    }

    /// <summary>True if the user was kicked after the invite or code was made, so it doesn't work for them.</summary>
    public static Task<bool> KickedSince(TTRPGMakerDbContext db, Guid groupId, Guid userId, DateTimeOffset inviteCreatedAt) =>
        db.GroupMembers.AnyAsync(m => m.GroupId == groupId && m.UserId == userId && m.KickedAt != null && m.KickedAt >= inviteCreatedAt);

    public static ConflictResponse KickedProblem() =>
        new("KickedSinceInvite", "You were removed from this group after this invite was made. Ask a GM for a new one.");

    // ----- Responses -----

    public static async Task<GroupResponse?> Load(TTRPGMakerDbContext db, Guid groupId, Guid userId) =>
        (await Responses(db, db.Groups.Where(g => g.Id == groupId), userId)).FirstOrDefault();

    /// <summary>The user's view of each group in the query that they're an active member of.</summary>
    public static async Task<List<GroupResponse>> Responses(TTRPGMakerDbContext db, IQueryable<Group> groups, Guid userId)
    {
        var rows = await groups
            .SelectMany(g => g.Members.Where(m => m.UserId == userId && m.Status == GroupMemberStatus.Active), (g, m) => new { g, m })
            .OrderBy(x => x.g.Name).ThenBy(x => x.g.Id)
            .Select(x => new
            {
                x.g.Id, x.g.Name, x.g.Description, x.g.OwnerId, OwnerName = x.g.Owner!.Username, x.g.OrphanedAt, x.g.CreatedAt,
                MemberCount = x.g.Members.Count(m => m.Status == GroupMemberStatus.Active),
                x.m.Role, x.m.PlayerRoleId, PlayerRoleName = x.m.PlayerRole!.Name, x.m.JoinedAt,
            })
            .ToListAsync();

        return rows.Select(r => new GroupResponse(r.Id, r.Name, r.Description,
            r.OwnerId is { } o ? new UserRef(o, r.OwnerName) : null,
            r.OwnerId is null, r.OrphanedAt, r.CreatedAt, r.MemberCount,
            new MyMembership(r.Role,
                r.Role == GroupRole.Player && r.PlayerRoleId is { } pr ? new PlayerRoleRef(pr, r.PlayerRoleName) : null,
                r.OwnerId == userId, r.JoinedAt))).ToList();
    }

    public static Task<GroupPreview> Preview(TTRPGMakerDbContext db, Guid groupId) =>
        db.Groups.Where(g => g.Id == groupId)
            .Select(g => new GroupPreview(g.Id, g.Name, g.Description,
                g.Members.Count(m => m.Status == GroupMemberStatus.Active), g.OwnerId == null))
            .FirstAsync();

    // ----- Account deletion -----

    /// <summary>
    /// Before a user is deleted: each group they own passes to the GM appointed
    /// longest ago (who is notified), or is orphaned if there's no other GM.
    /// Returns the groups they were an active member of, for
    /// <see cref="DeleteAbandoned"/> after the user is gone. Saves.
    /// </summary>
    public static async Task<List<Guid>> HandOver(TTRPGMakerDbContext db, Guid userId, DateTimeOffset now)
    {
        var owned = await db.Groups.FromSqlInterpolated($"SELECT * FROM \"Groups\" WHERE \"OwnerId\" = {userId} FOR UPDATE").ToListAsync();
        foreach (var group in owned)
        {
            var heir = await db.GroupMembers
                .Where(m => m.GroupId == group.Id && m.UserId != userId && m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Gm)
                .OrderBy(m => m.GmSince).ThenBy(m => m.JoinedAt).ThenBy(m => m.Id)
                .FirstOrDefaultAsync();
            if (heir is null)
            {
                group.OwnerId = null;
                group.OrphanedAt = now;
            }
            else
            {
                group.OwnerId = heir.UserId;
                Notify(db, heir.UserId, NotificationType.GroupOwnershipTransferred, group.Id, null);
            }
        }

        await db.SaveChangesAsync();
        return await db.GroupMembers
            .Where(m => m.UserId == userId && m.Status == GroupMemberStatus.Active)
            .Select(m => m.GroupId)
            .ToListAsync();
    }

    /// <summary>Deletes those of the groups that are orphaned and have no active members left.</summary>
    public static Task DeleteAbandoned(TTRPGMakerDbContext db, IReadOnlyCollection<Guid> groupIds) =>
        db.Groups
            .Where(g => groupIds.Contains(g.Id) && g.OwnerId == null && !g.Members.Any(m => m.Status == GroupMemberStatus.Active))
            .ExecuteDeleteAsync();
}
