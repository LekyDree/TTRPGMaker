using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

// The JSON shapes stored in PostingVersion.Content. Lists are in display
// order; positions are rebuilt from that order on download. Categories and
// default-character entries refer to things by name, since names are unique
// where they're used.

/// <summary>Value is the default value (definitions) or current value (characters); null for formulas.</summary>
public record AttributeSnapshot(
    string Name,
    string? Description,
    AttributeType Type,
    string? Value,
    string? Formula,
    bool IsDisplayedInCard,
    List<string> EnumOptions);

/// <summary>An ability definition. Tags are only set inside packages; an ability posting's tags live on the posting.</summary>
public record AbilitySnapshot(
    string Name,
    string? Description,
    List<AttributeSnapshot> Attributes,
    List<string>? Tags = null);

public record DefaultCharacterEntrySnapshot(string AbilityName, string? Category);

public record DefaultCharacterSnapshot(
    string Name,
    string? Description,
    List<string> Categories,
    List<DefaultCharacterEntrySnapshot> Abilities);

public record PackageSnapshot(
    string Name,
    string? Description,
    List<AbilitySnapshot> Abilities,
    List<DefaultCharacterSnapshot> DefaultCharacters);

public record CharacterAbilitySnapshot(
    string Name,
    string? Description,
    string? Category,
    List<AttributeSnapshot> Attributes);

public record CharacterSnapshot(
    string Name,
    List<string> Categories,
    List<CharacterAbilitySnapshot> Abilities);

/// <summary>A snapshot ready to store, plus what publishing needs to know about it.</summary>
public sealed class TakenSnapshot
{
    public required string Name { get; init; }
    public required string Content { get; init; }

    /// <summary>The postings the item and its contents were downloaded from.</summary>
    public required List<Guid> Origins { get; init; }

    /// <summary>Definitions to check formulas on (abilities and packages).</summary>
    public List<AbilitySnapshot>? Definitions { get; init; }

    /// <summary>Formula errors already stored on a character's attributes.</summary>
    public List<FormulaProblem>? CharacterErrors { get; init; }

    /// <summary>The ability's tags, which become an ability posting's first tags.</summary>
    public List<Guid> TagIds { get; init; } = new();
}

public static class PostingSnapshots
{
    public static readonly JsonSerializerOptions Json = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public static string Serialize<T>(T snapshot) => JsonSerializer.Serialize(snapshot, Json);

    public static T Deserialize<T>(string content) =>
        JsonSerializer.Deserialize<T>(content, Json) ?? throw new InvalidOperationException("Empty posting snapshot.");

    /// <summary>Snapshots one of the user's items, or returns null if they don't own it.</summary>
    public static Task<TakenSnapshot?> Take(TTRPGMakerDbContext db, Guid userId, PostingKind kind, Guid sourceId) => kind switch
    {
        PostingKind.Ability => TakeAbility(db, userId, sourceId),
        PostingKind.Package => TakePackage(db, userId, sourceId),
        PostingKind.Character => TakeCharacter(db, userId, sourceId),
        _ => Task.FromResult<TakenSnapshot?>(null),
    };

    private static AttributeSnapshot FromDefinition(AttributeDefinition a) => new(
        a.Name, a.Description, a.Type, a.Formula is null ? a.DefaultValue : null, a.Formula, a.IsDisplayedInCard,
        a.EnumOptions.OrderBy(o => o.DisplayOrder).ThenBy(o => o.Id).Select(o => o.Value).ToList());

    private static AbilitySnapshot FromDefinition(AbilityDefinition a, bool withTags) => new(
        a.Name, a.Description,
        a.Attributes.OrderBy(t => t.DisplayOrder).ThenBy(t => t.Id).Select(FromDefinition).ToList(),
        withTags ? a.Tags.Select(t => t.Tag.Name).OrderBy(n => n, StringComparer.Ordinal).ToList() : null);

    private static async Task<TakenSnapshot?> TakeAbility(TTRPGMakerDbContext db, Guid userId, Guid id)
    {
        var ability = await db.AbilityDefinitions
            .AsNoTracking()
            .Include(a => a.Attributes).ThenInclude(t => t.EnumOptions)
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .AsSplitQuery()
            .FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == userId && (a.PackageId == null || a.Package!.GroupId == null));
        if (ability is null)
        {
            return null;
        }

