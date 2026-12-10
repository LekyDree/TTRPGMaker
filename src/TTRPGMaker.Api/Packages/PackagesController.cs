using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Packages;

/// <summary>The current user's own packages. Package names are unique per user.</summary>
[ApiController]
[Route("api/packages")]
[Authorize]
public class PackagesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public PackagesController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    /// <summary>Turns a query of packages into responses with counts. Do any ordering BEFORE calling this: EF can't translate OrderBy on the constructed response.</summary>
    private static IQueryable<PackageResponse> ToResponses(IQueryable<Package> packages) =>
        packages.Select(p => new PackageResponse(
            p.Id, p.Name, p.Description, p.CreatedAt, p.UpdatedAt,
            p.AbilityDefinitions.Count, p.DefaultCharacters.Count));

    [HttpGet]
    public async Task<ActionResult<List<PackageResponse>>> List()
    {
        var userId = User.RequireUserId();
        return await ToResponses(_db.Packages.Where(p => p.OwnerId == userId).OrderBy(p => p.Name)).ToListAsync();
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<PackageResponse>> Get(Guid id)
    {
        var userId = User.RequireUserId();
        var package = await ToResponses(_db.Packages.Where(p => p.OwnerId == userId && p.Id == id)).FirstOrDefaultAsync();
        return package is null ? NotFound() : package;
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

        if (await _db.Packages.AnyAsync(p => p.OwnerId == userId && p.Name == request.Name))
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

        return CreatedAtAction(nameof(Get), new { id = package.Id }, PackageResponse.From(package, 0, 0));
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
        var package = await _db.Packages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.OwnerId == userId);
        if (package is null)
        {
            return NotFound();
        }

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

        var package = await _db.Packages.FirstOrDefaultAsync(p => p.Id == id && p.OwnerId == userId);
        if (package is null)
        {
            return NotFound();
        }

        if (name != package.Name &&
            await _db.Packages.AnyAsync(p => p.OwnerId == userId && p.Name == name && p.Id != id))
        {
            return Conflict(NameTaken(name));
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
            return Conflict(NameTaken(name));
        }

        var result = await ToResponses(_db.Packages.Where(p => p.OwnerId == userId && p.Id == id)).FirstOrDefaultAsync();
        return result is null ? NotFound() : result;
    }

    /// <summary>
    /// Deletes the package, its abilities and its default characters. Refused
    /// while a character was made from the package, or while any character
    /// holds a copy of one of its abilities.
    /// </summary>
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = User.RequireUserId();

        var package = await _db.Packages.FirstOrDefaultAsync(p => p.Id == id && p.OwnerId == userId);
        if (package is null)
        {
            return NotFound();
        }

        if (await _db.Characters.AnyAsync(c => c.PackageId == id))
        {
            return Conflict(new ConflictResponse("PackageInUse",
                "This package can't be deleted while characters use it. Delete those characters first."));
        }

        var abilityInUse = await _db.AbilityInstances.AnyAsync(i =>
            _db.AbilityDefinitions.Any(a => a.Id == i.SourceId && a.PackageId == id));
        if (abilityInUse)
        {
            return Conflict(new ConflictResponse("AbilityInUse",
                "An ability in this package is used by a character. Remove it from that character first."));
        }

        _db.Packages.Remove(package);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Already deleted - the goal is met.
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("PackageInUse",
                "This package is now in use by a character, so it can't be deleted."));
        }

        return NoContent();
    }

    private static ConflictResponse NameTaken(string name) =>
        new("NameConflict", $"You already have a package named '{name}'.");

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
