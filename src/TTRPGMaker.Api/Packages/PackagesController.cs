using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Api.Groups;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Packages;

/// <summary>
/// Packages. The list and creation here are for your personal packages (names
/// unique per user); group packages are listed and created under
/// /api/groups/{id}/packages. Get, update and delete work for both, with
/// group packages following the group's rules (see ContentAccess): only GMs
/// rename them.
/// </summary>
[ApiController]
[Route("api/packages")]
[Authorize]
public class PackagesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ContentAccess _access;

    public PackagesController(TTRPGMakerDbContext db, ContentAccess access)
    {
        _db = db;
        _access = access;
    }

    /// <summary>Turns a query of personal packages into responses with counts. Do any ordering BEFORE calling this: EF can't translate OrderBy on the constructed response.</summary>
    private static IQueryable<PackageResponse> ToResponses(IQueryable<Package> packages) =>
        packages.Select(p => new PackageResponse(
            p.Id, p.Name, p.Description, p.CreatedAt, p.UpdatedAt,
            p.AbilityDefinitions.Count, p.DefaultCharacters.Count, null, null, null));

    /// <summary>Your personal packages, by name (group packages are under /api/groups/{id}/packages).</summary>
    [HttpGet]
    public async Task<ActionResult<List<PackageResponse>>> List()
    {
        var userId = User.RequireUserId();
        return await ToResponses(_db.Packages.Where(p => p.OwnerId == userId && p.GroupId == null).OrderBy(p => p.Name)).ToListAsync();
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<PackageResponse>> Get(Guid id)
    {
        var access = await _access.Package(id, User.RequireUserId());
        return access is null ? NotFound() : await PackageQueries.Response(_db, access);
    }

    [HttpPost]
    public async Task<ActionResult<PackageResponse>> Create(CreatePackageRequest request)
    {
        var error = ValidateName(request.Name, request.Description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();

        if (await _db.Packages.AnyAsync(p => p.OwnerId == userId && p.GroupId == null && p.Name == request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        var package = new Package { OwnerId = userId, Name = request.Name, Description = request.Description };
        _db.Packages.Add(package);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(NameTaken(request.Name));
        }

        return CreatedAtAction(nameof(Get), new { id = package.Id },
            new PackageResponse(package.Id, package.Name, package.Description, package.CreatedAt, package.UpdatedAt, 0, 0, null, null, null));
    }

    /// <summary>Full replace: every field must be sent. To change only some fields, use PATCH.</summary>
    [HttpPut("{id}")]
    public async Task<ActionResult<PackageResponse>> Update(Guid id, UpdatePackageRequest request)
    {
        var error = ValidateName(request.Name, request.Description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        return await Apply(id, request.Name, request.Description);
    }

    private static readonly string[] PatchableFields = { "name", "description" };

    [HttpPatch("{id}")]
    public async Task<ActionResult<PackageResponse>> Patch(Guid id, [FromBody] JsonElement body)
    {
        var patch = PatchBody.TryParse(body, PatchableFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        var userId = User.RequireUserId();
        if (await _access.CheckPackage(id, userId, Need.Rename) is { } problem)
        {
            return problem;
        }

        var package = await _db.Packages.AsNoTracking().FirstAsync(p => p.Id == id);
        var name = package.Name;
        var description = package.Description;

        if (patch.Has("name"))
        {
            if (!patch.TryGetString("name", allowNull: false, out var newName, out var nameError))
            {
                return BadRequest(nameError);
            }

            name = newName!;
        }

        if (patch.Has("description"))
        {
            if (!patch.TryGetString("description", allowNull: true, out description, out var descriptionError))
            {
                return BadRequest(descriptionError);
            }
        }

        var error = ValidateName(name, description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        return await Apply(id, name, description);
    }

    private async Task<ActionResult<PackageResponse>> Apply(Guid id, string name, string? description)
    {
        var userId = User.RequireUserId();
        if (await _access.CheckPackage(id, userId, Need.Rename) is { } problem)
        {
            return problem;
        }

        var package = await _db.Packages.FirstOrDefaultAsync(p => p.Id == id);
        if (package is null)
        {
            return NotFound();
        }

        if (name != package.Name && await _db.Packages.AnyAsync(p => p.Id != id && p.Name == name &&
                (package.GroupId == null ? p.GroupId == null && p.OwnerId == package.OwnerId : p.GroupId == package.GroupId)))
        {
            return Conflict(NameTaken(name, package.GroupId is not null));
        }

        package.Name = name;
        package.Description = description;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound(); // deleted by another request
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(NameTaken(name, package.GroupId is not null));
        }

        return await Get(id);
    }

    /// <summary>
    /// Deletes the package, its abilities and its default characters.
    /// Characters made from it keep everything: they just lose the link to the
    /// package, and their copies of its abilities become standalone. In a
    /// group: a package owned by an active GM only that GM can delete; any
    /// other, any GM or its owner (unless the rules treat them like anyone else).
    /// </summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        if (await _access.CheckPackage(id, User.RequireUserId(), Need.DeletePackage) is { } problem)
        {
            return problem;
        }

        await _db.Packages.Where(p => p.Id == id).ExecuteDeleteAsync();
        return NoContent();
    }

    private static ConflictResponse NameTaken(string name, bool inGroup = false) =>
        new("NameConflict", inGroup ? $"This group already has a package named '{name}'." : $"You already have a package named '{name}'.");

    private string? ValidateName(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        return FieldValidation.FirstError(
            FieldValidation.CheckText<Package>(_db, nameof(Package.Name), name, "Name"),
            FieldValidation.CheckText<Package>(_db, nameof(Package.Description), description, "Description"));
    }
}
