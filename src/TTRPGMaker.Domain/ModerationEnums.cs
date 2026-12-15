namespace TTRPGMaker.Domain;

/// <summary>Why something was reported. Username reports the poster's or commenter's username.</summary>
public enum ReportReason
{
    Spam,
    Harassment,
    HatefulOrExplicit,
    StolenContent,
    Username,
    Other
}

/// <summary>Open until an admin resolves the reported item: ActionTaken (removed, username reset or user suspended) or Dismissed.</summary>
public enum ReportStatus
{
    Open,
    ActionTaken,
    Dismissed
}

/// <summary>Withdrawn: the owner deleted the item while the appeal was pending.</summary>
public enum AppealStatus
{
    Pending,
    Approved,
    Denied,
    Withdrawn
}

/// <summary>
/// Week: no new postings, comments or reports for 7 days. Permanent: the
/// same until lifted, and every live posting and comment of the user is
/// removed (and comes back if the suspension is lifted).
/// </summary>
public enum SuspensionKind
{
    Week,
    Permanent
}

/// <summary>What an admin did, for the moderation history.</summary>
public enum ModerationActionType
{
    RemovePosting,
    RestorePosting,
    RemoveComment,
    RestoreComment,
    DismissReports,
    ResetUsername,
    Suspend,
    LiftSuspension,
    ApproveAppeal,
    DenyAppeal
}
