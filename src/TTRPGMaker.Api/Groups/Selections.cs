using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

/// <summary>
/// Sets a Player Selection Pattern setting (PUT replaces it).
/// Mode Nobody / AllPlayers: nothing else. PlayerRoles: playerRoleIds (the
/// group's roles to restrict). Players: restrictedPlayerIds (every other
/// current player is not restricted), and optionally newPlayersRestricted;
/// left out, it keeps its current value, except that it turns on when the
/// setting goes from restricting nobody to restricting someone, and starts
/// on when every player (or every new player) was restricted before.
/// </summary>
public record SelectionRequest(
    [property: JsonRequired] SelectionMode Mode,
    List<Guid>? PlayerRoleIds = null,
    List<Guid>? RestrictedPlayerIds = null,
    bool? NewPlayersRestricted = null);

public record SelectionPlayer(UserRef User, bool Restricted);

/// <summary>
/// A setting as GMs see it. Players lists every current player (in Players
/// mode) with whether they're restricted. What "restricted" means depends on
/// the kind: hidden from them, or not allowed.
/// </summary>
public record SelectionResponse(
    SelectionMode Mode,
    List<PlayerRoleRef> PlayerRoles,
    List<SelectionPlayer> Players,
    bool NewPlayersRestricted);

/// <summary>Every group rule (GMs).</summary>
public record GroupRulesResponse(
    SelectionResponse AddPackages,
    SelectionResponse AddPackageContent,
    SelectionResponse ModifyPackageContent,
    SelectionResponse DeletePackageContent,
    SelectionResponse ModifyOwnPackages);

/// <summary>What the group's rules let you do (GMs can do everything).</summary>
public record MyRulesResponse(
    bool AddPackages,
    bool AddPackageContent,
    bool ModifyPackageContent,
    bool DeletePackageContent,
    bool ModifyOwnPackages);

/// <summary>The group rules, as opposed to the per-item visibility and use settings.</summary>
public enum GroupRule
{
    AddPackages = SelectionKind.AddPackages,
    AddPackageContent = SelectionKind.AddPackageContent,
    ModifyPackageContent = SelectionKind.ModifyPackageContent,
    DeletePackageContent = SelectionKind.DeletePackageContent,
    ModifyOwnPackages = SelectionKind.ModifyOwnPackages
}

/// <summary>
/// Evaluating and changing Player Selection Pattern settings. GMs are never
/// restricted. A kind with no row has its default: the four "may players do
/// this" package rules restrict every player, everything else nobody.
/// </summary>
public static class Selections
{
    public static bool DefaultRestricted(SelectionKind kind) => kind is
        SelectionKind.AddPackages or SelectionKind.AddPackageContent or
        SelectionKind.ModifyPackageContent or SelectionKind.DeletePackageContent;

    /// <summary>Whether the member is restricted. Only the member's own Players row needs to be loaded.</summary>
    public static bool Restricted(PlayerSelection? selection, SelectionKind kind, GroupMember member, Guid defaultRoleId)
    {
        if (member.Role == GroupRole.Gm)
        {
            return false;
        }

        if (selection is null)
        {
            return DefaultRestricted(kind);
        }

        var roleId = member.PlayerRoleId ?? defaultRoleId;
        return selection.Mode switch
        {
            SelectionMode.Nobody => false,
            SelectionMode.AllPlayers => true,
            SelectionMode.PlayerRoles => selection.Roles.Any(r => r.PlayerRoleId == roleId),
            _ => selection.Players.FirstOrDefault(p => p.UserId == member.UserId)?.Restricted ?? selection.NewPlayersRestricted,
        };
    }

    /// <summary>The setting's row (with roles and every player row, tracked), or null if it has its default.</summary>
    public static Task<PlayerSelection?> Find(TTRPGMakerDbContext db, Guid groupId, SelectionKind kind, Guid? subjectId) =>
        Matching(db.PlayerSelections.Include(s => s.Roles).Include(s => s.Players), groupId, kind, subjectId).FirstOrDefaultAsync();

