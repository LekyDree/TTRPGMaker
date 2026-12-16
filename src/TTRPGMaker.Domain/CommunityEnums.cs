namespace TTRPGMaker.Domain;

/// <summary>What a <see cref="Posting"/> publishes.</summary>
public enum PostingKind
{
    Ability,
    Package,
    Character
}

/// <summary>
/// Where a <see cref="Posting"/> is in its life. A Draft has never been
/// published (it is waiting for collaborators, or for its publisher) and is
/// only visible to its publisher and collaborators. Active is live on the
/// community page. Deleted is a tombstone: the row, its name and its credits
/// stay so lineage still works, but its content is gone. Removed was taken
/// down by a moderator: hidden like a tombstone, but its content is kept so it
/// can be restored.
/// </summary>
public enum PostingStatus
{
    Draft,
    Active,
    Deleted,
    Removed
}

/// <summary>How strongly a character posting points at the package it was built with.</summary>
public enum PackageRequirement
{
    /// <summary>Downloading warns that the package is recommended.</summary>
    Warn,

    /// <summary>Downloading needs the package: download it alongside, or pick one of yours.</summary>
    Require
}

/// <summary>Where an invited collaborator stands.</summary>
public enum CollaboratorStatus
{
    Pending,
    Accepted,
    Declined
}

/// <summary>What a credited user did on the posting the credit is <c>via</c>.</summary>
public enum CreditRole
{
    Publisher,
    Collaborator
}

/// <summary>What a <see cref="Notification"/> is about.</summary>
public enum NotificationType
{
    /// <summary>The actor invited you to collaborate on the posting.</summary>
    CollaborationInvite,

    /// <summary>The actor accepted your collaboration invite.</summary>
    CollaborationAccepted,

    /// <summary>The actor declined your collaboration invite.</summary>
    CollaborationDeclined,

    /// <summary>The actor removed themself as a collaborator on your posting.</summary>
    CollaboratorLeft,

    // The activity types below can be summaries: Count people did it since the
    // last notification of the same type about the same posting or comment
    // (Actor is then the latest of them). See NotificationFrequency.

    /// <summary>People liked a posting you published (or collaborated on).</summary>
    PostingLiked,

    /// <summary>People downloaded a posting you published (or collaborated on).</summary>
    PostingDownloaded,

    /// <summary>People commented (top-level) on a posting you published (or collaborated on).</summary>
    PostingCommented,

    /// <summary>People liked your comment.</summary>
    CommentLiked,

    /// <summary>People replied directly to your comment.</summary>
    CommentReplied,

    // Moderation notifications: always sent. Note carries the admin's message where there is one.

    /// <summary>A report you made was resolved and action was taken.</summary>
    ReportActionTaken,

    /// <summary>A report you made was resolved with no action.</summary>
    ReportDismissed,

    PostingRemoved,
    PostingRestored,
    CommentRemoved,
    CommentRestored,

    /// <summary>Your appeal was approved (the item is restored, or the suspension lifted).</summary>
    AppealApproved,

    AppealDenied,

    /// <summary>You were suspended (SuspensionId says for how long).</summary>
    AccountSuspended,

    SuspensionLifted,

    /// <summary>An admin reset your username to a random one; you can choose a new one.</summary>
    UsernameReset,

    // Group notifications: always sent. GroupId says which group.

    /// <summary>The actor (a GM) invited you to the group.</summary>
    GroupInvite,

    /// <summary>A GM removed you from the group.</summary>
    GroupKicked,

    /// <summary>Your role changed (Player/GM, or your player role).</summary>
    GroupRoleChanged,

    /// <summary>You are now the group's owner (transferred to you, or inherited when the owner deleted their account).</summary>
    GroupOwnershipTransferred
}

/// <summary>
/// How often a user hears about activity on their postings or comments.
/// Never: not at all. Sometimes: the first like/download/comment/reply is
/// notified at once and starts a one-week timer; anything during the week
/// is sent as one summary when it ends, which starts the next week; a week
/// with nothing in it lets the next one through at once. Often: the same
/// with a one-day timer. For replies to comments, Sometimes notifies the
/// first five replies at once before the timer starts, and Often notifies
/// every reply at once.
/// </summary>
public enum NotificationFrequency
{
    Never,
    Sometimes,
    Often
}
