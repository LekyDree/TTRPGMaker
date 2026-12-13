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
/// stay so lineage still works, but its content is gone.
/// </summary>
public enum PostingStatus
{
    Draft,
    Active,
    Deleted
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
    CollaboratorLeft
}
