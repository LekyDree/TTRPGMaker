using System.Text.Json.Serialization;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Characters;

// ----- Characters -----

/// <summary>
/// DefaultCharacterId set: the character is created from that template (and
/// belongs to its package), with copies of the template's categories and
/// abilities. Left out: an empty, standalone character with no package.
/// </summary>
public record CreateCharacterRequest(string Name, Guid? DefaultCharacterId = null);

/// <summary>A character's only editable field is its name, so PUT covers every change (there's no PATCH).</summary>
public record UpdateCharacterRequest([property: JsonRequired] string Name);

/// <summary>A character as it appears in the list, without its sheet.</summary>
public record CharacterSummary(
    Guid Id,
    string Name,
    Guid? PackageId,
    Guid? DefaultCharacterId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int CategoryCount,
    int AbilityCount);

/// <summary>
/// The whole sheet: categories in order (each with its abilities in order),
/// then the abilities that aren't in any category, in order.
/// </summary>
public record CharacterResponse(
    Guid Id,
    string Name,
    Guid? PackageId,
    Guid? DefaultCharacterId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    List<CharacterCategoryResponse> Categories,
    List<AbilityInstanceResponse> UncategorizedAbilities);

// ----- Categories -----

public record CreateCharacterCategoryRequest(string Name);

/// <summary>A category only has a name, so PUT covers every change (there's no PATCH).</summary>
public record UpdateCharacterCategoryRequest([property: JsonRequired] string Name);

public record CharacterCategoryResponse(
    Guid Id,
    string Name,
    int DisplayOrder,
    List<AbilityInstanceResponse> Abilities);

// ----- Ability instances -----

/// <summary>What to do when an added ability's name is already on the character.</summary>
public enum NameConflictChoice
{
    /// <summary>Delete the character's existing ability with that name; the new one takes its place (category and position).</summary>
    Replace,

    /// <summary>Keep both: the new one is renamed "Name (2)", "Name (3)"...</summary>
    KeepBoth,
}

/// <summary>
/// SourceAbilityId set: copies that ability definition (any ability you own)
/// onto the character; Name and Description must be left out. SourceAbilityId
/// left out: creates a custom ability with no source; Name is required.
/// CategoryId null (or left out) means uncategorized. The ability goes at the
/// end of its group. If the name is already on the character the API answers
/// 409 NameConflict until OnNameConflict says what to do.
/// </summary>
public record AddAbilityInstanceRequest(
    Guid? SourceAbilityId = null,
    string? Name = null,
    string? Description = null,
    Guid? CategoryId = null,
    NameConflictChoice? OnNameConflict = null);

/// <summary>PUT replaces the ability's own fields: every field must be present (null is fine for Description).</summary>
public record UpdateAbilityInstanceRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description);

/// <summary>Moves an ability to another category of the same character (null = uncategorized). It goes at the end.</summary>
public record MoveAbilityInstanceRequest([property: JsonRequired] Guid? CategoryId);

/// <summary>
/// Sets the order of one group: the abilities in CategoryId, or the
/// uncategorized ones when CategoryId is null. Ids must list every ability in
/// that group exactly once.
/// </summary>
public record ReorderAbilityInstancesRequest(
    [property: JsonRequired] Guid? CategoryId,
    [property: JsonRequired] List<Guid> Ids);

public record AbilityInstanceResponse(
    Guid Id,
    Guid CharacterId,
    Guid? CategoryId,
    Guid? SourceId,
    string Name,
    string? Description,
    int DisplayOrder,
    DateTimeOffset CreatedAt,
    List<AttributeInstanceResponse> Attributes)
{
    public static AbilityInstanceResponse From(AbilityInstance ability) => new(
        ability.Id,
        ability.CharacterId,
        ability.CategoryId,
        ability.SourceId,
        ability.Name,
        ability.Description,
        ability.DisplayOrder,
        ability.CreatedAt,
        ability.Attributes.OrderBy(a => a.DisplayOrder).ThenBy(a => a.Id).Select(AttributeInstanceResponse.From).ToList());
}

// ----- Attribute instances -----

/// <summary>
/// New attributes are appended to the end of the ability's list. There's no
/// value to send: a plain attribute starts at its type's blank value ("0",
/// "false", empty, or the first enum option once it has options), and a
/// formula attribute's value is computed by the resolution service.
/// </summary>
public record CreateAttributeInstanceRequest(
    string Name,
    string? Description,
    [property: JsonRequired] AttributeType Type,
    string? Formula,
    bool IsDisplayedInCard);

/// <summary>PUT replaces the whole attribute: every field must be present (null is fine for Description and Formula).</summary>
public record UpdateAttributeInstanceRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description,
    [property: JsonRequired] AttributeType Type,
    [property: JsonRequired] string? Formula,
    [property: JsonRequired] bool IsDisplayedInCard);

public record AttributeInstanceResponse(
    Guid Id,
    Guid AbilityInstanceId,
    string Name,
    string? Description,
    AttributeType Type,
    string? Value,
    string? Formula,
    string? FormulaError,
    bool IsDisplayedInCard,
    int DisplayOrder,
    List<EnumInstanceOptionResponse> EnumOptions)
{
    public static AttributeInstanceResponse From(AttributeInstance attribute) => new(
        attribute.Id,
        attribute.AbilityInstanceId,
        attribute.Name,
        attribute.Description,
        attribute.Type,
        attribute.Value,
        attribute.Formula,
        attribute.FormulaError,
        attribute.IsDisplayedInCard,
        attribute.DisplayOrder,
        attribute.EnumOptions.OrderBy(o => o.DisplayOrder).ThenBy(o => o.Id).Select(EnumInstanceOptionResponse.From).ToList());
}

/// <summary>
/// Sets a plain attribute's value. Checked like a default value: a Number must
/// be a plain number (normalized, blank becomes "0"), a Boolean true or false
/// (blank becomes "false"), an Enum one of its options. Refused for formula
/// attributes, whose value comes from the formula.
/// </summary>
public record SetAttributeValueRequest([property: JsonRequired] string? Value);

/// <summary>An attribute whose value or formula error changed, as returned by PUT .../value.</summary>
public record AttributeValueChange(Guid Id, Guid AbilityInstanceId, string? Value, string? FormulaError);

// ----- Enum instance options -----

/// <summary>New options are appended to the end of the attribute's list. Use the reorder endpoint to move them.</summary>
public record CreateEnumInstanceOptionRequest(string Value);

public record UpdateEnumInstanceOptionRequest(string Value);

public record EnumInstanceOptionResponse(Guid Id, Guid AttributeInstanceId, string Value, int DisplayOrder)
{
    public static EnumInstanceOptionResponse From(EnumInstanceOption option) => new(
        option.Id, option.AttributeInstanceId, option.Value, option.DisplayOrder);
}
