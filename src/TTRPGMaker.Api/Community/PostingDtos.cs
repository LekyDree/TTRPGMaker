using System.Text.Json;
using System.Text.Json.Serialization;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Community;

// ----- Requests -----

/// <summary>A character posting's pointer at the package posting it was built with.</summary>
public record RequiredPackageRequest(
    [property: JsonRequired] Guid PostingId,
    [property: JsonRequired] PackageRequirement Requirement);

/// <summary>
/// Saves a draft posting of one of your items (or, with ?publish=true, saves
/// and publishes it in one step).
/// </summary>
public record CreatePostingRequest(
    [property: JsonRequired] PostingKind Kind,
    [property: JsonRequired] Guid SourceId,
    string? Description = null,
    string? ReleaseNotes = null,
    List<string>? Collaborators = null,
    RequiredPackageRequest? RequiredPackage = null);

/// <summary>A draft of a new version, snapshotted from an item of the posting's kind (?publish=true to publish it at once).</summary>
public record CreateVersionRequest(
    [property: JsonRequired] Guid SourceId,
    string? ReleaseNotes = null,
    List<string>? Collaborators = null,
    RequiredPackageRequest? RequiredPackage = null);

public record InviteCollaboratorRequest(string? Username);

/// <summary>
/// PUT .../draft: replaces the draft's content with a fresh snapshot of the
/// source, and its release notes and required package. Collaborators are
/// managed with the collaborator endpoints.
/// </summary>
public record UpdateDraftRequest(
    [property: JsonRequired] Guid SourceId,
    [property: JsonRequired] string? ReleaseNotes,
    [property: JsonRequired] RequiredPackageRequest? RequiredPackage);

/// <summary>Version defaults to the latest. PackageId is for abilities only: the package to download into (null = your library).</summary>
public record DownloadRequest(int? Version = null, Guid? PackageId = null);

// ----- Query choices -----

public enum PostingSort
{
    Likes,
    Downloads,
    Published,
    Alphabetical,
    Trending
}

public enum SortDirection
{
    Asc,
    Desc
}

/// <summary>What to do when a downloaded item's name is taken: replace yours, or download it under ?name=.</summary>
public enum DownloadNameConflictChoice
{
    Replace,
    Rename
}

/// <summary>For a character with a package requirement: download the package alongside it, or (Warn only) go without.</summary>
public enum RequiredPackageChoice
{
    Download,
    Skip
}

// ----- Responses -----

public record UserRef(Guid Id, string Username);

public record RequiredPackageResponse(Guid PostingId, string Name, PostingStatus Status, PackageRequirement Requirement);

/// <summary>
/// A version. SourceId, FormulaErrors and ExternalReferences are only set on
/// the pending draft: the item it was taken from and what its formula checks
/// found (errors block publishing; outside references need acknowledging).
/// </summary>
public record VersionSummary(
    Guid Id,
    int VersionNumber,
    string Name,
    string? ReleaseNotes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    RequiredPackageResponse? RequiredPackage,
    Guid? SourceId,
    List<FormulaProblem>? FormulaErrors,
    List<ExternalReference>? ExternalReferences);

/// <summary>One version with its snapshot. Content is null once the posting is deleted. Draft-only fields as in <see cref="VersionSummary"/>.</summary>
public record VersionResponse(
    Guid Id,
    int VersionNumber,
    string Name,
    string? ReleaseNotes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    RequiredPackageResponse? RequiredPackage,
    Guid? SourceId,
    List<FormulaProblem>? FormulaErrors,
    List<ExternalReference>? ExternalReferences,
    JsonElement? Content);

public record CollaboratorResponse(Guid UserId, string Username, CollaboratorStatus Status, DateTimeOffset InvitedAt, DateTimeOffset? RespondedAt);

/// <summary>One posting in a list. LikedByMe is null when not signed in.</summary>
public record PostingSummary(
    Guid Id,
    PostingKind Kind,
    PostingStatus Status,
    string Name,
    string? Description,
    UserRef? Publisher,
    int LikeCount,
    int DownloadCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? LastVersionAt,
    int? LatestVersion,
    List<string> Tags,
    bool? LikedByMe);

public record PostingPage(List<PostingSummary> Items, int Page, int PageSize, int TotalCount);

/// <summary>
/// A whole posting. PendingVersion and non-accepted collaborators are only
/// shown to its publisher and collaborators.
/// </summary>
public record PostingResponse(
    Guid Id,
    PostingKind Kind,
    PostingStatus Status,
    string Name,
    string? Description,
    UserRef? Publisher,
    int LikeCount,
    int DownloadCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? LastVersionAt,
    DateTimeOffset? DeletedAt,
    VersionSummary? LatestVersion,
    VersionSummary? PendingVersion,
    List<string> Tags,
    List<CollaboratorResponse> Collaborators,
    bool? LikedByMe,
    bool? DownloadedByMe);

public record LikeResponse(bool Liked, int LikeCount);

public record CreditEntry(CreditRole Role, Guid PostingId, string PostingName, PostingStatus PostingStatus);

public record CreditedUser(Guid UserId, string Username, List<CreditEntry> Credits);

/// <summary>Everyone involved. Deleted accounts are only counted.</summary>
public record CreditsResponse(List<CreditedUser> Users, int DeletedUserCount);

public record PostingRef(Guid Id, PostingKind Kind, string Name, PostingStatus Status, UserRef? Publisher);

public record LineageResponse(List<PostingRef> Parents, List<PostingRef> Children);

public record DownloadResponse(PostingKind Kind, Guid Id, string Name, int Version, Guid? PackageId);

public record ProfileResponse(Guid Id, string Username, DateTimeOffset CreatedAt, int AbilityPostings, int PackagePostings, int CharacterPostings);

public record CollaborationInvite(Guid PostingId, PostingKind Kind, string Name, UserRef? Publisher, CollaboratorStatus Status, DateTimeOffset InvitedAt);

public record NotificationResponse(
    Guid Id,
    NotificationType Type,
    Guid? PostingId,
    string? PostingName,
    UserRef? Actor,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ReadAt);

/// <summary>A 400/409 body for publishing problems: formula errors (400), outside references (409 ExternalReferences) or pending collaborators (409 CollaboratorsPending).</summary>
public record PublishProblemResponse(
    string Code,
    string Message,
    List<FormulaProblem>? FormulaErrors = null,
    List<ExternalReference>? ExternalReferences = null,
    List<CollaboratorResponse>? Collaborators = null);
