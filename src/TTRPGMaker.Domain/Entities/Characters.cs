namespace TTRPGMaker.Domain;

/// <summary>
/// A real character belonging to a user. Built either from a
/// <see cref="DefaultCharacter"/> template (in which case
/// <see cref="PackageId"/> and <see cref="DefaultCharacterId"/> are set and
/// the template's categories/abilities were copied in at creation time) or
/// from scratch, standalone (no package). Any ability the user owns can be
/// added to any of their characters. Ability names are unique per character.
///
/// <see cref="OwnerId"/> is nullable, same reasoning as
/// <see cref="AbilityDefinition.OwnerId"/> and <see cref="Package.OwnerId"/>:
/// a row with a real owner is someone's editable character. A row with
/// OwnerId == null is a frozen, ownerless copy that only a
/// <see cref="CharacterPosting"/> points to. Characters can be published
/// to the community page too (e.g. a character built to play like a
/// specific fictional character, that other people want to copy) - see
/// <see cref="CharacterLineage"/> for copy/publish/download history.
/// </summary>
public class Character : IHasUpdatedAt
{
    public Guid Id { get; set; }

    /// <summary>Null if this is a frozen, ownerless copy referenced only by a CharacterPosting.</summary>
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }

    /// <summary>The package this character was created from (via one of its templates), or null for a standalone character.</summary>
    public Guid? PackageId { get; set; }
    public Package? Package { get; set; }

    /// <summary>The template this character was created from, if any.</summary>
    public Guid? DefaultCharacterId { get; set; }
    public DefaultCharacter? DefaultCharacter { get; set; }

    public required string Name { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<CharacterCategory> Categories { get; set; } = new List<CharacterCategory>();

    /// <summary>Every ability on this character, categorized or not.</summary>
    public ICollection<AbilityInstance> Abilities { get; set; } = new List<AbilityInstance>();

    /// <summary>Other users this character has been shared with.</summary>
    public ICollection<CharacterShare> Shares { get; set; } = new List<CharacterShare>();

    /// <summary>Set if this ownerless copy is the one referenced by a community posting.</summary>
    public CharacterPosting? Posting { get; set; }
}

/// <summary>
/// A category of abilities on a character's sheet - e.g. "Stats",
/// "Combat", "Resources". An <see cref="AbilityInstance"/> is in at most
/// one of these (it can also be uncategorized), and a character can have
/// zero categories.
/// </summary>
public class CharacterCategory
{
    public Guid Id { get; set; }

    public Guid CharacterId { get; set; }
    public Character Character { get; set; } = null!;

    public required string Name { get; set; }

    public int DisplayOrder { get; set; }

    // ----- Navigation properties -----

    public ICollection<AbilityInstance> Abilities { get; set; } = new List<AbilityInstance>();
}

/// <summary>
/// Grants another user access to a character. <see cref="SharePermission.View"/>
/// allows read-only viewing; <see cref="SharePermission.Edit"/> (a later
/// feature) would allow modifying the character's ability instances.
/// </summary>
public class CharacterShare
{
    public Guid Id { get; set; }

    public Guid CharacterId { get; set; }
    public Character Character { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public SharePermission Permission { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// One permanent edge in a character's copy history - same shape and same
/// "no real FK, never touched by deletes" reasoning as
/// <see cref="AbilityLineage"/> and <see cref="PackageLineage"/>.
/// </summary>
public class CharacterLineage
{
    public Guid Id { get; set; }

    /// <summary>The id of the Character that was created by copying ParentId. Not a foreign key.</summary>
    public Guid ChildId { get; set; }

    /// <summary>The id of the Character that was copied from. Not a foreign key.</summary>
    public Guid ParentId { get; set; }
}
