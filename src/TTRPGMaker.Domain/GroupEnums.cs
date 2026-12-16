namespace TTRPGMaker.Domain;

/// <summary>
/// A member's role in a group. The owner is always a GM. Every player also
/// has a <see cref="PlayerRole"/> (GMs keep theirs for if they're made a
/// player again).
/// </summary>
public enum GroupRole
{
    Player,
    Gm
}

/// <summary>
/// Membership rows are kept when people leave or are kicked, so rejoining
/// picks up where they left off (their player role, and later their
/// characters and packages).
/// </summary>
public enum GroupMemberStatus
{
    Active,
    Left,
    Kicked
}

/// <summary>An invite sent to a user by username.</summary>
public enum GroupInviteStatus
{
    Pending,
    Accepted,
    Declined,

    /// <summary>A GM took it back, or the user joined another way.</summary>
    Canceled
}
