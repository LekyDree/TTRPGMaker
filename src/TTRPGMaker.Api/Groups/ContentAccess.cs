using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

/// <summary>What a request needs to be allowed to do.</summary>
public enum Need
{
    /// <summary>See it.</summary>
    View,

    /// <summary>Add abilities or default characters to the package.</summary>
    Add,

    /// <summary>Change the ability or default character (or the package's content, for a package).</summary>
    Modify,

    /// <summary>Delete the ability or default character.</summary>
    Delete,

    /// <summary>Change the package's name or description.</summary>
    Rename,

    DeletePackage,

    /// <summary>Change visibility and use settings.</summary>
    Settings
}

/// <summary>
/// One member's standing in a group: their membership and the group's
/// settings, with only their own Players rows loaded.
/// </summary>
public sealed class GroupViewer
{
    private readonly List<PlayerSelection> _selections;

    public GroupViewer(GroupMember member, Guid defaultRoleId, List<PlayerSelection> selections)
    {
        Member = member;
        DefaultRoleId = defaultRoleId;
        _selections = selections;
    }

    public GroupMember Member { get; }
    public Guid DefaultRoleId { get; }
    public Guid UserId => Member.UserId;
    public bool IsGm => Member.Role == GroupRole.Gm;

    public bool Restricted(SelectionKind kind, Guid? subjectId = null)
    {
        var selection = _selections.FirstOrDefault(s => s.Kind == kind && kind switch
        {
            SelectionKind.PackageVisibility or SelectionKind.PackageUse => s.PackageId == subjectId,
            SelectionKind.AbilityVisibility => s.AbilityId == subjectId,
            SelectionKind.DefaultCharacterVisibility => s.DefaultCharacterId == subjectId,
            _ => s.PackageId == null && s.AbilityId == null && s.DefaultCharacterId == null,
        });
        return Selections.Restricted(selection, kind, Member, DefaultRoleId);
    }
}

/// <summary>
/// What one user may do with one package and its content. Personal packages:
/// only the owner, who may do everything. Group packages: active members,
/// under the group's rules. GMs (and a player owner the ModifyOwnPackages rule
/// doesn't restrict) see and change everything in it; only GMs rename it or
/// change settings. A package owned by an active GM can only be deleted by
/// that GM; any other by any GM or its unrestricted player owner.
/// </summary>
public sealed class PackageAccess
{
    public PackageAccess(Package package, Guid userId, GroupViewer? viewer, bool ownerIsActiveGm)
    {
        Package = package;
        UserId = userId;
        Viewer = viewer;
        OwnerIsActiveGm = ownerIsActiveGm;
    }

    public Package Package { get; }
    public Guid UserId { get; }

    /// <summary>Null for a personal package.</summary>
    public GroupViewer? Viewer { get; }

    public bool OwnerIsActiveGm { get; }

    public bool IsGroup => Viewer is not null;

    /// <summary>Sees and changes all of the content: the personal owner, a GM, or an unrestricted player owner.</summary>
    public bool Full => Viewer is null
        ? Package.OwnerId == UserId
        : Viewer.IsGm || (Package.OwnerId == UserId && !Viewer.Restricted(SelectionKind.ModifyOwnPackages));

    public bool SeesPackage => Full || (Viewer is not null && !Viewer.Restricted(SelectionKind.PackageVisibility, Package.Id));

    public bool SeesAbility(Guid abilityId) => Full || (Viewer is not null && !Viewer.Restricted(SelectionKind.AbilityVisibility, abilityId));

    public bool SeesDefaultCharacter(Guid id) => Full || (Viewer is not null && !Viewer.Restricted(SelectionKind.DefaultCharacterVisibility, id));

    public bool CanAdd => Full || (Viewer is not null && !Viewer.Restricted(SelectionKind.AddPackageContent));

    public bool CanModify(Guid? addedById) =>
        Full || (Viewer is not null && (addedById == UserId || !Viewer.Restricted(SelectionKind.ModifyPackageContent)));

    public bool CanDelete(Guid? addedById) =>
        Full || (Viewer is not null && (addedById == UserId || !Viewer.Restricted(SelectionKind.DeletePackageContent)));

    /// <summary>Whether every item in it can be changed (for the frontend; items they added always can).</summary>
    public bool CanModifyAll => CanModify(null);

    public bool CanDeleteAll => CanDelete(null);

    public bool CanRename => Viewer is null ? Package.OwnerId == UserId : Viewer.IsGm;

    public bool CanDeletePackage => Viewer is null
        ? Package.OwnerId == UserId
        : OwnerIsActiveGm ? Package.OwnerId == UserId : Full;

    public bool CanManageSettings => Viewer is { IsGm: true };

    public bool CanUse => Full || (Viewer is not null && !Viewer.Restricted(SelectionKind.PackageUse, Package.Id));
}

/// <summary>
/// Access to packages, abilities and default characters for the current
/// request. Everything not visible to the user is a 404; visible but not
/// allowed is a 403 NotAllowed.
/// </summary>
public class ContentAccess
{
    private readonly TTRPGMakerDbContext _db;

