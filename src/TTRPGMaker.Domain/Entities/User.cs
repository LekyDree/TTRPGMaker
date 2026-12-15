namespace TTRPGMaker.Domain;

/// <summary>
/// A registered user. Owns ability definitions, packages, and characters,
/// and can be granted access to other users' characters via
/// <see cref="CharacterShare"/>.
///
/// Users are hard-deleted. Their owned rows are deleted with them. Their
/// community postings stay up with a null publisher, and their credits stay
/// (credits have no foreign key) and show as a deleted user.
/// </summary>
public class User
{
    public Guid Id { get; set; }

    public required string Username { get; set; }

    public required string Email { get; set; }

    /// <summary>BCrypt hash of the user's password - never the plain password.</summary>
    public required string PasswordHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Moderators. Granted only from the command line (dotnet run -- admin grant NAME), never through the API.</summary>
    public bool IsAdmin { get; set; }

    /// <summary>Activity on postings you published.</summary>
    public NotificationFrequency PostNotifications { get; set; } = NotificationFrequency.Sometimes;

    /// <summary>Likes of and replies to your comments.</summary>
    public NotificationFrequency CommentNotifications { get; set; } = NotificationFrequency.Sometimes;

    /// <summary>Also hear about postings you're an accepted collaborator on (at the PostNotifications frequency).</summary>
    public bool CollaborationNotifications { get; set; }

    // ----- Navigation properties -----
    // These let EF Core load related rows (e.g. user.AbilityDefinitions)
    // and are also how we describe the relationships to EF Core in the
    // first place. They're initialized to empty collections so code that
    // hasn't loaded them yet doesn't have to null-check.

    public ICollection<AbilityDefinition> AbilityDefinitions { get; set; } = new List<AbilityDefinition>();

    public ICollection<Package> Packages { get; set; } = new List<Package>();

    public ICollection<Character> Characters { get; set; } = new List<Character>();

    /// <summary>Characters shared *with* this user by other users.</summary>
    public ICollection<CharacterShare> CharacterShares { get; set; } = new List<CharacterShare>();

    /// <summary>Community postings this user published.</summary>
    public ICollection<Posting> Postings { get; set; } = new List<Posting>();

    public ICollection<PostingLike> PostingLikes { get; set; } = new List<PostingLike>();

    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();

    /// <summary>Active and expired refresh tokens issued to this user. See <see cref="RefreshToken"/>.</summary>
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
}
