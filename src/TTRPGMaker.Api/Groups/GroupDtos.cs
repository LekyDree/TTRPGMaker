using System.Text.Json.Serialization;
using TTRPGMaker.Api.Community;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Groups;

public record CreateGroupRequest(string Name, string? Description);

/// <summary>PUT replaces the whole resource: every field must be present (null is fine for Description).</summary>
public record UpdateGroupRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description);

public record TransferOwnershipRequest([property: JsonRequired] Guid UserId);

public record ChangeRoleRequest([property: JsonRequired] GroupRole Role);

public record ChangePlayerRoleRequest([property: JsonRequired] Guid PlayerRoleId);

public record PlayerRoleRequest([property: JsonRequired] string Name);

public record InviteUserRequest(string? Username);

public record PlayerRoleRef(Guid Id, string Name);

/// <summary>Your own place in the group. PlayerRole is null while you're a GM.</summary>
public record MyMembership(
    GroupRole Role,
    PlayerRoleRef? PlayerRole,
    bool IsOwner,
    DateTimeOffset JoinedAt);

/// <summary>
/// A group you're in. Owner is null when the group is orphaned (the owner
/// deleted their account with no GM to take over): show the warning then.
/// </summary>
public record GroupResponse(
    Guid Id,
    string Name,
    string? Description,
    UserRef? Owner,
    bool IsOrphaned,
    DateTimeOffset? OrphanedAt,
    DateTimeOffset CreatedAt,
    int MemberCount,
    MyMembership Me);

/// <summary>What an invitee sees before joining.</summary>
public record GroupPreview(
    Guid Id,
    string Name,
    string? Description,
    int MemberCount,
    bool IsOrphaned);

/// <summary>A member. PlayerRole is null for GMs.</summary>
public record GroupMemberResponse(
    UserRef User,
    GroupRole Role,
    PlayerRoleRef? PlayerRole,
    bool IsOwner,
    DateTimeOffset JoinedAt,
    DateTimeOffset? GmSince);

/// <summary>PlayerCount counts active members who are players with this role.</summary>
public record PlayerRoleResponse(
    Guid Id,
    string Name,
    bool IsDefault,
    int PlayerCount,
    DateTimeOffset CreatedAt);

public record GroupInviteResponse(
    Guid Id,
    GroupPreview Group,
    UserRef User,
    UserRef? InvitedBy,
    GroupInviteStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RespondedAt);

public record InviteCodeResponse(
    Guid Id,
    string Code,
    UserRef? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

/// <summary>What opening a link or entering a code shows, before accepting or declining.</summary>
public record InviteCodePreview(
    string Code,
    GroupPreview Group,
    DateTimeOffset ExpiresAt,
    bool AlreadyMember);
