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

/// <summary>
/// What a <see cref="PlayerSelection"/> controls. "Restricted" players are
/// the ones it holds back: for the visibility kinds they can't see the item,
/// for the others they aren't allowed to do it. GMs are never restricted.
/// </summary>
public enum SelectionKind
{
    // Group rules (one per group). Default in brackets.

    /// <summary>Who can't add packages to the group. [all players]</summary>
    AddPackages,

    /// <summary>Who can't add abilities and default characters to packages. [all players]</summary>
    AddPackageContent,

    /// <summary>Who can't modify abilities and default characters in packages (except ones they added). [all players]</summary>
    ModifyPackageContent,

    /// <summary>Who can't delete abilities and default characters from packages (except ones they added). [all players]</summary>
    DeletePackageContent,

    /// <summary>
    /// Who can't do whatever they like with packages they own (and see
    /// everything in them). Restricted owners are treated like anyone else. [nobody]
    /// </summary>
    ModifyOwnPackages,

    // Item settings (one per item). Default: nobody restricted.

    /// <summary>Who the package is hidden from.</summary>
    PackageVisibility,

    /// <summary>Who can't use the package (make characters from it or add its abilities).</summary>
    PackageUse,

    /// <summary>Who the ability is hidden from.</summary>
    AbilityVisibility,

    /// <summary>Who the default character is hidden from.</summary>
    DefaultCharacterVisibility
}

/// <summary>Which players a <see cref="PlayerSelection"/> restricts.</summary>
public enum SelectionMode
{
    /// <summary>No one.</summary>
    Nobody,

    /// <summary>Every player.</summary>
    AllPlayers,

    /// <summary>Players with one of the chosen player roles.</summary>
    PlayerRoles,

    /// <summary>
    /// Chosen individual players: a yes/no is stored for each player, and new
    /// players get NewPlayersRestricted when they join.
    /// </summary>
    Players
}
