namespace TTRPGMaker.Domain;

/// <summary>
/// A community listing: one published ability, package or character. The
/// posting is the stable thing that likes, downloads, credits and lineage
/// attach to; the content itself lives in its <see cref="PostingVersion"/>s,
/// each an immutable JSON snapshot taken when that version was published.
/// The newest published version is the one shown.
///
/// A posting has no name of its own: <see cref="Name"/> is a copy of the
/// latest version's item name, kept here for search and sorting.
/// <see cref="Description"/> is the posting's own optional listing text,
/// separate from the item's description.
///
/// <see cref="LikeCount"/> and <see cref="DownloadCount"/> are cached counts
/// of the <see cref="PostingLike"/> / <see cref="PostingDownload"/> rows,
/// updated in the same transaction, so browse can sort on them cheaply. The
/// rows are the truth.
///
/// Postings are never hard-deleted once published. Deleting one makes it a
/// tombstone (<see cref="PostingStatus.Deleted"/>): its version content is
/// removed (unless it was ever reported: moderators keep it), but the row, its
/// name and its credits stay so lineage keeps working. Only never-published
/// drafts are really deleted. A moderator can remove one
/// (<see cref="PostingStatus.Removed"/>) and restore it.
/// </summary>
public class Posting
{
    public Guid Id { get; set; }

    public PostingKind Kind { get; set; }

    /// <summary>Null if the publisher's account has been deleted.</summary>
    public Guid? PublisherId { get; set; }
    public User? Publisher { get; set; }

    public PostingStatus Status { get; set; }

    /// <summary>The latest version's item name (the draft's while the posting is a draft).</summary>
    public required string Name { get; set; }

    /// <summary>The posting's own optional listing description.</summary>
    public string? Description { get; set; }

    public int LikeCount { get; set; }

    public int DownloadCount { get; set; }

    /// <summary>Comments that aren't deleted placeholders.</summary>
    public int CommentCount { get; set; }

    /// <summary>When false, the publisher has turned comments off: all of them are hidden and none can be added.</summary>
    public bool CommentsEnabled { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When version 1 was published. Null while a draft.</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>When the latest version was published. Null while a draft.</summary>
    public DateTimeOffset? LastVersionAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>When a moderator removed it (status Removed). Kept after a restore or delete, for history.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    /// <summary>The moderator's reason, shown to the publisher.</summary>
    public string? RemovalNote { get; set; }

    /// <summary>Set when it was removed only because of this (permanent) suspension; lifting it restores the posting.</summary>
    public Guid? RemovedBySuspensionId { get; set; }
    public Suspension? RemovedBySuspension { get; set; }

    // ----- Navigation properties -----

    public ICollection<PostingVersion> Versions { get; set; } = new List<PostingVersion>();
    public ICollection<PostingLike> Likes { get; set; } = new List<PostingLike>();
    public ICollection<PostingDownload> Downloads { get; set; } = new List<PostingDownload>();
    public ICollection<PostingCollaborator> Collaborators { get; set; } = new List<PostingCollaborator>();
    public ICollection<PostingCredit> Credits { get; set; } = new List<PostingCredit>();

    /// <summary>Search tags. Only ability postings have them; they become the ability's tags when downloaded.</summary>
    public ICollection<PostingTag> Tags { get; set; } = new List<PostingTag>();

    public ICollection<Comment> Comments { get; set; } = new List<Comment>();
}

/// <summary>
/// One version of a <see cref="Posting"/>: an immutable JSON snapshot of the
/// item at the time it was published. A version with no
/// <see cref="PublishedAt"/> is the posting's pending draft (at most one per
/// posting), waiting for its publisher to publish it once every collaborator
/// has accepted. Published versions can't be deleted. When the posting is
/// deleted, <see cref="Content"/> is cleared.
/// </summary>
public class PostingVersion
{
    public Guid Id { get; set; }

    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    /// <summary>1, 2, 3... per posting.</summary>
    public int VersionNumber { get; set; }

    /// <summary>The item's name in this version.</summary>
    public required string Name { get; set; }

    public string? ReleaseNotes { get; set; }

    /// <summary>The snapshot (jsonb). Null once the posting is deleted.</summary>
    public string? Content { get; set; }