    private static IQueryable<PlayerSelection> Matching(IQueryable<PlayerSelection> query, Guid groupId, SelectionKind kind, Guid? subjectId) =>
        kind switch
        {
            SelectionKind.PackageVisibility or SelectionKind.PackageUse => query.Where(s => s.PackageId == subjectId && s.Kind == kind),
            SelectionKind.AbilityVisibility => query.Where(s => s.AbilityId == subjectId && s.Kind == kind),
            SelectionKind.DefaultCharacterVisibility => query.Where(s => s.DefaultCharacterId == subjectId && s.Kind == kind),
            _ => query.Where(s => s.GroupId == groupId && s.Kind == kind && s.PackageId == null && s.AbilityId == null && s.DefaultCharacterId == null),
        };

    /// <summary>
    /// Replaces a setting. Call inside a transaction with the group locked.
    /// Returns an error message for a bad request; doesn't save.
    /// </summary>
    public static async Task<string?> Apply(TTRPGMakerDbContext db, Guid groupId, SelectionKind kind, Guid? subjectId, SelectionRequest request)
    {
        if (request.Mode != SelectionMode.PlayerRoles && request.PlayerRoleIds is { Count: > 0 })
        {
            return "'playerRoleIds' goes with mode PlayerRoles.";
        }

        if (request.Mode != SelectionMode.Players && (request.RestrictedPlayerIds is { Count: > 0 } || request.NewPlayersRestricted is not null))
        {
            return "'restrictedPlayerIds' and 'newPlayersRestricted' go with mode Players.";
        }

        var roleIds = (request.PlayerRoleIds ?? new List<Guid>()).Distinct().ToList();
        if (request.Mode == SelectionMode.PlayerRoles)
        {
            if (request.PlayerRoleIds is null)
            {
                return "'playerRoleIds' is required for mode PlayerRoles.";
            }

            var found = await db.PlayerRoles.CountAsync(r => r.GroupId == groupId && roleIds.Contains(r.Id));
            if (found != roleIds.Count)
            {
                return "'playerRoleIds' contains a role that isn't in this group.";
            }
        }

        var players = await db.GroupMembers
            .Where(m => m.GroupId == groupId && m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Player)
            .Select(m => m.UserId)
            .ToListAsync();
        var restrictedIds = (request.RestrictedPlayerIds ?? new List<Guid>()).ToHashSet();
        if (request.Mode == SelectionMode.Players)
        {
            if (request.RestrictedPlayerIds is null)
            {
                return "'restrictedPlayerIds' is required for mode Players (it can be empty).";
            }

            if (restrictedIds.Any(id => !players.Contains(id)))
            {
                return "'restrictedPlayerIds' can only list players in this group (GMs are never restricted).";
            }
        }

        var defaultRoleId = (await GroupAccess.DefaultRole(db, groupId)).Id;
        var selection = await Find(db, groupId, kind, subjectId);

        // What new players got before, and whether anyone was restricted.
        bool newBefore;
        bool anyoneBefore;
        if (selection is null)
        {
            newBefore = anyoneBefore = DefaultRestricted(kind);
        }
        else
        {
            newBefore = selection.Mode switch
            {
                SelectionMode.Nobody => false,
                SelectionMode.AllPlayers => true,
                SelectionMode.PlayerRoles => selection.Roles.Any(r => r.PlayerRoleId == defaultRoleId),
                _ => selection.NewPlayersRestricted,
            };
            anyoneBefore = selection.Mode switch
            {
                SelectionMode.Nobody => false,
                SelectionMode.AllPlayers => true,
                SelectionMode.PlayerRoles => selection.Roles.Count > 0,
                _ => selection.NewPlayersRestricted || selection.Players.Any(p => p.Restricted && players.Contains(p.UserId)),
            };
        }

        if (selection is null)
        {
            selection = new PlayerSelection { GroupId = groupId, Kind = kind };
            switch (kind)
            {
                case SelectionKind.PackageVisibility or SelectionKind.PackageUse:
                    selection.PackageId = subjectId;
                    break;
                case SelectionKind.AbilityVisibility:
                    selection.AbilityId = subjectId;
                    break;
                case SelectionKind.DefaultCharacterVisibility:
                    selection.DefaultCharacterId = subjectId;
                    break;
            }

            db.PlayerSelections.Add(selection);
        }

        var wasPlayers = selection.Mode == SelectionMode.Players && selection.Id != Guid.Empty;
        selection.Mode = request.Mode;
        db.PlayerSelectionRoles.RemoveRange(selection.Roles.Where(r => !(request.Mode == SelectionMode.PlayerRoles && roleIds.Contains(r.PlayerRoleId))).ToList());
        foreach (var roleId in roleIds.Where(id => selection.Roles.All(r => r.PlayerRoleId != id)))
        {
            selection.Roles.Add(new PlayerSelectionRole { PlayerRoleId = roleId });
        }

        if (request.Mode != SelectionMode.Players)
        {
            db.PlayerSelectionPlayers.RemoveRange(selection.Players.ToList());
            selection.NewPlayersRestricted = false;
            return null;
        }

        // A row for every current player; rows of people who left are kept.
        foreach (var userId in players)
        {
            var row = selection.Players.FirstOrDefault(p => p.UserId == userId);
            if (row is null)
            {
                selection.Players.Add(new PlayerSelectionPlayer { UserId = userId, Restricted = restrictedIds.Contains(userId) });
            }
            else
            {
                row.Restricted = restrictedIds.Contains(userId);
            }
        }

        selection.NewPlayersRestricted = request.NewPlayersRestricted
            ?? (wasPlayers ? selection.NewPlayersRestricted : newBefore) || (!anyoneBefore && restrictedIds.Count > 0);
        return null;
    }

