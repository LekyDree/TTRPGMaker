namespace TTRPGMaker.Domain;

/// <summary>
/// A user's report of a posting or a comment. One per (reporter, item) ever:
/// it can be withdrawn (deleted) while Open, but once resolved the reporter
/// can't report that item again. Reports are history and outlive what they're
/// about: CommentId has no foreign key, and the comment's text, the reported
/// user's username and the posting's version are copied in when reporting.
/// </summary>
public class Report
{
    public Guid Id { get; set; }

    /// <summary>Null if the reporter's account was deleted.</summary>
    public Guid? ReporterId { get; set; }
    public User? Reporter { get; set; }

    /// <summary>The reported posting, or the posting the reported comment is on.</summary>
    public Guid PostingId { get; set; }
    public Posting Posting { get; set; } = null!;

    /// <summary>Set for a comment report. No foreign key: the comment may be deleted later.</summary>
    public Guid? CommentId { get; set; }

    /// <summary>The publisher or comment author at the time. Null if that account was deleted.</summary>
    public Guid? ReportedUserId { get; set; }
    public User? ReportedUser { get; set; }

    /// <summary>The reported user's username at the time (it may be reset or changed since).</summary>
    public string? ReportedUsername { get; set; }

    public ReportReason Reason { get; set; }

    /// <summary>Optional, except required for Other.</summary>
    public string? Details { get; set; }

    /// <summary>The comment's text at the time (comment reports).</summary>
    public string? CommentBody { get; set; }

    /// <summary>The posting's latest version at the time (posting reports).</summary>
    public int? VersionNumber { get; set; }

    public ReportStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public Guid? ResolvedById { get; set; }
    public User? ResolvedBy { get; set; }
}

/// <summary>
/// A user's appeal of a moderator removal (of their posting or comment) or of
/// their suspension. One per removal (a restored item removed again can be
/// appealed again) and one per suspension. Approving restores the item, or
/// lifts the suspension; denying changes nothing.
/// </summary>
public class Appeal
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>The appealed posting, or the posting the appealed comment is on. Null for a suspension appeal.</summary>
    public Guid? PostingId { get; set; }
    public Posting? Posting { get; set; }

    /// <summary>Set for a comment appeal. No foreign key, like reports.</summary>
    public Guid? CommentId { get; set; }

    public Guid? SuspensionId { get; set; }
    public Suspension? Suspension { get; set; }

    public required string Text { get; set; }

    public AppealStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public Guid? DecidedById { get; set; }
    public User? DecidedBy { get; set; }

    /// <summary>The admin's note to the user.</summary>
    public string? DecisionNote { get; set; }
}

/// <summary>
/// A suspension: no new postings, comments, reports, or collaborator invites.
/// Active while not lifted and (for a week) not past EndsAt. A permanent one
/// also removes the user's live postings and comments, marking them with
/// RemovedBySuspensionId so that lifting it brings exactly those back.
/// </summary>
public class Suspension
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public SuspensionKind Kind { get; set; }

    /// <summary>The admin's reason, shown to the user.</summary>
    public string? Reason { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Null for a permanent suspension.</summary>
    public DateTimeOffset? EndsAt { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public DateTimeOffset? LiftedAt { get; set; }

    public Guid? LiftedById { get; set; }
    public User? LiftedBy { get; set; }

    public string? LiftNote { get; set; }
}

/// <summary>One thing an admin did. With reports and appeals, this is the moderation history.</summary>
public class ModerationAction
{
    public Guid Id { get; set; }

    public ModerationActionType Type { get; set; }

    /// <summary>Null if the admin's account was deleted.</summary>
    public Guid? AdminId { get; set; }
    public User? Admin { get; set; }

    /// <summary>The user acted on (item owner, suspended user...). Null if deleted.</summary>
    public Guid? UserId { get; set; }
    public User? User { get; set; }

    public Guid? PostingId { get; set; }
    public Posting? Posting { get; set; }

    /// <summary>No foreign key, like reports.</summary>
    public Guid? CommentId { get; set; }

    public Guid? SuspensionId { get; set; }
    public Suspension? Suspension { get; set; }

    public Guid? AppealId { get; set; }
    public Appeal? Appeal { get; set; }

    /// <summary>The admin's note (shown to the user for removals, suspensions and resets).</summary>
    public string? Note { get; set; }

    /// <summary>Extra facts, e.g. the old username for a reset.</summary>
    public string? Details { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
