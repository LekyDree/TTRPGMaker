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

namespace TTRPGMaker.Api.DefaultCharacters;

/// <summary>
/// The starting-character templates of a package. Listing, creating and
/// reordering happen under the package (/api/packages/{packageId}/default-characters);
/// a single template is addressed directly (/api/default-characters/{id}).
/// Names are unique within a package (case-sensitive). Ordering is
/// server-managed, like attributes.
/// </summary>
[ApiController]
[Authorize]
public class DefaultCharactersController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ContentAccess _access;

    public DefaultCharactersController(TTRPGMakerDbContext db, ContentAccess access)
    {
        _db = db;
        _access = access;
    }

    [HttpGet("api/packages/{packageId:guid}/default-characters")]
    public async Task<ActionResult<List<DefaultCharacterSummary>>> List(Guid packageId)
    {
        var access = await _access.Package(packageId, User.RequireUserId());
        if (access is null)
        {
            return NotFound();
        }

        var rows = await _db.DefaultCharacters
            .Where(d => d.PackageId == packageId)
            .OrderBy(d => d.DisplayOrder)
            .ThenBy(d => d.Id)
            .Select(d => new
            {
                d.Id, d.PackageId, d.Name, d.Description, d.DisplayOrder, Categories = d.Categories.Count,
                AbilityIds = d.Abilities.Select(e => e.AbilityId).ToList(), d.AddedById,
            })
            .ToListAsync();
        return rows
            .Where(d => access.SeesDefaultCharacter(d.Id))
            .Select(d => new DefaultCharacterSummary(d.Id, d.PackageId, d.Name, d.Description, d.DisplayOrder,
                d.Categories, d.AbilityIds.Count(access.SeesAbility), d.AddedById))
            .ToList();
    }

    [HttpPost("api/packages/{packageId:guid}/default-characters")]
    public async Task<ActionResult<DefaultCharacterResponse>> Create(Guid packageId, CreateDefaultCharacterRequest request)
    {
        var error = Validate(request.Name, request.Description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();
        if (await _access.CheckPackage(packageId, userId, Need.Add) is { } problem)
        {
            return problem;
        }

        if (await _db.DefaultCharacters.AnyAsync(d => d.PackageId == packageId && d.Name == request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        var lastPosition = await _db.DefaultCharacters
            .Where(d => d.PackageId == packageId)
            .MaxAsync(d => (int?)d.DisplayOrder) ?? 0;

        var defaultCharacter = new DefaultCharacter
        {
            PackageId = packageId,
            AddedById = userId,
            Name = request.Name,
            Description = request.Description,
            DisplayOrder = lastPosition + 1,
        };
        _db.DefaultCharacters.Add(defaultCharacter);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(NameTaken(request.Name));
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return NotFound(); // The package was deleted mid-way.
        }

        var response = new DefaultCharacterResponse(
            defaultCharacter.Id, packageId, defaultCharacter.Name, defaultCharacter.Description,
            defaultCharacter.DisplayOrder, userId, new(), new());
        return CreatedAtAction(nameof(Get), new { id = defaultCharacter.Id }, response);
    }

    /// <summary>
    /// Sets the order of the package's templates. The body is the complete list
    /// of the package's template ids in the desired order: { "ids": [...] }.
    /// In a group, list the ones you can see; hidden ones keep their places.
    /// </summary>
    [HttpPut("api/packages/{packageId:guid}/default-characters/order")]
    public async Task<ActionResult<List<DefaultCharacterSummary>>> Reorder(Guid packageId, ReorderRequest request)
    {
        var access = await _access.Package(packageId, User.RequireUserId());
        if (access is null)
        {
            return NotFound();
        }

        if (!access.CanModifyAll)
        {
            return ContentAccess.NotAllowed();
        }

        var items = await _db.DefaultCharacters.Where(d => d.PackageId == packageId).ToListAsync();

        var error = OrderingHelper.TryReorderVisible(items, d => access.SeesDefaultCharacter(d.Id), request.Ids,
            d => d.Id, d => d.DisplayOrder, (d, position) => d.DisplayOrder = position);
        if (error is not null)
        {
            return BadRequest(error);
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The list changed while it was being reordered. Reload it and try again.");
        }

        return await List(packageId);
    }

    /// <summary>The whole template: categories with their abilities, then the uncategorized abilities.</summary>
    [HttpGet("api/default-characters/{id:guid}")]
    public async Task<ActionResult<DefaultCharacterResponse>> Get(Guid id)
    {
        var response = await DefaultCharacterQueries.LoadResponse(_db, _access, User.RequireUserId(), id);
        return response is null ? NotFound() : response;
    }

    /// <summary>Full replace of the template's own fields (its categories and abilities have their own endpoints).</summary>
    [HttpPut("api/default-characters/{id:guid}")]
    public async Task<ActionResult<DefaultCharacterResponse>> Update(Guid id, UpdateDefaultCharacterRequest request)
    {
        var error = Validate(request.Name, request.Description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        return await Apply(id, request.Name, request.Description);
    }

    private static readonly string[] PatchableFields = { "name", "description" };

    [HttpPatch("api/default-characters/{id:guid}")]
    public async Task<ActionResult<DefaultCharacterResponse>> Patch(Guid id, [FromBody] JsonElement body)
    {
        var patch = PatchBody.TryParse(body, PatchableFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        if (await _access.CheckDefaultCharacter(id, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var current = await _db.DefaultCharacters.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (current is null)
        {
            return NotFound();
        }

        var name = current.Name;
        var description = current.Description;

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

        var error = Validate(name, description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        return await Apply(id, name, description);
    }

    private async Task<ActionResult<DefaultCharacterResponse>> Apply(Guid id, string name, string? description)
    {
        var userId = User.RequireUserId();
        if (await _access.CheckDefaultCharacter(id, userId, Need.Modify) is { } problem)
        {
            return problem;
        }

        var defaultCharacter = await _db.DefaultCharacters.FirstOrDefaultAsync(d => d.Id == id);
        if (defaultCharacter is null)
        {
            return NotFound();
        }

        if (name != defaultCharacter.Name &&
            await _db.DefaultCharacters.AnyAsync(d => d.PackageId == defaultCharacter.PackageId && d.Name == name && d.Id != id))
        {
            return Conflict(NameTaken(name));
        }

        defaultCharacter.Name = name;
        defaultCharacter.Description = description;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound(); // Deleted by another request.
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(NameTaken(name));
        }

        var response = await DefaultCharacterQueries.LoadResponse(_db, _access, userId, id);
        return response is null ? NotFound() : response;
    }

    /// <summary>
    /// Deletes the template with its categories and ability entries. The
    /// abilities themselves stay in the package, and characters made from the
    /// template keep everything (they only lose the link back to it).
    /// </summary>
    [HttpDelete("api/default-characters/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        if (await _access.CheckDefaultCharacter(id, User.RequireUserId(), Need.Delete) is { } problem)
        {
            return problem;
        }

        var defaultCharacter = await _db.DefaultCharacters.FirstOrDefaultAsync(d => d.Id == id);
        if (defaultCharacter is null)
        {
            return NotFound();
        }

        _db.DefaultCharacters.Remove(defaultCharacter);

        var remaining = await _db.DefaultCharacters
            .Where(d => d.PackageId == defaultCharacter.PackageId && d.Id != id)
            .OrderBy(d => d.DisplayOrder)
            .ThenBy(d => d.Id)
            .ToListAsync();
        OrderingHelper.Renumber(remaining, (d, position) => d.DisplayOrder = position);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var stillExists = await _db.DefaultCharacters.AsNoTracking().AnyAsync(d => d.Id == id);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        return NoContent();
    }

    private static ConflictResponse NameTaken(string name) =>
        new("NameConflict", $"This package already has a default character named '{name}'.");

    private string? Validate(string name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        return FieldValidation.FirstError(
            FieldValidation.CheckText<DefaultCharacter>(_db, nameof(DefaultCharacter.Name), name, "Name"),
            FieldValidation.CheckText<DefaultCharacter>(_db, nameof(DefaultCharacter.Description), description, "Description"));
    }
}