    public ContentAccess(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    public static ObjectResult NotAllowed() =>
        GroupAccess.Forbidden("NotAllowed", "The group's rules don't let you do this.");

    /// <summary>The user's standing in the group, or null if they aren't an active member.</summary>
    public async Task<GroupViewer?> Viewer(Guid groupId, Guid userId)
    {
        var member = await _db.GroupMembers.AsNoTracking()
            .FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId && m.Status == GroupMemberStatus.Active);
        if (member is null)
        {
            return null;
        }

        var defaultRoleId = await _db.PlayerRoles.Where(r => r.GroupId == groupId && r.IsDefault).Select(r => r.Id).FirstAsync();
        var selections = await _db.PlayerSelections.AsNoTracking()
            .Where(s => s.GroupId == groupId)
            .Include(s => s.Roles)
            .Include(s => s.Players.Where(p => p.UserId == userId))
            .AsSplitQuery()
            .ToListAsync();
        return new GroupViewer(member, defaultRoleId, selections);
    }

    /// <summary>Access to a package the user can see, or null.</summary>
    public async Task<PackageAccess?> Package(Guid packageId, Guid userId)
    {
        var package = await _db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == packageId);
        return package is null ? null : await For(package, userId);
    }

    /// <summary>Access to an already-loaded package, or null if the user can't see it.</summary>
    public async Task<PackageAccess?> For(Package package, Guid userId, GroupViewer? viewer = null)
    {
        if (package.GroupId is not { } groupId)
        {
            return package.OwnerId == userId ? new PackageAccess(package, userId, null, false) : null;
        }

        viewer ??= await Viewer(groupId, userId);
        if (viewer is null)
        {
            return null;
        }

        var ownerIsActiveGm = package.OwnerId is { } ownerId && await _db.GroupMembers.AnyAsync(m =>
            m.GroupId == groupId && m.UserId == ownerId && m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Gm);
        var access = new PackageAccess(package, userId, viewer, ownerIsActiveGm);
        return access.SeesPackage ? access : null;
    }

    /// <summary>
    /// An ability the user can see: its package's access (null for a library
    /// ability) and who added it. Null if it doesn't exist or is hidden.
    /// </summary>
    public async Task<(PackageAccess? Package, Guid? AddedById)?> Ability(Guid abilityId, Guid userId)
    {
        var ability = await _db.AbilityDefinitions.AsNoTracking()
            .Where(a => a.Id == abilityId)
            .Select(a => new { a.OwnerId, a.PackageId, a.AddedById })
            .FirstOrDefaultAsync();
        if (ability is null)
        {
            return null;
        }

        if (ability.PackageId is not { } packageId)
        {
            return ability.OwnerId == userId ? (null, ability.AddedById) : null;
        }

        var access = await Package(packageId, userId);
        return access is not null && access.SeesAbility(abilityId) ? (access, ability.AddedById) : null;
    }

    /// <summary>A 404 or 403 for the ability, or null if the user may do what's needed.</summary>
    public async Task<ActionResult?> CheckAbility(Guid abilityId, Guid userId, Need need)
    {
        var found = await Ability(abilityId, userId);
        if (found is not { } ability)
        {
            return new NotFoundResult();
        }

        if (ability.Package is not { } package)
        {
            return null; // the user's own library ability
        }

        var allowed = need switch
        {
            Need.View => true,
            Need.Modify => package.CanModify(ability.AddedById),
            Need.Delete => package.CanDelete(ability.AddedById),
            Need.Settings => package.CanManageSettings,
            _ => false,
        };
        return allowed ? null : NotAllowed();
    }

    /// <summary>Access to the default character's package, and who added it, if the user can see it; otherwise null.</summary>
    public async Task<(PackageAccess Package, Guid? AddedById)?> DefaultCharacter(Guid id, Guid userId)
    {
        var template = await _db.DefaultCharacters.AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new { d.PackageId, d.AddedById })
            .FirstOrDefaultAsync();
        if (template is null)
        {
            return null;
        }

        var access = await Package(template.PackageId, userId);
        return access is not null && access.SeesDefaultCharacter(id) ? (access, template.AddedById) : null;
    }

    public async Task<ActionResult?> CheckDefaultCharacter(Guid id, Guid userId, Need need)
    {
        var found = await DefaultCharacter(id, userId);
        if (found is not { } template)
        {
            return new NotFoundResult();
        }

        var allowed = need switch
        {
            Need.View => true,
            Need.Modify => template.Package.CanModify(template.AddedById),
            Need.Delete => template.Package.CanDelete(template.AddedById),
            Need.Settings => template.Package.CanManageSettings,
            _ => false,
        };
        return allowed ? null : NotAllowed();
    }

    public async Task<ActionResult?> CheckPackage(Guid packageId, Guid userId, Need need)
    {
        var access = await Package(packageId, userId);
        if (access is null)
        {
            return new NotFoundResult();
        }

        var allowed = need switch
        {
            Need.View => true,
            Need.Add => access.CanAdd,
            Need.Modify => access.CanModifyAll,
            Need.Rename => access.CanRename,
            Need.DeletePackage => access.CanDeletePackage,
            Need.Settings => access.CanManageSettings,
            _ => false,
        };
        return allowed ? null : NotAllowed();
    }
}
