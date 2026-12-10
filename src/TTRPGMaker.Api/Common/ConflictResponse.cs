namespace TTRPGMaker.Api.Common;

/// <summary>
/// A 409 body the frontend can act on: Code says which situation it is
/// ("NameConflict", "UsedInDefaultCharacters", "AbilityInUse"), Message is
/// human-readable.
/// </summary>
public record ConflictResponse(
    string Code,
    string Message,
    Guid? ConflictingAbilityId = null,
    List<DefaultCharacterUsage>? Usages = null);

/// <summary>One place an ability is used as a default-character entry.</summary>
public record DefaultCharacterUsage(
    Guid DefaultCharacterId,
    string DefaultCharacterName,
    Guid PackageId,
    Guid AbilityId,
    string AbilityName);
