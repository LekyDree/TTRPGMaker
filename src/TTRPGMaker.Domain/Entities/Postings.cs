namespace TTRPGMaker.Domain;

/// <summary>
/// A community listing for an ability. This is what actually makes an
/// ability visible on the community page - there is no "IsPublished" flag
/// on AbilityDefinition itself.
///
/// Publishing copies the ability (and its attributes/enum options/tags)
/// into a brand new AbilityDefinition with OwnerId == null, and this
/// posting points at that frozen copy via <see cref="PostedAbilityId"/>.
/// The publisher's own working copy (the one they edited and clicked
/// "publish" on) is untouched and stays in their library - editing it
/// later does not affect what's posted, exactly like every other
/// copy-on-add in this app.
///
/// Likes and download counts are intentionally not stored here - see
/// <see cref="AbilityLike"/> (count rows for likes) and
/// <see cref="AbilityLineage"/> (count rows where ParentId ==
/// PostedAbilityId for downloads) to avoid duplicating information that
/// can be derived.
/// </summary>
public class AbilityPosting
{
    public Guid Id { get; set; }

    /// <summary>Null if the publishing user has since been deleted - the posting itself still stands.</summary>
    public Guid? PublisherId { get; set; }
    public User? Publisher { get; set; }

    /// <summary>The frozen, ownerless AbilityDefinition this posting makes public.</summary>
    public Guid PostedAbilityId { get; set; }
    public AbilityDefinition PostedAbility { get; set; } = null!;

    public PostingStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<AbilityLike> Likes { get; set; } = new List<AbilityLike>();
}

/// <summary>
/// A community listing for a package. Same shape and reasoning as
/// <see cref="AbilityPosting"/> - see its remarks for the full
/// explanation of the publish-as-copy pattern.
/// </summary>
public class PackagePosting
{
    public Guid Id { get; set; }

    public Guid? PublisherId { get; set; }
    public User? Publisher { get; set; }

    /// <summary>The frozen, ownerless Package this posting makes public.</summary>
    public Guid PostedPackageId { get; set; }
    public Package PostedPackage { get; set; } = null!;

    public PostingStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<PackageLike> Likes { get; set; } = new List<PackageLike>();
}

/// <summary>
/// A community listing for a character. Same shape and reasoning as
/// <see cref="AbilityPosting"/> - see its remarks for the full
/// explanation of the publish-as-copy pattern. Expected to be used less
/// often than ability/package postings, but supported for the same
/// reason (e.g. someone builds a character that plays like a known
/// fictional character, and others want to copy it).
/// </summary>
public class CharacterPosting
{
    public Guid Id { get; set; }

    public Guid? PublisherId { get; set; }
    public User? Publisher { get; set; }

    /// <summary>The frozen, ownerless Character this posting makes public.</summary>
    public Guid PostedCharacterId { get; set; }
    public Character PostedCharacter { get; set; } = null!;

    public PostingStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // ----- Navigation properties -----

    public ICollection<CharacterLike> Likes { get; set; } = new List<CharacterLike>();
}