        var snapshot = FromDefinition(ability, withTags: false);
        return new TakenSnapshot
        {
            Name = ability.Name,
            Content = Serialize(snapshot),
            Origins = Origins(ability.OriginPostingId),
            Definitions = new List<AbilitySnapshot> { snapshot },
            TagIds = ability.Tags.Select(t => t.TagId).ToList(),
        };
    }

    private static async Task<TakenSnapshot?> TakePackage(TTRPGMakerDbContext db, Guid userId, Guid id)
    {
        var package = await db.Packages
            .AsNoTracking()
            .Include(p => p.AbilityDefinitions).ThenInclude(a => a.Attributes).ThenInclude(t => t.EnumOptions)
            .Include(p => p.AbilityDefinitions).ThenInclude(a => a.Tags).ThenInclude(t => t.Tag)
            .Include(p => p.DefaultCharacters).ThenInclude(d => d.Categories)
            .Include(p => p.DefaultCharacters).ThenInclude(d => d.Abilities).ThenInclude(e => e.Ability)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id && p.OwnerId == userId && p.GroupId == null);
        if (package is null)
        {
            return null;
        }

        var abilities = package.AbilityDefinitions
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .Select(a => FromDefinition(a, withTags: true))
            .ToList();

        var templates = package.DefaultCharacters
            .OrderBy(d => d.DisplayOrder).ThenBy(d => d.Id)
            .Select(d =>
            {
                var categories = d.Categories.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id).ToList();
                var categoryNames = categories.ToDictionary(c => c.Id, c => c.Name);
                var categoryOrder = categories.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i);

                // Uncategorized entries last, each group in its own order.
                var entries = d.Abilities
                    .OrderBy(e => e.CategoryId is { } c ? categoryOrder[c] : int.MaxValue)
                    .ThenBy(e => e.DisplayOrder).ThenBy(e => e.Id)
                    .Select(e => new DefaultCharacterEntrySnapshot(
                        e.Ability.Name, e.CategoryId is { } c ? categoryNames[c] : null))
                    .ToList();

                return new DefaultCharacterSnapshot(d.Name, d.Description, categories.Select(c => c.Name).ToList(), entries);
            })
            .ToList();

        var snapshot = new PackageSnapshot(package.Name, package.Description, abilities, templates);
        return new TakenSnapshot
        {
            Name = package.Name,
            Content = Serialize(snapshot),
            Origins = Origins(package.AbilityDefinitions.Select(a => a.OriginPostingId).Append(package.OriginPostingId).ToArray()),
            Definitions = abilities,
        };
    }

    private static async Task<TakenSnapshot?> TakeCharacter(TTRPGMakerDbContext db, Guid userId, Guid id)
    {
        var character = await db.Characters
            .AsNoTracking()
            .Include(c => c.Categories)
            .Include(c => c.Abilities).ThenInclude(a => a.Attributes).ThenInclude(t => t.EnumOptions)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id && c.OwnerId == userId);
        if (character is null)
        {
            return null;
        }

        var categories = character.Categories.OrderBy(c => c.DisplayOrder).ThenBy(c => c.Id).ToList();
        var categoryNames = categories.ToDictionary(c => c.Id, c => c.Name);
        var categoryOrder = categories.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i);

        var abilities = character.Abilities
            .OrderBy(a => a.CategoryId is { } c ? categoryOrder[c] : int.MaxValue)
            .ThenBy(a => a.DisplayOrder).ThenBy(a => a.Id)
            .ToList();

        var snapshot = new CharacterSnapshot(
            character.Name,
            categories.Select(c => c.Name).ToList(),
            abilities.Select(a => new CharacterAbilitySnapshot(
                a.Name, a.Description, a.CategoryId is { } c ? categoryNames[c] : null,
                a.Attributes.OrderBy(t => t.DisplayOrder).ThenBy(t => t.Id).Select(t => new AttributeSnapshot(
                    t.Name, t.Description, t.Type, t.Formula is null ? t.Value : null, t.Formula, t.IsDisplayedInCard,
                    t.EnumOptions.OrderBy(o => o.DisplayOrder).ThenBy(o => o.Id).Select(o => o.Value).ToList())).ToList()))
                .ToList());

        var errors = abilities
            .SelectMany(a => a.Attributes
                .Where(t => t.Formula is not null && t.FormulaError is not null)
                .Select(t => new FormulaProblem(a.Name, t.Name, t.Formula!, t.FormulaError!)))
            .ToList();

        return new TakenSnapshot
        {
            Name = character.Name,
            Content = Serialize(snapshot),
            Origins = Origins(abilities.Select(a => a.OriginPostingId).Append(character.OriginPostingId).ToArray()),
            CharacterErrors = errors,
        };
    }

    private static List<Guid> Origins(params Guid?[] ids) =>
        ids.Where(i => i is not null).Select(i => i!.Value).Distinct().ToList();
}
