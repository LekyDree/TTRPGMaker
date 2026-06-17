namespace TTRPGMaker.Domain;

/// <summary>
/// Records that a user has liked an <see cref="AbilityPosting"/>. A row's
/// existence is the like - there's no stored like count anywhere; the
/// count is COUNT(*) of these rows for a given posting, and "has the
/// current user liked this" is just an existence check. This avoids
/// storing a count that could drift out of sync with the actual rows.
/// </summary>
public class AbilityLike
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid PostingId { get; set; }
    public AbilityPosting Posting { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Same shape and reasoning as <see cref="AbilityLike"/>, for package postings.</summary>
public class PackageLike
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid PostingId { get; set; }
    public PackagePosting Posting { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Same shape and reasoning as <see cref="AbilityLike"/>, for character postings.</summary>
public class CharacterLike
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid PostingId { get; set; }
    public CharacterPosting Posting { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}
