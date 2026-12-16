using System.Text.Json.Serialization;

namespace TTRPGMaker.Api.DefaultCharacters;

// ----- Default characters -----

public record CreateDefaultCharacterRequest(string Name, string? Description);

/// <summary>PUT replaces the whole resource: every field must be present (null is fine for Description).</summary>
public record UpdateDefaultCharacterRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description);

/// <summary>A template as it appears in its package's list, without its contents.</summary>
public record DefaultCharacterSummary(
    Guid Id,
    Guid PackageId,
    string Name,
    string? Description,
    int DisplayOrder,
    int CategoryCount,
    int AbilityCount,
    Guid? AddedById);

/// <summary>
/// A whole template: its categories in order (each with its abilities in
/// order), then the abilities that aren't in any category, in order.
/// </summary>
public record DefaultCharacterResponse(
    Guid Id,
    Guid PackageId,
    string Name,
    string? Description,
    int DisplayOrder,
    Guid? AddedById,
    List<DefaultCharacterCategoryResponse> Categories,
    List<DefaultCharacterAbilityResponse> UncategorizedAbilities);

// ----- Categories -----

public record CreateDefaultCharacterCategoryRequest(string Name);

/// <summary>A category only has a name, so PUT covers every change (there's no PATCH).</summary>
public record UpdateDefaultCharacterCategoryRequest([property: JsonRequired] string Name);

public record DefaultCharacterCategoryResponse(
    Guid Id,
    string Name,
    int DisplayOrder,
    List<DefaultCharacterAbilityResponse> Abilities);

// ----- Ability entries -----

/// <summary>One starting ability in a template. Id is the entry's id; AbilityId is the ability definition's.</summary>
public record DefaultCharacterAbilityResponse(
    Guid Id,
    Guid AbilityId,
    string AbilityName,
    Guid? CategoryId,
    int DisplayOrder);

/// <summary>
/// Adds an ability from the template's package. CategoryId null (or left out)
/// puts it with the uncategorized abilities. It goes at the end of its group.
/// </summary>
public record AddDefaultCharacterAbilityRequest(
    [property: JsonRequired] Guid AbilityId,
    Guid? CategoryId = null);

/// <summary>Moves an entry to another category of the same template (null = uncategorized). It goes at the end.</summary>
public record MoveDefaultCharacterAbilityRequest([property: JsonRequired] Guid? CategoryId);

/// <summary>
/// Sets the order of one group of entries: the abilities in CategoryId, or the
/// uncategorized ones when CategoryId is null. Ids must list every entry in
/// that group exactly once.
/// </summary>
public record ReorderDefaultCharacterAbilitiesRequest(
    [property: JsonRequired] Guid? CategoryId,
    [property: JsonRequired] List<Guid> Ids);
