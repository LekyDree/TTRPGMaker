using System.Text.Json.Serialization;
using TTRPGMaker.Api.Community;

namespace TTRPGMaker.Api.Packages;

public record CreatePackageRequest(string Name, string? Description);

/// <summary>PUT replaces the whole resource: every field must be present (null is fine for Description).</summary>
public record UpdatePackageRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description);

/// <summary>
/// A package. GroupId is set for a group package; then Owner is who added it
/// (null if their account is gone and the group had no owner to take it),
/// the counts only include what you can see, and Access says what you may do.
/// </summary>
public record PackageResponse(
    Guid Id,
    string Name,
    string? Description,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int AbilityCount,
    int DefaultCharacterCount,
    Guid? GroupId,
    UserRef? Owner,
    PackageAccessResponse? Access);

/// <summary>
/// What you may do with a group package. CanModifyAll / CanDeleteAll are for
/// everything in it; abilities and default characters you added (AddedById)
/// you can always change and delete. SeesHidden: you see hidden content.
/// </summary>
public record PackageAccessResponse(
    bool CanAddContent,
    bool CanModifyAll,
    bool CanDeleteAll,
    bool CanRename,
    bool CanDeletePackage,
    bool CanManageSettings,
    bool CanUse,
    bool SeesHidden);