    /// <summary>Character postings only: the package posting this character was built with.</summary>
    public Guid? RequiredPackagePostingId { get; set; }
    public Posting? RequiredPackagePosting { get; set; }

    /// <summary>Set exactly when <see cref="RequiredPackagePostingId"/> is.</summary>
    public PackageRequirement? PackageRequirement { get; set; }

    /// <summary>
    /// The postings the snapshotted content came from (the origins on the item
    /// and everything in it). Turned into lineage and credits when this
    /// version is published.
    /// </summary>
    public List<Guid> OriginPostingIds { get; set; } = new();

    /// <summary>
    /// The publisher's item the snapshot was taken from (an ability, package or
    /// character id, depending on the posting's kind). A soft reference with no
    /// FK: the item may be changed or deleted after the snapshot is taken.
    /// </summary>
    public Guid? SourceId { get; set; }

    /// <summary>
    /// The formula checks run on the snapshot when it was taken (jsonb: formula
    /// errors and outside references). Shown on the draft, and enforced when
    /// it's published.
    /// </summary>
    public string? Checks { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null while this is the posting's pending draft.</summary>
    public DateTimeOffset? PublishedAt { get; set; }
}

/// <summary>A user's like of a posting. One per (user, posting); the row's existence is the like.</summary>
public class PostingLike
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// That a user has downloaded a posting (any version, any number of times):
/// one row per (user, posting), from the first download. Kept with a null
/// user when the account is deleted, so download counts stay true.
/// </summary>
public class PostingDownload
{
    public Guid Id { get; set; }

