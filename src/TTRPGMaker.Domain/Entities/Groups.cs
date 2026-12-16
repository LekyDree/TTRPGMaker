namespace TTRPGMaker.Domain;

/// <summary>
/// A private group of players run by GMs. Groups are never listed, searched
/// or reported: only members can see one. The owner is always a GM and is the
/// only one who can change who is a GM, transfer ownership, kick GMs and
/// delete the group.
///
/// When the owner deletes their account, ownership passes to the GM appointed
/// longest ago. With no other GM the group is orphaned (OwnerId null,
/// OrphanedAt set): it keeps working, but nobody can do the owner-only things.
/// An orphaned group with no members left is deleted.
/// </summary>
public class Group
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Null once the group is orphaned.</summary>
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the owner deleted their account and no GM was left to take over.</summary>
    public DateTimeOffset? OrphanedAt { get; set; }

    public ICollection<GroupMember> Members { get; set; } = new List<GroupMember>();

    public ICollection<PlayerRole> PlayerRoles { get; set; } = new List<PlayerRole>();
}

/// <summary>
/// One user's membership of a group, unique per (group, user). Kept when they
/// leave or are kicked (Status), so rejoining restores their player role.
/// </summary>
public class GroupMember
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public GroupMemberStatus Status { get; set; }

    public GroupRole Role { get; set; }

    /// <summary>
    /// The player role (also kept while they're a GM). Null only if the role
    /// was deleted in a race; read as the group's default role.
    /// </summary>
    public Guid? PlayerRoleId { get; set; }
    public PlayerRole? PlayerRole { get; set; }

    /// <summary>When they were last made a GM (null for players). Decides who inherits an owner's group.</summary>
    public DateTimeOffset? GmSince { get; set; }

    /// <summary>When they last joined.</summary>
    public DateTimeOffset JoinedAt { get; set; }

    public DateTimeOffset? LeftAt { get; set; }

    /// <summary>When they were last kicked. Invites made before this don't work for them.</summary>
    public DateTimeOffset? KickedAt { get; set; }
}

/// <summary>
/// A named kind of player that GMs create, so rules can treat groups of
/// players differently. Every group has exactly one default role ("Player"),
/// which new members get; it can be renamed but not deleted. Names are unique
/// per group.
/// </summary>
public class PlayerRole
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public required string Name { get; set; }

    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// An invite sent by a GM to a user by username. At most one pending invite
/// per (group, user). Username invites don't expire.
/// </summary>
public class GroupInvite
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    /// <summary>Null if that account was deleted.</summary>
    public Guid? InvitedById { get; set; }
    public User? InvitedBy { get; set; }

    public GroupInviteStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? RespondedAt { get; set; }
}

/// <summary>
/// A join code (an invite link is the same code in a URL). Anyone signed in
/// can use it, any number of times, until it expires 24 hours after it was
/// made or a GM revokes it (deletes the row). Someone kicked after the code
/// was made can't use it.
/// </summary>
public class GroupInviteCode
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    /// <summary>Upper-case letters and digits, unique.</summary>
    public required string Code { get; set; }

    public Guid? CreatedById { get; set; }
    public User? CreatedBy { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>
/// One Player Selection Pattern setting: a group rule (no subject) or an
/// item's visibility or use (PackageId, AbilityId or DefaultCharacterId).
/// A missing row means the kind's default. In Players mode there's a
/// <see cref="PlayerSelectionPlayer"/> row for every player who was in the
/// group when it was set or who joined since (with NewPlayersRestricted);
/// rows of people who left are kept, so they come back the same.
/// </summary>
public class PlayerSelection
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }
    public Group Group { get; set; } = null!;

    public SelectionKind Kind { get; set; }

    public Guid? PackageId { get; set; }
    public Package? Package { get; set; }

    public Guid? AbilityId { get; set; }
    public AbilityDefinition? Ability { get; set; }

    public Guid? DefaultCharacterId { get; set; }
    public DefaultCharacter? DefaultCharacter { get; set; }

    public SelectionMode Mode { get; set; }

    /// <summary>Players mode: whether people who join from now on are restricted.</summary>
    public bool NewPlayersRestricted { get; set; }

    public ICollection<PlayerSelectionRole> Roles { get; set; } = new List<PlayerSelectionRole>();

    public ICollection<PlayerSelectionPlayer> Players { get; set; } = new List<PlayerSelectionPlayer>();
}

/// <summary>A player role a PlayerRoles-mode selection restricts.</summary>
public class PlayerSelectionRole
{
    public Guid SelectionId { get; set; }
    public PlayerSelection Selection { get; set; } = null!;

    public Guid PlayerRoleId { get; set; }
    public PlayerRole PlayerRole { get; set; } = null!;
}

/// <summary>One player's yes/no in a Players-mode selection.</summary>
public class PlayerSelectionPlayer
{
    public Guid SelectionId { get; set; }
    public PlayerSelection Selection { get; set; } = null!;

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public bool Restricted { get; set; }
}
