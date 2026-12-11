using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.DefaultCharacters;

/// <summary>Lookups shared by the default-character controllers. Ownership is always checked through the template's package.</summary>
public static class DefaultCharacterQueries
{
    /// <summary>The template if it exists and its package belongs to the user (tracked), otherwise null.</summary>
    public static Task<DefaultCharacter?> FindOwned(TTRPGMakerDbContext db, Guid userId, Guid id) =>
        db.DefaultCharacters.FirstOrDefaultAsync(d => d.Id == id && d.Package.OwnerId == userId);

    public static Task<bool> IsOwned(TTRPGMakerDbContext db, Guid userId, Guid id) =>
        db.DefaultCharacters.AnyAsync(d => d.Id == id && d.Package.OwnerId == userId);

    /// <summary>The entries in one group of a template (a category, or the uncategorized ones when categoryId is null), in order.</summary>
    public static Task<List<DefaultCharacterAbility>> Group(TTRPGMakerDbContext db, Guid defaultCharacterId, Guid? categoryId) =>
        db.DefaultCharacterAbilities
            .Where(e => e.DefaultCharacterId == defaultCharacterId && e.CategoryId == categoryId)
            .OrderBy(e => e.DisplayOrder)
            .ThenBy(e => e.Id)
            .ToListAsync();

    /// <summary>The next position at the end of a group.</summary>
    public static async Task<int> NextPosition(TTRPGMakerDbContext db, Guid defaultCharacterId, Guid? categoryId) =>
        (await db.DefaultCharacterAbilities
            .Where(e => e.DefaultCharacterId == defaultCharacterId && e.CategoryId == categoryId)
            .MaxAsync(e => (int?)e.DisplayOrder) ?? 0) + 1;

    /// <summary>A whole template with its categories and abilities, or null if it doesn't exist or isn't the user's.</summary>
    public static async Task<DefaultCharacterResponse?> LoadResponse(TTRPGMakerDbContext db, Guid userId, Guid id)
    {
        // Filter on the entity before projecting; ordering happens in memory below.
        var row = await db.DefaultCharacters
            .AsNoTracking()
            .Where(d => d.Id == id && d.Package.OwnerId == userId)
            .Select(d => new
            {
                d.Id,
                d.PackageId,
                d.Name,
                d.Description,
                d.DisplayOrder,
                Categories = d.Categories.Select(c => new { c.Id, c.Name, c.DisplayOrder }).ToList(),
                Abilities = d.Abilities.Select(e => new { e.Id, e.AbilityId, AbilityName = e.Ability.Name, e.CategoryId, e.DisplayOrder }).ToList(),
            })
            .FirstOrDefaultAsync();

        if (row is null)
        {
            return null;
        }

        var entries = row.Abilities
            .OrderBy(e => e.DisplayOrder)
            .ThenBy(e => e.Id)
            .Select(e => new DefaultCharacterAbilityResponse(e.Id, e.AbilityId, e.AbilityName, e.CategoryId, e.DisplayOrder))
            .ToList();

        var categories = row.Categories
            .OrderBy(c => c.DisplayOrder)
            .ThenBy(c => c.Id)
            .Select(c => new DefaultCharacterCategoryResponse(
                c.Id, c.Name, c.DisplayOrder, entries.Where(e => e.CategoryId == c.Id).ToList()))
            .ToList();

        return new DefaultCharacterResponse(
            row.Id, row.PackageId, row.Name, row.Description, row.DisplayOrder,
            categories,
            entries.Where(e => e.CategoryId is null).ToList());
    }
}
