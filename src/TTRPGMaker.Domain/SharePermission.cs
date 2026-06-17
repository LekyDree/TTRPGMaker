namespace TTRPGMaker.Domain;

/// <summary>
/// The level of access a user has been granted to someone else's character
/// via a <see cref="CharacterShare"/>.
/// </summary>
public enum SharePermission
{
    View,
    Edit
}
