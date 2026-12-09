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
/// <see cref="OwnerId"/> is nullable: a row with a real owner is someone's
/// editable library/package ability. A row with OwnerId == null is a
/// frozen, ownerless copy that only an <see cref="AbilityPosting"/> points
/// to - it was created at publish time and is never edited again.
/// Publishing, copying within your own library, and downloading someone
/// else's community ability are all the same operation under the hood:
/// clone the row (and its attributes/enum options/tags) and record an
/// <see cref="AbilityLineage"/> edge back to the original. There is no
/// "IsPublished" flag - whether an ability is on the community page is
/// entirely determined by whether an <see cref="AbilityPosting"/> exists
/// for it.
/// </summary>
public class AbilityDefinition : IHasUpdatedAt
{
    public Guid Id { get; set; }

    /// <summary>Null if this is a frozen, ownerless copy referenced only by an AbilityPosting.</summary>
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }

    /// <summary>The package this ability belongs to, if any.</summary>
    public Guid? PackageId { get; set; }
    public Package? Package { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<AttributeDefinition> Attributes { get; set; } = new List<AttributeDefinition>();

    public ICollection<AbilityDefinitionTag> Tags { get; set; } = new List<AbilityDefinitionTag>();

    /// <summary>Set if this ownerless copy is the one referenced by a community posting.</summary>
    public AbilityPosting? Posting { get; set; }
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

/// <summary>
/// One permanent edge in an ability's copy history: <see cref="ChildId"/>
/// was created by copying <see cref="ParentId"/> (via publishing,
/// downloading from the community page, or copying within your own
/// library/packages - all three are the same underlying operation).
///
/// This table is intentionally NOT a foreign-key relationship to
/// <see cref="AbilityDefinition"/> - <see cref="ChildId"/> and
/// <see cref="ParentId"/> are plain, unconstrained Guid columns. This is
/// deliberate: the whole point of this table is to be a permanent audit
/// trail that survives deletion of either side. If we used real FKs, a
/// delete would have to either be blocked (Restrict - but we want
/// definitions to remain deletable) or null out the column (SetNull - but
/// then we'd lose the id and couldn't tell "this used to point to
/// something" from "this never had a parent").
///
/// To display "who has worked on this ability" for a posting, walk this
/// table from the posted ability's id via <see cref="ParentId"/>
/// repeatedly, and for each id encountered, look up whether an
/// AbilityDefinition with that id still exists and still has a non-null
/// Owner (if either is gone, show as e.g. "Deleted ability"/"Deleted
/// user" for that link in the chain rather than failing).
///
/// When an AbilityDefinition is deleted, this table is deliberately left
/// untouched by the database - no cascade, no null-out. Application code
/// should additionally prune a row from this table once it becomes a
/// dead leaf (it's a Child but never a Parent of anything) since at that
/// point it serves no further purpose.
/// </summary>
public class AbilityLineage
{
    public Guid Id { get; set; }

    /// <summary>The id of the AbilityDefinition that was created by copying ParentId. Not a foreign key - see class remarks.</summary>
    public Guid ChildId { get; set; }

    /// <summary>The id of the AbilityDefinition that was copied from. Not a foreign key - see class remarks.</summary>
    public Guid ParentId { get; set; }
}
