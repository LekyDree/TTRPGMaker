namespace TTRPGMaker.Api.Common;

/// <summary>
/// A 409 body the frontend can act on: Code says which situation it is
/// ("NameConflict", "UsedInDefaultCharacters", "AbilityInUse", "UsedInFormulas"),
/// Message is human-readable. Usages lists default-character usages for
/// UsedInDefaultCharacters; FormulaUsages lists affected formulas for UsedInFormulas.
/// ConflictingPackageId is the package whose name is taken on package downloads;
/// PostingId is the package posting a character download needs.
/// </summary>
public record ConflictResponse(
    string Code,
    string Message,
    Guid? ConflictingAbilityId = null,
    List<DefaultCharacterUsage>? Usages = null,
    List<FormulaUsage>? FormulaUsages = null,
    Guid? ConflictingPackageId = null,
    Guid? PostingId = null);

/// <summary>
/// One formula that references a name being changed. AbilityId/AttributeId
/// identify the attribute holding the formula (definitions or instances,
/// depending on what is being renamed).
/// </summary>
public record FormulaUsage(
    Guid AbilityId,
    string AbilityName,
    Guid AttributeId,
    string AttributeName,
    string Formula);

/// <summary>One place an ability is used as a default-character entry.</summary>
public record DefaultCharacterUsage(
    Guid DefaultCharacterId,
    string DefaultCharacterName,
    Guid PackageId,
    Guid AbilityId,
    string AbilityName);
