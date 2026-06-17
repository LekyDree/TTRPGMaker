namespace TTRPGMaker.Domain;

/// <summary>
/// A "starting character" template defined as part of a
/// <see cref="Package"/>. Most packages have exactly one of these, but a
/// package can define several (e.g. different starting classes).
///
/// When a user creates a <see cref="Character"/> from this template, its
/// categories and abilities are copied onto the new character (the same
/// snapshot-on-add behavior as copying any other ability).
/// </summary>
public class DefaultCharacter
{
    public Guid Id { get; set; }

    public Guid PackageId { get; set; }
    public Package Package { get; set; } = null!;

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Order this template appears in within the package, if there are multiple.</summary>
    public int DisplayOrder { get; set; }

    // ----- Navigation properties -----

    public ICollection<DefaultCharacterCategory> Categories { get; set; } = new List<DefaultCharacterCategory>();
}

/// <summary>
/// A category of abilities within a <see cref="DefaultCharacter"/> template
/// - e.g. "Stats", "Combat", "Resources". Purely organizational; mirrors
/// <see cref="CharacterCategory"/> on the real-character side.
/// </summary>
public class DefaultCharacterCategory
{
    public Guid Id { get; set; }

    public Guid DefaultCharacterId { get; set; }
    public DefaultCharacter DefaultCharacter { get; set; } = null!;

    public required string Name { get; set; }

    public int DisplayOrder { get; set; }

    // ----- Navigation properties -----

    public ICollection<DefaultCharacterAbility> Abilities { get; set; } = new List<DefaultCharacterAbility>();
}

/// <summary>
/// Links an <see cref="AbilityDefinition"/> into a specific category of a
/// <see cref="DefaultCharacter"/> template, with an order within that
/// category. This is a "which abilities does this template start with, and
/// where do they go" join table - it doesn't copy the ability itself
/// (that copy happens when a real character is created from the template).
/// </summary>
public class DefaultCharacterAbility
{
    public Guid Id { get; set; }

    public Guid CategoryId { get; set; }
    public DefaultCharacterCategory Category { get; set; } = null!;

    public Guid AbilityId { get; set; }
    public AbilityDefinition Ability { get; set; } = null!;

    public int DisplayOrder { get; set; }
}
