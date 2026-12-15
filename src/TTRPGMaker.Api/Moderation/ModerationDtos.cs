using System.Text.Json.Serialization;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Moderation;

// ----- Requests -----

/// <summary>Details are optional (max 1000), except required when the reason is Other.</summary>
public record CreateReportRequest([property: JsonRequired] ReportReason Reason, string? Details = null);

/// <summary>Why the removal or suspension should be undone (max 2000).</summary>
public record AppealRequest([property: JsonRequired] string Text);

public record ChangeUsernameRequest([property: JsonRequired] string Username);

/// <summary>
/// Resolves a reported posting or comment, closing all its open reports. Any
/// mix of: remove it, reset its owner's username, suspend its owner (Week or
/// Permanent). With none of them, the reports are dismissed. Note is the
/// admin's message to the owner (max 2000).
/// </summary>
public record ResolveRequest(bool Remove = false, bool ResetUsername = false, SuspensionKind? Suspend = null, string? Note = null);

/// <summary>An optional admin note (max 2000), shown to the user.</summary>
public record NoteRequest(string? Note = null);

public record SuspendRequest([property: JsonRequired] SuspensionKind Kind, string? Note = null);

// ----- User-facing responses -----

public record ReportResponse(
    Guid Id,
    Guid PostingId,
    Guid? CommentId,
    string? PostingName,
    ReportReason Reason,
    string? Details,
    ReportStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt);

/// <summary>Exactly one of (PostingId [+ CommentId]) or SuspensionId is set.</summary>
public record AppealResponse(
    Guid Id,
    Guid? PostingId,
    Guid? CommentId,
    Guid? SuspensionId,
    string Text,
    AppealStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    string? DecisionNote);

/// <summary>EndsAt is null for a permanent suspension. CanAppeal: active and not yet appealed.</summary>
public record SuspensionResponse(
    Guid Id,
    SuspensionKind Kind,
    string? Reason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EndsAt,
    DateTimeOffset? LiftedAt,
    string? LiftNote,
    bool IsActive,
    bool CanAppeal);

// ----- Admin responses -----

public record ReasonCount(ReportReason Reason, int Count);

/// <summary>A report with everything an admin needs. CommentBody and ReportedUsername are as they were when reported.</summary>
public record AdminReportResponse(
    Guid Id,
    UserRef? Reporter,
    Guid PostingId,
    Guid? CommentId,
    string PostingName,
    UserRef? ReportedUser,
    string? ReportedUsername,
    ReportReason Reason,
    string? Details,
    string? CommentBody,
    int? VersionNumber,
    ReportStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt,
    UserRef? ResolvedBy);

/// <summary>
/// One reported item in the queue: a posting (CommentId null) or a comment.
/// CommentBody is the current text if the comment still exists, otherwise the
/// latest reported copy.
/// </summary>
public record QueueItem(
    Guid PostingId,
    Guid? CommentId,
    string PostingName,
    PostingKind PostingKind,
    PostingStatus PostingStatus,
    string? CommentBody,
    UserRef? Owner,
    int OpenReports,
    List<ReasonCount> Reasons,
    DateTimeOffset FirstReportedAt,
    DateTimeOffset LastReportedAt);

public record QueuePage(List<QueueItem> Items, int Page, int PageSize, int TotalCount);

public enum ModerationEventType
{
    Reported,
    Removed,
    Restored,
    ReportsDismissed,
    UsernameReset,
    Suspended,
    SuspensionLifted,
    AppealFiled,
    AppealApproved,
    AppealDenied,
    AppealWithdrawn
}

/// <summary>
/// One step in a moderation history. By is the reporter, appellant or admin.
/// Text is the report details, appeal text or admin note; Details holds extras
/// (the suspension kind, or "old -> new" for a username reset).
/// </summary>
public record ModerationEvent(
    DateTimeOffset At,
    ModerationEventType Type,
    UserRef? By,
    ReportReason? Reason,
    string? Text,
    string? Details,
    Guid? PostingId,
    Guid? CommentId,
    Guid? ReportId,
    Guid? AppealId,
    Guid? SuspensionId);

/// <summary>Everything about a user's standing: suspensions, reports about their postings and comments, and their history.</summary>
public record UserModerationResponse(
    UserRef User,
    bool IsAdmin,
    SuspensionResponse? ActiveSuspension,
    List<SuspensionResponse> Suspensions,
    List<AdminReportResponse> Reports,
    List<ModerationEvent> History);

/// <summary>
/// A reported (or removed) posting or comment for review: what it is now,
/// its latest content (even if removed), its whole timeline, and its owner's
/// standing (OwnerHistory's reports leave out this item's own).
/// </summary>
public record ItemModerationResponse(
    Guid PostingId,
    Guid? CommentId,
    string PostingName,
    PostingKind PostingKind,
    PostingStatus PostingStatus,
    DateTimeOffset? RemovedAt,
    string? RemovalNote,
    VersionResponse? LatestVersion,
    string? CommentBody,
    bool CommentExists,
    bool CommentRemoved,
    bool CommentDeleted,
    UserRef? Owner,
    List<ModerationEvent> Timeline,
    UserModerationResponse? OwnerHistory);

public record AdminAppealResponse(
    Guid Id,
    UserRef? User,
    Guid? PostingId,
    Guid? CommentId,
    Guid? SuspensionId,
    string Text,
    AppealStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    UserRef? DecidedBy,
    string? DecisionNote);

public record AppealPage(List<AdminAppealResponse> Items, int Page, int PageSize, int TotalCount);

/// <summary>An appeal with what it's about: the item's moderation view, or (for a suspension) the user's.</summary>
public record AppealDetailResponse(AdminAppealResponse Appeal, ItemModerationResponse? Item, UserModerationResponse? User);
