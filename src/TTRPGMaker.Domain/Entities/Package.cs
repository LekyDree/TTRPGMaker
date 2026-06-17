namespace TTRPGMaker.Domain;

/// <summary>
/// A TTRPG package: a named game system containing a library of ability
/// definitions and one or more default character templates.
/// <see cref="IsPublished"/> controls whether it's visible on the
/// community page.
/// </summary>
public class Package : IHasUpdatedAt
{
    public Guid Id { get; set; }

    public Guid OwnerId { get; set; }
    public User Owner { get; set; } = null!;

    public required string Name { get; set; }

    public string? Description { get; set; }

    public bool IsPublished { get; set; }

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