    /// <summary>Null once the downloader's account is deleted.</summary>
    public Guid? UserId { get; set; }
    public User? User { get; set; }

    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A user invited to be credited as a collaborator on a posting. A draft (a
/// never-published posting, or a pending version) can only be published once
/// every collaborator has accepted; declined ones must be removed first.
/// Collaborators can't change the posting: they can only accept, decline, or
/// remove themselves.
/// </summary>
public class PostingCollaborator
{
    public Guid Id { get; set; }

    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public CollaboratorStatus Status { get; set; }

    public DateTimeOffset InvitedAt { get; set; }

    public DateTimeOffset? RespondedAt { get; set; }
}

/// <summary>
/// One person credited on a posting: "<see cref="CreditedUserId"/> was the
/// <see cref="Role"/> of <see cref="ViaPostingId"/>". A posting's own
/// publisher and collaborators have ViaPostingId == PostingId; everyone else
/// came in through an ancestor posting.
///
/// Credits are worked out when a version is published (the posting's own
/// people, plus every credit of every parent posting, whose credits already
/// include their own ancestors), so the full list is one query and nothing
/// that happens upstream later can shrink it. They only grow: a new version
/// can add ancestors but never removes earlier credits.
///
/// <see cref="CreditedUserId"/> and <see cref="ViaPostingId"/> are plain
/// columns with no foreign keys, so deletions never touch them. A credited
/// user who no longer exists is shown as a deleted user (user ids are never
/// reused, so distinct ids count distinct deleted users).
/// </summary>
public class PostingCredit
{
    public Guid Id { get; set; }

    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    /// <summary>Not a foreign key - see class remarks.</summary>
    public Guid CreditedUserId { get; set; }

    public CreditRole Role { get; set; }

    /// <summary>The posting where this user was publisher/collaborator. Not a foreign key.</summary>
    public Guid ViaPostingId { get; set; }
}

/// <summary>
/// "<see cref="ChildPostingId"/> was built from content downloaded from
/// <see cref="ParentPostingId"/>." Written when a version is published,
/// from the origins recorded on the published item and everything in it.
/// Plain columns with no foreign keys, never touched by deletes.
/// </summary>
public class PostingLineage
{
    public Guid Id { get; set; }

    public Guid ChildPostingId { get; set; }

    public Guid ParentPostingId { get; set; }
}

/// <summary>A tag on an ability posting.</summary>
public class PostingTag
{
    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    public Guid TagId { get; set; }
    public Tag Tag { get; set; } = null!;
}

/// <summary>
/// Something a user should know about, such as a collaboration invite. The
/// type plus the optional posting and actor say what it's about; the
/// frontend writes the text.
/// </summary>
public class Notification
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public NotificationType Type { get; set; }

    public Guid? PostingId { get; set; }
    public Posting? Posting { get; set; }

    /// <summary>
    /// For CommentLiked / CommentReplied: your comment it's about. Deleted
    /// with the comment.
    /// </summary>
    public Guid? CommentId { get; set; }
    public Comment? Comment { get; set; }

    /// <summary>
    /// For a single (not summary) PostingCommented / CommentReplied: the new
    /// comment. Deleted with it.
    /// </summary>
    public Guid? ReplyId { get; set; }
    public Comment? Reply { get; set; }

    /// <summary>The user who caused it (the latest one, for a summary). Null if their account has been deleted.</summary>
    public Guid? ActorId { get; set; }
    public User? Actor { get; set; }

    /// <summary>How many people it covers: 1, or more for a summary.</summary>
    public int Count { get; set; } = 1;

    /// <summary>The admin's message, for moderation notifications.</summary>
    public string? Note { get; set; }

    /// <summary>For AccountSuspended / SuspensionLifted and suspension appeal decisions.</summary>
    public Guid? SuspensionId { get; set; }
    public Suspension? Suspension { get; set; }

    /// <summary>For AppealApproved / AppealDenied.</summary>
    public Guid? AppealId { get; set; }
    public Appeal? Appeal { get; set; }

    /// <summary>For group notifications. Deleted with the group.</summary>
    public Guid? GroupId { get; set; }
    public Group? Group { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>
/// A comment on a live posting, or a reply to another comment (nested to any
/// depth). Deleting a comment that has replies leaves a placeholder (Body,
/// author and DeletedAt cleared/set) so the thread stays intact; placeholders
/// with no replies left are removed. All of a posting's comments are deleted
/// when the posting is.
/// </summary>
public class Comment
{
    public Guid Id { get; set; }

    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    /// <summary>The comment this replies to; null for a top-level comment.</summary>
    public Guid? ParentId { get; set; }
    public Comment? Parent { get; set; }

    /// <summary>Null if the author's account was deleted ("Deleted user") or the comment is a deleted placeholder.</summary>
    public Guid? AuthorId { get; set; }
    public User? Author { get; set; }

    /// <summary>Plain text. Null once deleted.</summary>
    public string? Body { get; set; }

    public int LikeCount { get; set; }

    /// <summary>Direct replies, placeholders included.</summary>
    public int ReplyCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? EditedAt { get; set; }

    /// <summary>Set when the author deleted it but replies keep it as a placeholder.</summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Set while a moderator has it removed ("[removed by moderators]"): its
    /// body is kept but hidden, and it can't be liked, replied to or edited.
    /// </summary>
    public DateTimeOffset? RemovedAt { get; set; }

    public string? RemovalNote { get; set; }

    /// <summary>Set when it was removed only because of this (permanent) suspension.</summary>
    public Guid? RemovedBySuspensionId { get; set; }
    public Suspension? RemovedBySuspension { get; set; }

    public ICollection<Comment> Replies { get; set; } = new List<Comment>();
}

/// <summary>A user's like of a comment. One per (user, comment).</summary>
public class CommentLike
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public Guid CommentId { get; set; }
    public Comment Comment { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// The notification timer for one user, one activity type and one subject
/// (a posting, or a comment). While WindowEndsAt is in the future, activity
/// is collected in PendingActorIds (distinct people) instead of notified;
/// when the window ends, a summary goes out if anyone is pending and the
/// next window starts. See <see cref="NotificationFrequency"/>.
/// </summary>
public class NotificationTimer
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public NotificationType Type { get; set; }

    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    /// <summary>Set for comment activity (CommentLiked, CommentReplied).</summary>
    public Guid? CommentId { get; set; }
    public Comment? Comment { get; set; }

    /// <summary>CommentId if set, otherwise PostingId: what the timer is unique on.</summary>
    public Guid SubjectId { get; set; }

    public DateTimeOffset WindowEndsAt { get; set; }

    public List<Guid> PendingActorIds { get; set; } = new();
}
