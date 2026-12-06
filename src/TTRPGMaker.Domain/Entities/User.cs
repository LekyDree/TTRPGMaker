namespace TTRPGMaker.Domain;

/// <summary>
/// A registered user. Owns ability definitions, packages, and characters,
/// and can be granted access to other users' characters via
/// <see cref="CharacterShare"/>.
///
/// Users are hard-deleted (no soft-delete/anonymization). When a user is
/// deleted: their *owned* rows (AbilityDefinition/Package/Character with
/// OwnerId pointing at them) cascade-delete, since those are private
/// working copies. Rows they previously *published* are unaffected,
/// because publishing copies the content into a brand new, permanently
/// ownerless (OwnerId == null) AbilityDefinition/Package/Character that
/// only a Posting points to - it was never owned by anyone, so user
/// deletion has nothing to cascade through. The Posting's PublisherId
/// simply gets set to null, same as a "deleted user" attribution anywhere
/// else (e.g. AbilityLineage).
/// </summary>
public class User
{
    public Guid Id { get; set; }

    public required string Username { get; set; }

    public required string Email { get; set; }

    /// <summary>BCrypt hash of the user's password - never the plain password.</summary>
    public required string PasswordHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ----- Navigation properties -----
    // These let EF Core load related rows (e.g. user.AbilityDefinitions)
    // and are also how we describe the relationships to EF Core in the
    // first place. They're initialized to empty collections so code that
    // hasn't loaded them yet doesn't have to null-check.

    /// <summary>This user's own ability definitions - personal library and/or packages. Ownerless (published) copies are not included here.</summary>
    public ICollection<AbilityDefinition> AbilityDefinitions { get; set; } = new List<AbilityDefinition>();

    /// <summary>This user's own packages. Ownerless (published) copies are not included here.</summary>
    public ICollection<Package> Packages { get; set; } = new List<Package>();

    /// <summary>This user's own characters. Ownerless (published) copies are not included here.</summary>
    public ICollection<Character> Characters { get; set; } = new List<Character>();

    /// <summary>Characters shared *with* this user by other users.</summary>
    public ICollection<CharacterShare> CharacterShares { get; set; } = new List<CharacterShare>();

    /// <summary>Community postings this user has published (abilities, packages, and characters separately).</summary>
    public ICollection<AbilityPosting> AbilityPostings { get; set; } = new List<AbilityPosting>();
    public ICollection<PackagePosting> PackagePostings { get; set; } = new List<PackagePosting>();
    public ICollection<CharacterPosting> CharacterPostings { get; set; } = new List<CharacterPosting>();

    /// <summary>Postings this user has liked (abilities, packages, and characters separately).</summary>
    public ICollection<AbilityLike> AbilityLikes { get; set; } = new List<AbilityLike>();
    public ICollection<PackageLike> PackageLikes { get; set; } = new List<PackageLike>();
    public ICollection<CharacterLike> CharacterLikes { get; set; } = new List<CharacterLike>();

    /// <summary>Active and expired refresh tokens issued to this user. See <see cref="RefreshToken"/>.</summary>
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
}
