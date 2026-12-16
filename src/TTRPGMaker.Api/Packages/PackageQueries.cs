using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Api.Groups;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Packages;

public static class PackageQueries
{
    /// <summary>The package as the user sees it: counts of what they can see, and their access in a group.</summary>
    public static async Task<PackageResponse> Response(TTRPGMakerDbContext db, PackageAccess access)
    {
        var package = access.Package;
        var abilityIds = await db.AbilityDefinitions.Where(a => a.PackageId == package.Id).Select(a => a.Id).ToListAsync();
        var templateIds = await db.DefaultCharacters.Where(d => d.PackageId == package.Id).Select(d => d.Id).ToListAsync();
        UserRef? owner = null;
        if (package.OwnerId is { } ownerId)
        {
            owner = new UserRef(ownerId, await db.Users.Where(u => u.Id == ownerId).Select(u => u.Username).FirstAsync());
        }

        var current = await db.Packages.AsNoTracking().Where(p => p.Id == package.Id)
            .Select(p => new { p.Name, p.Description, p.CreatedAt, p.UpdatedAt })
            .FirstAsync();
        return new PackageResponse(package.Id, current.Name, current.Description, current.CreatedAt, current.UpdatedAt,
            abilityIds.Count(access.SeesAbility), templateIds.Count(access.SeesDefaultCharacter),
            package.GroupId, owner,
            access.IsGroup
                ? new PackageAccessResponse(access.CanAdd, access.CanModifyAll, access.CanDeleteAll, access.CanRename,
                    access.CanDeletePackage, access.CanManageSettings, access.CanUse, access.Full)
                : null);
    }
}
