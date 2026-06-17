namespace TTRPGMaker.Domain;

/// <summary>
/// A real character belonging to a user. Built either from a
/// <see cref="DefaultCharacter"/> template (in which case
/// <see cref="DefaultCharacterId"/> is set and its categories/abilities
/// were copied in at creation time) or from scratch.
/// </summary>
public class Character : IHasUpdatedAt
{
    public Guid Id { get; set; }

    public Guid OwnerId { get; set; }
    public User Owner { get; set; } = null!;

    public Guid PackageId { get; set; }
    public Package Package { get; set; } = null!;

    /// <summary>The template this character was created from, if any.</summary>
    public Guid? DefaultCharacterId { get; set; }
    public DefaultCharacter? DefaultCharacter { get; set; }

    public required string Name { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<CharacterCategory> Categories { get; set; } = new List<CharacterCategory>();

    /// <summary>Other users this character has been shared with.</summary>
    public ICollection<CharacterShare> Shares { get; set; } = new List<CharacterShare>();
}

/// <summary>
/// A category of abilities on a character's sheet - e.g. "Stats",
/// "Combat", "Resources". Every <see cref="AbilityInstance"/> on a
/// character must belong to exactly one of these; a character always has
/// at least one category.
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
