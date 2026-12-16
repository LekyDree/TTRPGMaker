namespace TTRPGMaker.Domain;

/// <summary>
/// The template for an ability - a named, described thing with a set of
/// typed <see cref="AttributeDefinition"/>s (stats, resource bars, combat
/// actions, etc.).
///
/// This is the "definition" side of the definition/instance split we
/// designed: editing an AbilityDefinition never affects characters that
/// already have a copy of it (an <see cref="AbilityInstance"/>) - those
/// are independent snapshots. Publishing to the community page snapshots it
/// into a <see cref="PostingVersion"/>; downloading creates a new owned
/// definition from that snapshot.
/// </summary>
public class AbilityDefinition : IHasUpdatedAt
{
    public Guid Id { get; set; }

    /// <summary>
    /// The owner: the library's owner, or the package's owner (kept in step
    /// with it). Null only in an ownerless group package (CK_AbilityDefinitions_Owner).
    /// </summary>
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Who created it. In a group, players can always edit and delete abilities they added.</summary>
    public Guid? AddedById { get; set; }
    public User? AddedBy { get; set; }

    /// <summary>The package this ability belongs to, if any.</summary>
    public Guid? PackageId { get; set; }
    public Package? Package { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// The community posting this came from, if it was downloaded (or copied
    /// from something that was). Carried along by copies, so publishing it
    /// later records lineage back to that posting.
    /// </summary>
    public Guid? OriginPostingId { get; set; }
    public Posting? OriginPosting { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<AttributeDefinition> Attributes { get; set; } = new List<AttributeDefinition>();

    public ICollection<AbilityDefinitionTag> Tags { get; set; } = new List<AbilityDefinitionTag>();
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

    /// <summary>Optional help text explaining what this attribute is for.</summary>
    public string? Description { get; set; }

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

/// <summary>
/// A searchable label that can be attached to ability definitions, e.g.
/// "Combat", "Healing", "Size". Shared/reused across abilities - this is
/// the lookup table side of the many-to-many relationship; see
/// <see cref="AbilityDefinitionTag"/> for the join table.
///
/// Only ability *definitions* carry tags. Ability instances (the
/// per-character snapshots) don't need their own tags - they're not
/// searched on the community page, only definitions and postings are.
/// </summary>
public class Tag
{
    public Guid Id { get; set; }

    public required string Name { get; set; }
}

/// <summary>
/// Join table recording which <see cref="Tag"/>s are attached to which
/// <see cref="AbilityDefinition"/>.
/// </summary>
public class AbilityDefinitionTag
{
    public Guid AbilityDefinitionId { get; set; }
    public AbilityDefinition AbilityDefinition { get; set; } = null!;

    public Guid TagId { get; set; }
    public Tag Tag { get; set; } = null!;
}
