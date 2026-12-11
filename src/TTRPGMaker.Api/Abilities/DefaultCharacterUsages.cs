using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;

namespace TTRPGMaker.Api.Abilities;

public static class DefaultCharacterUsages
{
    /// <summary>The default-character entries (with their ability and template) that point at any of the given abilities.</summary>
    public static async Task<List<Domain.DefaultCharacterAbility>> FindEntries(TTRPGMakerDbContext db, params Guid[] abilityIds) =>
        await db.DefaultCharacterAbilities
            .Where(e => abilityIds.Contains(e.AbilityId))
            .Include(e => e.Ability)
            .Include(e => e.DefaultCharacter)
            .ToListAsync();

    public static List<DefaultCharacterUsage> ToUsages(IEnumerable<Domain.DefaultCharacterAbility> entries) =>
        entries
            .Select(e => new DefaultCharacterUsage(
                e.DefaultCharacter.Id,
                e.DefaultCharacter.Name,
                e.DefaultCharacter.PackageId,
                e.AbilityId,
                e.Ability.Name))
            .ToList();
}
