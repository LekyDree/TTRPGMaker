using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Characters;

/// <summary>Lookups and snapshot logic shared by the character controllers. Everything is scoped to the character's owner.</summary>
public static class CharacterQueries
{
    public static Task<bool> IsOwned(TTRPGMakerDbContext db, Guid userId, Guid characterId) =>
        db.Characters.AnyAsync(c => c.Id == characterId && c.OwnerId == userId);

    /// <summary>The ability instances in one group of a character (a category, or the uncategorized ones when categoryId is null), in order.</summary>
    public static Task<List<AbilityInstance>> Group(TTRPGMakerDbContext db, Guid characterId, Guid? categoryId) =>
        db.AbilityInstances
            .Where(a => a.CharacterId == characterId && a.CategoryId == categoryId)
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.Id)
            .ToListAsync();

    /// <summary>The next position at the end of a group.</summary>
    public static async Task<int> NextPosition(TTRPGMakerDbContext db, Guid characterId, Guid? categoryId) =>
        (await db.AbilityInstances
            .Where(a => a.CharacterId == characterId && a.CategoryId == categoryId)
            .MaxAsync(a => (int?)a.DisplayOrder) ?? 0) + 1;

    /// <summary>Null if categoryId is null (uncategorized) or a category of this character; otherwise an error message.</summary>
    public static async Task<string?> CheckCategory(TTRPGMakerDbContext db, Guid characterId, Guid? categoryId)
    {
        if (categoryId is null)
        {
            return null;
        }

        var exists = await db.CharacterCategories.AnyAsync(c => c.Id == categoryId && c.CharacterId == characterId);
        return exists ? null : "That category doesn't exist on this character.";
    }

    /// <summary>An ability instance (with its attributes and their options) if the user owns its character, otherwise null.</summary>
    public static Task<AbilityInstance?> LoadOwnedAbility(TTRPGMakerDbContext db, Guid userId, Guid abilityInstanceId) =>
        db.AbilityInstances
            .Include(a => a.Attributes).ThenInclude(t => t.EnumOptions)
            .AsSplitQuery()
            .FirstOrDefaultAsync(a => a.Id == abilityInstanceId && a.Character.OwnerId == userId);

    /// <summary>
    /// One ability instance read fresh from the database (no tracking), for
    /// responses after the resolution service has updated values.
    /// </summary>
    public static async Task<AbilityInstanceResponse?> LoadAbilityResponse(TTRPGMakerDbContext db, Guid userId, Guid abilityInstanceId)
    {
        var ability = await db.AbilityInstances
            .AsNoTracking()
            .Include(a => a.Attributes).ThenInclude(t => t.EnumOptions)
            .AsSplitQuery()
            .FirstOrDefaultAsync(a => a.Id == abilityInstanceId && a.Character.OwnerId == userId);
        return ability is null ? null : AbilityInstanceResponse.From(ability);
    }

    /// <summary>One attribute instance read fresh from the database (no tracking).</summary>
    public static async Task<AttributeInstanceResponse?> LoadAttributeResponse(TTRPGMakerDbContext db, Guid attributeId)
    {
        var attribute = await db.AttributeInstances
            .AsNoTracking()
            .Include(t => t.EnumOptions)
            .FirstOrDefaultAsync(t => t.Id == attributeId);
        return attribute is null ? null : AttributeInstanceResponse.From(attribute);
    }

    /// <summary>The whole sheet, or null if the character doesn't exist or isn't the user's.</summary>
    public static async Task<CharacterResponse?> LoadSheet(TTRPGMakerDbContext db, Guid userId, Guid characterId)
    {
        var character = await db.Characters
            .AsNoTracking()
            .Where(c => c.Id == characterId && c.OwnerId == userId)
            .Select(c => new
            {
                c.Id, c.Name, c.PackageId, c.DefaultCharacterId, c.CreatedAt, c.UpdatedAt,
                Categories = c.Categories.Select(k => new { k.Id, k.Name, k.DisplayOrder }).ToList(),
            })
            .FirstOrDefaultAsync();

        if (character is null)
        {
            return null;
        }

        var abilities = await db.AbilityInstances
            .AsNoTracking()
            .Where(a => a.CharacterId == characterId)
            .Include(a => a.Attributes).ThenInclude(t => t.EnumOptions)
            .AsSplitQuery()
            .ToListAsync();

        var responses = abilities
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.Id)
            .Select(AbilityInstanceResponse.From)
            .ToList();

        var categories = character.Categories
            .OrderBy(c => c.DisplayOrder)
            .ThenBy(c => c.Id)
            .Select(c => new CharacterCategoryResponse(c.Id, c.Name, c.DisplayOrder, responses.Where(a => a.CategoryId == c.Id).ToList()))
            .ToList();

        return new CharacterResponse(
            character.Id, character.Name, character.PackageId, character.DefaultCharacterId,
            character.CreatedAt, character.UpdatedAt,
            categories,
            responses.Where(a => a.CategoryId is null).ToList());
    }

    /// <summary>
    /// An independent copy of a definition (which must have its attributes and
    /// their enum options loaded). Plain attributes start at the definition's
    /// default value; formula attributes have no value until the resolution
    /// service computes one. Not added to the context: the caller does that.
    /// </summary>
    public static AbilityInstance Snapshot(AbilityDefinition source, string name, int displayOrder) => new()
    {
        SourceId = source.Id,
        OriginPostingId = source.OriginPostingId,
        Name = name,
        Description = source.Description,
        DisplayOrder = displayOrder,
        Attributes = source.Attributes.Select(at => new AttributeInstance
        {
            Name = at.Name,
            Description = at.Description,
            Type = at.Type,
            Value = at.Formula is null ? at.DefaultValue : null,
            Formula = at.Formula,
            IsDisplayedInCard = at.IsDisplayedInCard,
            DisplayOrder = at.DisplayOrder,
            EnumOptions = at.EnumOptions
                .Select(o => new EnumInstanceOption { Value = o.Value, DisplayOrder = o.DisplayOrder })
                .ToList(),
        }).ToList(),
    };

    /// <summary>
    /// The value a plain (non-formula) attribute starts at, or falls back to
    /// when its type changes or its formula is removed: "0" for Number, "false"
    /// for Boolean, nothing for String, and the first option for Enum.
    /// </summary>
    public static string? BlankValue(AttributeType type, IReadOnlyList<string> enumOptionValues)
    {
        if (type == AttributeType.Enum)
        {
            return enumOptionValues.FirstOrDefault();
        }

        AttributeValueRules.TryNormalizeValue(type, null, out var blank, out _);
        return blank;
    }
}
