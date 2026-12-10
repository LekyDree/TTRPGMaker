using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// Personal-library ability definitions. Every endpoint here is scoped to
/// the current user - there's no way to view or edit another user's
/// abilities through this controller (that's what the future community
/// endpoints, working through AbilityPosting, are for).
/// </summary>
[ApiController]
[Route("api/abilities")]
[Authorize]
public class AbilitiesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public AbilitiesController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<List<AbilityResponse>>> List([FromQuery] AbilityListQuery query)
    {
        var queryError = FieldValidation.FirstError(
            FieldValidation.CheckNoNulls(query.Search, "Search"),
            query.Tags?.Select(tag => FieldValidation.CheckNoNulls(tag, "Tag")).FirstOrDefault(error => error is not null));
        if (queryError is not null)
        {
            return BadRequest(queryError);
        }

        var userId = User.RequireUserId();

        var abilities = _db.AbilityDefinitions
            .Where(a => a.OwnerId == userId)
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .AsQueryable();

        if (query.UnassignedOnly)
        {
            abilities = abilities.Where(a => a.PackageId == null);
        }
        else if (query.PackageIds is { Count: > 0 })
        {
            abilities = abilities.Where(a => a.PackageId != null && query.PackageIds.Contains(a.PackageId.Value));
        }

        if (query.Tags is { Count: > 0 })
        {
            // "Match ALL selected tags" - for each requested tag name,
            // require at least one matching AbilityDefinitionTag row.
            // Chaining a Where per tag (rather than one combined query)
            // is what gives us AND semantics here: each Where narrows the
            // result set further.
            foreach (var tagName in query.Tags)
            {
                // Stored tag names are always normalized (see TagNames), so
                // normalizing the requested name the same way makes this an
                // exact, index-friendly comparison.
                var normalizedTagName = TagNames.Normalize(tagName);
                abilities = abilities.Where(a => a.Tags.Any(t => t.Tag.Name == normalizedTagName));
            }
        }

        List<AbilityDefinition> results;

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();

            // Name matches first, then description matches, each group
            // alphabetical - "ranked" per the product requirement that
            // name matches should appear above description-only matches.
            results = await abilities
                .Where(a => EF.Functions.ILike(a.Name, $"%{search}%") || EF.Functions.ILike(a.Description ?? "", $"%{search}%"))
                .OrderByDescending(a => EF.Functions.ILike(a.Name, $"%{search}%"))
                .ThenBy(a => a.Name)
                .ToListAsync();
        }
        else
        {
            results = await abilities.OrderBy(a => a.Name).ToListAsync();
        }

        return results.Select(AbilityResponse.From).ToList();
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<AbilityResponse>> Get(Guid id)
    {
        var userId = User.RequireUserId();

        var ability = await _db.AbilityDefinitions
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == userId);

        if (ability is null)
        {
            return NotFound();
        }

        return AbilityResponse.From(ability);
    }

    [HttpPost]
    public async Task<ActionResult<AbilityResponse>> Create(CreateAbilityRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest("Name is required.");
        }

        var textError = ValidateText(request.Name, request.Description);
        if (textError is not null)
        {
            return BadRequest(textError);
        }

        var userId = User.RequireUserId();

        if (request.PackageId is { } packageId)
        {
            if (!await _db.Packages.AnyAsync(p => p.Id == packageId && p.OwnerId == userId))
            {
                return BadRequest("That package doesn't exist.");
            }

            if (await _db.AbilityDefinitions.AnyAsync(a => a.PackageId == packageId && a.Name == request.Name))
            {
                return Conflict(NameTaken(request.Name));
            }
        }

        var ability = new AbilityDefinition
        {
            OwnerId = userId,
            PackageId = request.PackageId,
            Name = request.Name,
            Description = request.Description,
        };

        _db.AbilityDefinitions.Add(ability);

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
            return BadRequest("That package doesn't exist."); // deleted mid-request
        }

        return CreatedAtAction(nameof(Get), new { id = ability.Id }, AbilityResponse.From(ability));
    }

    /// <summary>Full replace: every field must be sent. To change only some fields, use PATCH.</summary>
    [HttpPut("{id}")]
    public async Task<ActionResult<AbilityResponse>> Update(Guid id, UpdateAbilityRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return BadRequest("Name is required.");
        }

        var textError = ValidateText(request.Name, request.Description);
        if (textError is not null)
        {
            return BadRequest(textError);
        }

        var userId = User.RequireUserId();

        var ability = await _db.AbilityDefinitions
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == userId);

        if (ability is null)
        {
            return NotFound();
        }

        if (await RenameClashes(ability, request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        ability.Name = request.Name;
        ability.Description = request.Description;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Deleted by another request between loading it and saving.
            return NotFound();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(NameTaken(request.Name));
        }

        return AbilityResponse.From(ability);
    }

    private static string NameTaken(string name) => $"This package already has an ability named '{name}'.";

    /// <summary>If the ability is in a package and is being renamed, the new name must be free in that package.</summary>
    private Task<bool> RenameClashes(AbilityDefinition ability, string newName) =>
        ability.PackageId is { } packageId && newName != ability.Name
            ? _db.AbilityDefinitions.AnyAsync(a => a.PackageId == packageId && a.Name == newName && a.Id != ability.Id)
            : Task.FromResult(false);

    /// <summary>Length (from the EF configuration) and null-character checks for an ability's text fields.</summary>
    private string? ValidateText(string name, string? description) => FieldValidation.FirstError(
        FieldValidation.CheckText<AbilityDefinition>(_db, nameof(AbilityDefinition.Name), name, "Name"),
        FieldValidation.CheckText<AbilityDefinition>(_db, nameof(AbilityDefinition.Description), description, "Description"));

    private static readonly string[] PatchableFields = { "name", "description" };

    /// <summary>
    /// Partial update: only the fields present in the body change. Accepts
    /// name and description. Sending description as null clears it; leaving
    /// it out leaves it alone.
    /// </summary>
    [HttpPatch("{id}")]
    public async Task<ActionResult<AbilityResponse>> Patch(Guid id, [FromBody] JsonElement body)
    {
        var patch = PatchBody.TryParse(body, PatchableFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        var userId = User.RequireUserId();

        var ability = await _db.AbilityDefinitions
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == userId);

        if (ability is null)
        {
            return NotFound();
        }

        var name = ability.Name;
        var description = ability.Description;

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

        if (string.IsNullOrWhiteSpace(name))
        {
            return BadRequest("Name is required.");
        }

        var textError = ValidateText(name, description);
        if (textError is not null)
        {
            return BadRequest(textError);
        }

        if (await RenameClashes(ability, name))
        {
            return Conflict(NameTaken(name));
        }

        ability.Name = name;
        ability.Description = description;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Deleted by another request between loading it and saving.
            return NotFound();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(NameTaken(name));
        }

        return AbilityResponse.From(ability);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] bool removeFromDefaultCharacters = false)
    {
        var userId = User.RequireUserId();

        var ability = await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == userId);
        if (ability is null)
        {
            return NotFound();
        }

        // The AbilityInstance.Source FK is Restrict - if any character has
        // an instance of this ability, the database itself refuses this
        // delete. We check up front so we can give a clear error message
        // instead of letting a raw DbUpdateException bubble up.
        var inUse = await _db.AbilityInstances.AnyAsync(i => i.SourceId == id);
        if (inUse)
        {
            return Conflict("This ability can't be deleted while a character has it. Remove it from every character first.");
        }

        // Default-character entries disappear with the ability (cascade). The
        // frontend should warn first, so we refuse until it says "continue".
        if (!removeFromDefaultCharacters)
        {
            var entries = await DefaultCharacterUsages.FindEntries(_db, id);
            if (entries.Count > 0)
            {
                return Conflict(new ConflictResponse(
                    "UsedInDefaultCharacters",
                    "This ability is used in one or more default characters. Deleting it removes it from them.",
                    Usages: DefaultCharacterUsages.ToUsages(entries)));
            }
        }

        _db.AbilityDefinitions.Remove(ability);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Already deleted by another request (e.g. a double-click) - the goal is met.
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            // A character picked this ability up between our check above and the delete.
            return Conflict("This ability can't be deleted while a character has it. Remove it from every character first.");
        }

        return NoContent();
    }
}
