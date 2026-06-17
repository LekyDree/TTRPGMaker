namespace TTRPGMaker.Domain;

/// <summary>
/// The template for an ability - a named, described thing with a set of
/// typed <see cref="AttributeDefinition"/>s (stats, resource bars, combat
/// actions, etc.).
///
/// This is the "definition" side of the definition/instance split we
/// designed: editing an AbilityDefinition never affects characters that
/// already have a copy of it (an <see cref="AbilityInstance"/>) - those
/// are independent snapshots.
///
/// An ability can exist in three places at once, reflected by the nullable
/// FKs below:
///   - In a user's personal library only (PackageId is null)
///   - As part of a package's ability list (PackageId is set) - it still
///     also shows up in the owner's personal library
///   - As a copy of a community ability (SourceId points back to the
///     original) - this is the "soft reference for update notifications"
///     from our design discussion
/// </summary>
public class AbilityDefinition : IHasUpdatedAt
{
    public Guid Id { get; set; }

    public Guid OwnerId { get; set; }
    public User Owner { get; set; } = null!;

    /// <summary>The package this ability belongs to, if any.</summary>
    public Guid? PackageId { get; set; }
    public Package? Package { get; set; }

    /// <summary>
    /// If this ability was copied from a published community ability,
    /// this points back to that original. Used to detect "this ability
    /// has been updated since you copied it" - never affects this
    /// ability's own behavior.
    /// </summary>
    public Guid? SourceId { get; set; }
    public AbilityDefinition? Source { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Whether this ability is visible on the community page.</summary>
    public bool IsPublished { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<AttributeDefinition> Attributes { get; set; } = new List<AttributeDefinition>();

    /// <summary>Other abilities that were copied from this one.</summary>
    public ICollection<AbilityDefinition> Copies { get; set; } = new List<AbilityDefinition>();
}

/// <summary>
/// One typed field on an <see cref="AbilityDefinition"/> - e.g. "Score" on
/// a Strength ability, or "Current"/"Max" on a Health ability.
///
/// If <see cref="Formula"/> is set, the attribute's value is always
/// computed from the formula (see the formula engine in
/// TTRPGMaker.Formulas) and <see cref="DefaultValue"/> is ignored. If
/// <see cref="Formula"/> is null, <see cref="DefaultValue"/> is the
/// starting value a new instance gets, which the character owner can then
/// edit freely.
/// </summary>
public class AttributeDefinition
{
    public Guid Id { get; set; }

    public Guid AbilityId { get; set; }
    public AbilityDefinition Ability { get; set; } = null!;

    /// <summary>Unique within the owning ability - this is what formulas reference (e.g. "Strength.Score").</summary>
    public required string Name { get; set; }

    public AttributeType Type { get; set; }

    /// <summary>
    /// Stored as text regardless of <see cref="Type"/> - "12", "true",
    /// "Medium", etc. Null if this attribute has a formula.
    /// </summary>
    public string? DefaultValue { get; set; }

    /// <summary>
    /// The raw formula text (e.g. "floor((this.Score - 10) / 2)"), or null
    /// if this attribute's value is just a plain editable value.
    /// </summary>
    public string? Formula { get; set; }

    /// <summary>Whether this attribute shows on the collapsed ability card, vs. only in the detail popup.</summary>
    public bool IsDisplayedInCard { get; set; }

    /// <summary>Order attributes appear in within the ability's detail popup.</summary>
    public int DisplayOrder { get; set; }

    // ----- Navigation properties -----

    /// <summary>Valid options if <see cref="Type"/> is <see cref="AttributeType.Enum"/>.</summary>
    public ICollection<EnumOption> EnumOptions { get; set; } = new List<EnumOption>();
}

/// <summary>
/// One valid option for an <see cref="AttributeType.Enum"/> attribute,
/// e.g. "Small", "Medium", "Large" for a creature size attribute.
/// </summary>
public class EnumOption
{
    public Guid Id { get; set; }

    public Guid AttributeId { get; set; }
    public AttributeDefinition Attribute { get; set; } = null!;

    public required string Value { get; set; }

    public int DisplayOrder { get; set; }
}
