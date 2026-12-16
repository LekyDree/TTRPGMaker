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

    /// <summary>Who created it. In a group, players can always edit and delete templates they added.</summary>
    public Guid? AddedById { get; set; }
    public User? AddedBy { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Order this template appears in within the package, if there are multiple.</summary>
    public int DisplayOrder { get; set; }

    // ----- Navigation properties -----

    public ICollection<DefaultCharacterCategory> Categories { get; set; } = new List<DefaultCharacterCategory>();

    /// <summary>Every starting ability in this template, categorized or not.</summary>
    public ICollection<DefaultCharacterAbility> Abilities { get; set; } = new List<DefaultCharacterAbility>();
}

/// <summary>
/// A category of abilities within a <see cref="DefaultCharacter"/> template
/// - e.g. "Stats", "Combat", "Resources". Purely organizational; mirrors
/// <see cref="CharacterCategory"/> on the real-character side. A template
/// can have zero categories, and abilities don't have to be in one.
/// Deleting a category removes the ability entries in it from the template.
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
/// Links an <see cref="AbilityDefinition"/> into a
/// <see cref="DefaultCharacter"/> template, optionally inside one of its
/// categories, with an order within that category (or within the template's
/// uncategorized abilities when <see cref="CategoryId"/> is null). An
/// ability appears at most once per template, and must belong to the
/// template's package. This is a "which abilities does this template start with, and
/// where do they go" join table - it doesn't copy the ability itself
/// (that copy happens when a real character is created from the template).
/// </summary>
public class DefaultCharacterAbility
{
    public Guid Id { get; set; }

    public Guid DefaultCharacterId { get; set; }
    public DefaultCharacter DefaultCharacter { get; set; } = null!;

    /// <summary>The category this ability is in, or null if it's uncategorized.</summary>
    public Guid? CategoryId { get; set; }
    public DefaultCharacterCategory? Category { get; set; }

    public Guid AbilityId { get; set; }
    public AbilityDefinition Ability { get; set; } = null!;

    /// <summary>Position within its category, or within the uncategorized abilities.</summary>
    public int DisplayOrder { get; set; }
}
