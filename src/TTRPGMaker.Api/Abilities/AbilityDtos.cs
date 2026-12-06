using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

// ----- Abilities -----

public record CreateAbilityRequest(string Name, string? Description);

public record UpdateAbilityRequest(string Name, string? Description);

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

// ----- Attributes -----

public record CreateAttributeRequest(
    string Name,
    AttributeType Type,
    string? DefaultValue,
    string? Formula,
    bool IsDisplayedInCard,
    int DisplayOrder);

public record UpdateAttributeRequest(
    string Name,
    AttributeType Type,
    string? DefaultValue,
    string? Formula,
    bool IsDisplayedInCard,
    int DisplayOrder);

public record AttributeResponse(
    Guid Id,
    Guid AbilityId,
    string Name,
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
        attribute.Type,
        attribute.DefaultValue,
        attribute.Formula,
        attribute.IsDisplayedInCard,
        attribute.DisplayOrder,
        attribute.EnumOptions.OrderBy(o => o.DisplayOrder).Select(EnumOptionResponse.From).ToList());
}

// ----- Enum options -----

public record CreateEnumOptionRequest(string Value, int DisplayOrder);

public record UpdateEnumOptionRequest(string Value, int DisplayOrder);

public record EnumOptionResponse(Guid Id, Guid AttributeId, string Value, int DisplayOrder)
{
    public static EnumOptionResponse From(EnumOption option) => new(
        option.Id, option.AttributeId, option.Value, option.DisplayOrder);
}

// ----- Tags -----

public record CreateTagRequest(string Name);

public record TagResponse(Guid Id, string Name)
{
    public static TagResponse From(Tag tag) => new(tag.Id, tag.Name);
}
