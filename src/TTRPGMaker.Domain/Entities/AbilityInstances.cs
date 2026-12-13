namespace TTRPGMaker.Domain;

/// <summary>
/// A character's independent copy of an <see cref="AbilityDefinition"/>.
/// Created by snapshotting the definition (and all its attributes) at the
/// moment the ability is added to the character - editing the original
/// definition afterward has no effect on this instance.
///
/// Belongs to a <see cref="Character"/>, and optionally to one of that
/// character's <see cref="CharacterCategory"/>s (null means uncategorized).
/// </summary>
public class AbilityInstance
{
    public Guid Id { get; set; }

    public Guid CharacterId { get; set; }
    public Character Character { get; set; } = null!;

    /// <summary>The category this ability is in, or null if it's uncategorized.</summary>
    public Guid? CategoryId { get; set; }
    public CharacterCategory? Category { get; set; }

    /// <summary>
    /// Soft reference back to the definition this was copied from, if any
    /// (custom abilities created directly on a character have no source).
    /// Used to check "has this ability been updated since I copied it?".
    ///
    /// Unlike most soft references in this schema, deleting the source
    /// AbilityDefinition while instances still reference it is blocked at
    /// the database level (Restrict, not SetNull) - the owner of the
    /// definition has to remove it from every character first. This
    /// reflects the rule that an ability definition can't be deleted while
    /// any character still has a live instance of it.
    /// </summary>
    public Guid? SourceId { get; set; }
    public AbilityDefinition? Source { get; set; }

    /// <summary>Copied from the source definition at snapshot time, then independent.</summary>
    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// The community posting this came from, carried over from the definition it
    /// was copied from, or the character posting it was downloaded with. Carried along by copies, so publishing it
    /// later records lineage back to that posting.
    /// </summary>
    public Guid? OriginPostingId { get; set; }
    public Posting? OriginPosting { get; set; }

    /// <summary>Position within its category, or within the character's uncategorized abilities.</summary>
    public int DisplayOrder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<AttributeInstance> Attributes { get; set; } = new List<AttributeInstance>();
}

/// <summary>
/// A character's independent copy of an <see cref="AttributeDefinition"/>,
/// with its own current value (or formula).
///
/// Exactly one of <see cref="Value"/> / <see cref="Formula"/> should be set
/// at a time - if <see cref="Formula"/> is set, it fully determines the
/// value (the UI should prevent direct editing), and <see cref="Value"/>
/// instead holds the *last computed result* of that formula, kept up to
/// date by the resolution service. This lets the API return a value for
/// this attribute without re-running every formula on every read.
/// </summary>
public class AttributeInstance
{
    public Guid Id { get; set; }

    public Guid AbilityInstanceId { get; set; }
    public AbilityInstance AbilityInstance { get; set; } = null!;

    /// <summary>Copied from the definition at snapshot time.</summary>
    public required string Name { get; set; }

    /// <summary>Copied from the definition at snapshot time, like the rest of the attribute's shape.</summary>
    public string? Description { get; set; }

    public AttributeType Type { get; set; }

    /// <summary>
    /// The current value, stored as text regardless of <see cref="Type"/>.
    /// If <see cref="Formula"/> is set, this holds the most recently
    /// computed result rather than a user-editable value.
    /// </summary>
    public string? Value { get; set; }

    /// <summary>Copied from the definition at snapshot time. If set, this attribute's value is computed, not edited directly.</summary>
    public string? Formula { get; set; }

    /// <summary>
    /// Why the formula couldn't produce a value (a syntax error, a missing
    /// reference, a circular reference...), in plain English. Set by the
    /// resolution service; when set, <see cref="Value"/> is null. Always null
    /// for attributes without a formula.
    /// </summary>
    public string? FormulaError { get; set; }

    public bool IsDisplayedInCard { get; set; }

    public int DisplayOrder { get; set; }

    // ----- Navigation properties -----

    /// <summary>
    /// The editable option list for <see cref="AttributeType.Enum"/>
    /// attributes - copied from the definition at snapshot time, but
    /// freely editable afterward (per our design: users can add/remove
    /// options on their own copy).
    /// </summary>
    public ICollection<EnumInstanceOption> EnumOptions { get; set; } = new List<EnumInstanceOption>();

    /// <summary>Attributes whose formulas reference this one - i.e. things to recompute when this changes.</summary>
    public ICollection<AttributeDependency> Dependents { get; set; } = new List<AttributeDependency>();

    /// <summary>Attributes this one's formula references.</summary>
    public ICollection<AttributeDependency> Dependencies { get; set; } = new List<AttributeDependency>();
}

/// <summary>
/// One valid option for an <see cref="AttributeType.Enum"/> attribute
/// instance. Starts as a copy of the definition's <see cref="EnumOption"/>
/// list, but can be edited independently per our design (the character
/// owner can add/remove options on their copy).
/// </summary>
public class EnumInstanceOption
{
    public Guid Id { get; set; }

    public Guid AttributeInstanceId { get; set; }
    public AttributeInstance AttributeInstance { get; set; } = null!;

    public required string Value { get; set; }

    public int DisplayOrder { get; set; }
}

/// <summary>
/// One edge in an attribute's dependency graph: <see cref="DependentId"/>'s
/// formula references <see cref="DependsOnId"/>.
///
/// This table is rebuilt (old rows deleted, new ones inserted) whenever an
/// attribute instance's formula is created or changed, by running the
/// formula through <c>DependencyExtractor</c> in TTRPGMaker.Formulas. The
/// resolution service uses it to find exactly which attributes need
/// recomputing when one attribute's value changes, without re-parsing any
/// formulas.
/// </summary>
public class AttributeDependency
{
    public Guid Id { get; set; }

    /// <summary>The attribute whose formula contains the reference (the one that needs recomputing).</summary>
    public Guid DependentId { get; set; }
    public AttributeInstance Dependent { get; set; } = null!;

    /// <summary>The attribute being referenced.</summary>
    public Guid DependsOnId { get; set; }
    public AttributeInstance DependsOn { get; set; } = null!;
}
