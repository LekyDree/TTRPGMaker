using System.Text.Json.Serialization;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Packages;

public record CreatePackageRequest(string Name, string? Description);

/// <summary>PUT replaces the whole resource: every field must be present (null is fine for Description).</summary>
public record UpdatePackageRequest(
    [property: JsonRequired] string Name,
    [property: JsonRequired] string? Description);

public record PackageResponse(
    Guid Id,
    string Name,
    string? Description,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int AbilityCount,
    int DefaultCharacterCount)
{
    public static PackageResponse From(Package package, int abilityCount, int defaultCharacterCount) => new(
        package.Id, package.Name, package.Description, package.CreatedAt, package.UpdatedAt,
        abilityCount, defaultCharacterCount);
}