    /// <summary>
    /// Someone just became a player in the group (joined, or stopped being a
    /// GM): every Players-mode setting without a row for them gets one, from
    /// its new-players toggle. Rows they already had (from before they left)
    /// stay. Doesn't save.
    /// </summary>
    public static async Task AddPlayer(TTRPGMakerDbContext db, Guid groupId, Guid userId)
    {
        var missing = await db.PlayerSelections
            .Where(s => s.GroupId == groupId && s.Mode == SelectionMode.Players && !s.Players.Any(p => p.UserId == userId))
            .Select(s => new { s.Id, s.NewPlayersRestricted })
            .ToListAsync();
        db.PlayerSelectionPlayers.AddRange(missing.Select(s =>
            new PlayerSelectionPlayer { SelectionId = s.Id, UserId = userId, Restricted = s.NewPlayersRestricted }));
    }

    /// <summary>The setting as GMs see it (defaults when there's no row).</summary>
    public static async Task<SelectionResponse> Response(TTRPGMakerDbContext db, Guid groupId, SelectionKind kind, Guid? subjectId)
    {
        var selection = await Matching(db.PlayerSelections.AsNoTracking(), groupId, kind, subjectId)
            .Include(s => s.Roles).ThenInclude(r => r.PlayerRole)
            .Include(s => s.Players).ThenInclude(p => p.User)
            .FirstOrDefaultAsync();
        if (selection is null)
        {
            return new SelectionResponse(DefaultRestricted(kind) ? SelectionMode.AllPlayers : SelectionMode.Nobody, new(), new(), false);
        }

        var players = new List<SelectionPlayer>();
        if (selection.Mode == SelectionMode.Players)
        {
            var current = await db.GroupMembers
                .Where(m => m.GroupId == groupId && m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Player)
                .Select(m => m.UserId)
                .ToListAsync();
            players = selection.Players
                .Where(p => current.Contains(p.UserId))
                .OrderBy(p => p.User.Username, StringComparer.Ordinal)
                .Select(p => new SelectionPlayer(new UserRef(p.UserId, p.User.Username), p.Restricted))
                .ToList();
        }

        return new SelectionResponse(selection.Mode,
            selection.Roles.OrderBy(r => r.PlayerRole.Name, StringComparer.Ordinal).Select(r => new PlayerRoleRef(r.PlayerRoleId, r.PlayerRole.Name)).ToList(),
            players,
            selection.NewPlayersRestricted);
    }
}
