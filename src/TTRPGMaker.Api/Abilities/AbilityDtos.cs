using System.Text.Json.Serialization;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

// ----- Abilities -----

public record CreateAbilityRequest(string Name, string? Description, Guid? PackageId = null);

/// <summary>
/// PUT replaces the whole resource, so every field must be present in the
/// body (null is fine for nullable ones). A missing field is a 400 rather
/// than silently resetting that field. Use PATCH to change only some fields.
/// </summary>
public record UpdateAbilityRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description);

public record AbilityResponse(
    Guid Id,
    string Name,
    string? Description,
    Guid? PackageId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    List<string> Tags)
{
    public static AbilityResponse From(AbilityDefinition ability) => new(
        ability.Id,
        ability.Name,
        ability.Description,
        ability.PackageId,
        ability.CreatedAt,
        ability.UpdatedAt,
        ability.Tags.Select(t => t.Tag.Name).OrderBy(n => n).ToList());
}

/// <summary>
/// Query parameters for GET /api/abilities. Kept as an explicit class
/// (rather than separate method parameters) so it's easy to add more
/// filters later without changing the endpoint's signature shape.
/// </summary>
public class AbilityListQuery
{
    /// <summary>Matches against ability Name or Description; Name matches are returned first.</summary>
    public string? Search { get; set; }

    /// <summary>If provided, only abilities in one of these packages are returned.</summary>
    public List<Guid>? PackageIds { get; set; }

    /// <summary>If true, only abilities NOT in any package are returned. Mutually exclusive with PackageIds in practice, but both can be combined (PackageIds OR unassigned) if ever useful later.</summary>
    public bool UnassignedOnly { get; set; }

    /// <summary>If provided, only abilities with ALL of these tag names are returned.</summary>
    public List<string>? Tags { get; set; }
}

// ----- Moving and copying between the library and packages -----

/// <summary>
/// What to do with default-character entries that point at a replaced ability
/// when a move replaces it. (Entries of the moved ability itself are always
/// removed when it leaves its package.)
/// </summary>
public enum DefaultCharacterChoice
{
    /// <summary>Remove the entries.</summary>
    Remove,

    /// <summary>Point the entries at the ability that was moved in, keeping their place.</summary>
    ReplaceWithMoved,
}

/// <summary>
/// PackageId null means "move to the personal library". If the target package
/// already has an ability with the same name the API answers 409 NameConflict;
/// send again with ReplaceExisting = true to delete that ability and take its place.
/// If default characters are affected the API answers 409 UsedInDefaultCharacters
/// until DefaultCharacters says what to do.
/// </summary>
public record MoveAbilityRequest(
    [property: JsonRequired] Guid? PackageId,
    bool ReplaceExisting = false,
    DefaultCharacterChoice? DefaultCharacters = null);

/// <summary>
/// PackageId null means "copy into the personal library". Copying into the
/// ability's own package or library adds "Copy" to the name. Copying into a
/// different package keeps the name; if that package already has the name the
/// API answers 409 NameConflict, exactly like a move (send ReplaceExisting to
/// replace it, and DefaultCharacters if it's used in default characters).
/// </summary>
public record CopyAbilityRequest(
    [property: JsonRequired] Guid? PackageId,
    bool ReplaceExisting = false,
    DefaultCharacterChoice? DefaultCharacters = null);

// ----- Attributes -----

/// <summary>
/// New attributes are always appended to the end of the ability's list -
/// there's no displayOrder to send. Use the reorder endpoint to move them.
/// </summary>
public record CreateAttributeRequest(
    string Name,
    string? Description,
    [property: JsonRequired] AttributeType Type,
    string? DefaultValue,
    string? Formula,
    bool IsDisplayedInCard);

/// <summary>PUT replaces the whole attribute: every field must be present (null is fine for defaultValue and formula).</summary>
public record UpdateAttributeRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description,
    [property: JsonRequired] AttributeType Type,
    [property: JsonRequired] string? DefaultValue,
    [property: JsonRequired] string? Formula,
    [property: JsonRequired] bool IsDisplayedInCard);

public record AttributeResponse(
    Guid Id,
    Guid AbilityId,
    string Name,
    string? Description,
    AttributeType Type,
    string? DefaultValue,
    string? Formula,
    bool IsDisplayedInCard,
    int DisplayOrder,
    List<EnumOptionResponse> EnumOptions)
{
    public static AttributeResponse From(AttributeDefinition attribute) => new(
        attribute.Id,
        attribute.AbilityId,
        attribute.Name,
        attribute.Description,
        attribute.Type,
        attribute.DefaultValue,
        attribute.Formula,
        attribute.IsDisplayedInCard,
        attribute.DisplayOrder,
        attribute.EnumOptions.OrderBy(o => o.DisplayOrder).ThenBy(o => o.Id).Select(EnumOptionResponse.From).ToList());
}

// ----- Enum options -----

/// <summary>New options are appended to the end of the attribute's list. Use the reorder endpoint to move them.</summary>
public record CreateEnumOptionRequest(string Value);

public record UpdateEnumOptionRequest(string Value);

public record EnumOptionResponse(Guid Id, Guid AttributeId, string Value, int DisplayOrder)
{
    public static EnumOptionResponse From(EnumOption option) => new(
        option.Id, option.AttributeId, option.Value, option.DisplayOrder);
}

// ----- Ordering -----

/// <summary>
/// The complete list of item ids in the desired order. Used by the reorder
/// endpoints for attributes and enum options.
/// </summary>
public record ReorderRequest([property: JsonRequired] List<Guid> Ids);

// ----- Tags -----

public record CreateTagRequest(string Name);

public record TagResponse(Guid Id, string Name)
{
    public static TagResponse From(Tag tag) => new(tag.Id, tag.Name);
}
