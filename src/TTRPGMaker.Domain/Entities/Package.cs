namespace TTRPGMaker.Domain;

/// <summary>
/// A TTRPG package: a named game system containing a library of ability
/// definitions and one or more default character templates.
///
/// <see cref="OwnerId"/> is nullable, same as <see cref="AbilityDefinition.OwnerId"/>:
/// a row with a real owner is someone's editable package. A row with
/// OwnerId == null is a frozen, ownerless copy that only a
/// <see cref="PackagePosting"/> points to. There is no "IsPublished" flag -
/// whether a package is on the community page is entirely determined by
/// whether a PackagePosting exists for it. See <see cref="PackageLineage"/>
/// for how copy/publish/download history is tracked.
/// </summary>
public class Package : IHasUpdatedAt
{
    public Guid Id { get; set; }

    /// <summary>Null if this is a frozen, ownerless copy referenced only by a PackagePosting.</summary>
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // ----- Navigation properties -----

    /// <summary>
    /// Ability definitions that belong to this package. Note that an
    /// ability can exist without belonging to any package (it'll just
    /// live in its owner's personal library) - this is the inverse of
    /// AbilityDefinition's nullable PackageId.
    /// </summary>
    public ICollection<AbilityDefinition> AbilityDefinitions { get; set; } = new List<AbilityDefinition>();

    public ICollection<DefaultCharacter> DefaultCharacters { get; set; } = new List<DefaultCharacter>();

    /// <summary>Real characters that were created using this package.</summary>
    public ICollection<Character> Characters { get; set; } = new List<Character>();

    /// <summary>Set if this ownerless copy is the one referenced by a community posting.</summary>
    public PackagePosting? Posting { get; set; }
}

/// <summary>
/// One permanent edge in a package's copy history - same shape and same
/// "no real FK, never touched by deletes" reasoning as
/// <see cref="AbilityLineage"/>. Note that copying a package also copies
/// every ability definition inside it, but those copies do NOT get their
/// own individual AbilityLineage edges - the package's lineage is the
/// single source of truth for "where did this package (and everything in
/// it) come from", so we don't duplicate that history per-ability.
/// </summary>
public class PackageLineage
{
    public Guid Id { get; set; }

    /// <summary>The id of the Package that was created by copying ParentId. Not a foreign key.</summary>
    public Guid ChildId { get; set; }

    /// <summary>The id of the Package that was copied from. Not a foreign key.</summary>
    public Guid ParentId { get; set; }
}
