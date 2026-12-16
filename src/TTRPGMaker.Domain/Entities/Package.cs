namespace TTRPGMaker.Domain;

/// <summary>
/// A TTRPG package: a named game system containing a library of ability
/// definitions and one or more default character templates. Publishing it
/// snapshots all of that into a <see cref="PostingVersion"/>.
/// </summary>
public class Package : IHasUpdatedAt
{
    public Guid Id { get; set; }

    /// <summary>
    /// Who added it. Null only for a group package whose owner deleted their
    /// account while the group had no owner to receive it (CK_Packages_Owner).
    /// </summary>
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }

    /// <summary>
    /// The group it belongs to, or null for a personal package. Group packages
    /// are shared with the group's members, subject to its rules and
    /// visibility settings. Deleted with the group.
    /// </summary>
    public Guid? GroupId { get; set; }
    public Group? Group { get; set; }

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
}
