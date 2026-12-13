namespace TTRPGMaker.Domain;

/// <summary>
/// A real character belonging to a user. Built either from a
/// <see cref="DefaultCharacter"/> template (in which case
/// <see cref="PackageId"/> and <see cref="DefaultCharacterId"/> are set and
/// the template's categories/abilities were copied in at creation time),
/// from scratch, standalone (no package), or by downloading a character
/// posting. Any ability the user owns can be added to any of their
/// characters. Ability names are unique per character.
/// </summary>
public class Character : IHasUpdatedAt
{
    public Guid Id { get; set; }

    public Guid OwnerId { get; set; }
    public User Owner { get; set; } = null!;

    /// <summary>The package this character was created from (via one of its templates), or null for a standalone character.</summary>
    public Guid? PackageId { get; set; }
    public Package? Package { get; set; }

    /// <summary>The template this character was created from, if any.</summary>
    public Guid? DefaultCharacterId { get; set; }
    public DefaultCharacter? DefaultCharacter { get; set; }

    public required string Name { get; set; }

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

    public ICollection<CharacterCategory> Categories { get; set; } = new List<CharacterCategory>();

    /// <summary>Every ability on this character, categorized or not.</summary>
    public ICollection<AbilityInstance> Abilities { get; set; } = new List<AbilityInstance>();

    /// <summary>Other users this character has been shared with.</summary>
    public ICollection<CharacterShare> Shares { get; set; } = new List<CharacterShare>();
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
