using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.DefaultCharacters;

/// <summary>
/// The starting abilities of a default-character template. Each entry links
/// an ability from the template's package, at most once per template, either
/// into one of its categories or uncategorized (CategoryId null). Entries are
/// ordered within their group: each category, and the uncategorized ones.
/// </summary>
[ApiController]
[Route("api/default-characters/{defaultCharacterId:guid}/abilities")]
[Authorize]
public class DefaultCharacterAbilitiesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public DefaultCharacterAbilitiesController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    /// <summary>Every entry in the template: categorized ones in category order, then the uncategorized ones.</summary>
    [HttpGet]
    public async Task<ActionResult<List<DefaultCharacterAbilityResponse>>> List(Guid defaultCharacterId)
    {
        var response = await DefaultCharacterQueries.LoadResponse(_db, User.RequireUserId(), defaultCharacterId);
        if (response is null)
        {
            return NotFound();
        }

        return response.Categories.SelectMany(c => c.Abilities).Concat(response.UncategorizedAbilities).ToList();
    }

    [HttpGet("{entryId:guid}")]
    public async Task<ActionResult<DefaultCharacterAbilityResponse>> Get(Guid defaultCharacterId, Guid entryId)
    {
        var userId = User.RequireUserId();
        var entry = await _db.DefaultCharacterAbilities
            .Where(e => e.Id == entryId && e.DefaultCharacterId == defaultCharacterId && e.DefaultCharacter.Package.OwnerId == userId)
            .Select(e => new DefaultCharacterAbilityResponse(e.Id, e.AbilityId, e.Ability.Name, e.CategoryId, e.DisplayOrder))
            .FirstOrDefaultAsync();

        return entry is null ? NotFound() : entry;
    }

    /// <summary>
    /// Adds an ability from the template's package, at the end of its category
    /// (or of the uncategorized abilities). 409 AlreadyInDefaultCharacter if the
    /// template already has it.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<DefaultCharacterAbilityResponse>> Add(Guid defaultCharacterId, AddDefaultCharacterAbilityRequest request)
    {
        var userId = User.RequireUserId();
        var defaultCharacter = await DefaultCharacterQueries.FindOwned(_db, userId, defaultCharacterId);
        if (defaultCharacter is null)
        {
            return NotFound();
        }

        var ability = await _db.AbilityDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == request.AbilityId && a.OwnerId == userId);
        if (ability is null)
        {
            return BadRequest("That ability doesn't exist.");
        }

        if (ability.PackageId != defaultCharacter.PackageId)
        {
            return BadRequest("Only abilities in this default character's package can be added to it.");
        }

        var categoryError = await CheckCategory(defaultCharacterId, request.CategoryId);
        if (categoryError is not null)
        {
            return BadRequest(categoryError);
        }

        if (await _db.DefaultCharacterAbilities.AnyAsync(e => e.DefaultCharacterId == defaultCharacterId && e.AbilityId == request.AbilityId))
        {
            return Conflict(AlreadyAdded(ability.Name, ability.Id));
        }

        var entry = new DefaultCharacterAbility
        {
            DefaultCharacterId = defaultCharacterId,
            CategoryId = request.CategoryId,
            AbilityId = request.AbilityId,
            DisplayOrder = await DefaultCharacterQueries.NextPosition(_db, defaultCharacterId, request.CategoryId),
        };
        _db.DefaultCharacterAbilities.Add(entry);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(AlreadyAdded(ability.Name, ability.Id));
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            // The template, category or ability was deleted mid-way.
            return Conflict(new ConflictResponse("Changed", "Something changed while adding the ability. Please try again."));
        }

        return CreatedAtAction(nameof(Get), new { defaultCharacterId, entryId = entry.Id },
            new DefaultCharacterAbilityResponse(entry.Id, entry.AbilityId, ability.Name, entry.CategoryId, entry.DisplayOrder));
    }

    /// <summary>
    /// Moves an entry to another category of the template (categoryId null =
    /// uncategorized). It goes at the end of that group. Moving it to the group
    /// it's already in changes nothing.
    /// </summary>
    [HttpPost("{entryId:guid}/move")]
    public async Task<ActionResult<DefaultCharacterAbilityResponse>> Move(Guid defaultCharacterId, Guid entryId, MoveDefaultCharacterAbilityRequest request)
    {
        var entry = await FindOwnedEntry(defaultCharacterId, entryId);
        if (entry is null)
        {
            return NotFound();
        }

        if (entry.CategoryId == request.CategoryId)
        {
            return await Get(defaultCharacterId, entryId);
        }

        var categoryError = await CheckCategory(defaultCharacterId, request.CategoryId);
        if (categoryError is not null)
        {
            return BadRequest(categoryError);
        }

        // Close the gap in the old group, then append to the new one.
        var oldGroup = await DefaultCharacterQueries.Group(_db, defaultCharacterId, entry.CategoryId);
        OrderingHelper.Renumber(oldGroup.Where(e => e.Id != entryId), (e, position) => e.DisplayOrder = position);

        entry.DisplayOrder = await DefaultCharacterQueries.NextPosition(_db, defaultCharacterId, request.CategoryId);
        entry.CategoryId = request.CategoryId;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while moving the ability. Please try again."));
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "That category was deleted. Please try again."));
        }

        return await Get(defaultCharacterId, entryId);
    }

    /// <summary>
    /// Sets the order of one group: { "categoryId": ..., "ids": [...] }, where
    /// categoryId null means the uncategorized abilities and ids lists every
    /// entry in that group exactly once.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<DefaultCharacterAbilityResponse>>> Reorder(Guid defaultCharacterId, ReorderDefaultCharacterAbilitiesRequest request)
    {
        if (!await DefaultCharacterQueries.IsOwned(_db, User.RequireUserId(), defaultCharacterId))
        {
            return NotFound();
        }

        var categoryError = await CheckCategory(defaultCharacterId, request.CategoryId);
        if (categoryError is not null)
        {
            return BadRequest(categoryError);
        }

        var group = await DefaultCharacterQueries.Group(_db, defaultCharacterId, request.CategoryId);

        var error = OrderingHelper.TryReorder(group, request.Ids, e => e.Id, (e, position) => e.DisplayOrder = position);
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

        var response = await DefaultCharacterQueries.LoadResponse(_db, User.RequireUserId(), defaultCharacterId);
        if (response is null)
        {
            return NotFound();
        }

        return request.CategoryId is null
            ? response.UncategorizedAbilities
            : response.Categories.FirstOrDefault(c => c.Id == request.CategoryId)?.Abilities ?? new();
    }

    /// <summary>Removes the ability from the template. The ability itself stays in the package.</summary>
    [HttpDelete("{entryId:guid}")]
    public async Task<IActionResult> Remove(Guid defaultCharacterId, Guid entryId)
    {
        var entry = await FindOwnedEntry(defaultCharacterId, entryId);
        if (entry is null)
        {
            return NotFound();
        }

        _db.DefaultCharacterAbilities.Remove(entry);

        var group = await DefaultCharacterQueries.Group(_db, defaultCharacterId, entry.CategoryId);
        OrderingHelper.Renumber(group.Where(e => e.Id != entryId), (e, position) => e.DisplayOrder = position);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var stillExists = await _db.DefaultCharacterAbilities.AsNoTracking().AnyAsync(e => e.Id == entryId);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        return NoContent();
    }

    private Task<DefaultCharacterAbility?> FindOwnedEntry(Guid defaultCharacterId, Guid entryId)
    {
        var userId = User.RequireUserId();
        return _db.DefaultCharacterAbilities.FirstOrDefaultAsync(e =>
            e.Id == entryId &&
            e.DefaultCharacterId == defaultCharacterId &&
            e.DefaultCharacter.Package.OwnerId == userId);
    }

    /// <summary>Null if categoryId is null (uncategorized) or a category of this template; otherwise an error message.</summary>
    private async Task<string?> CheckCategory(Guid defaultCharacterId, Guid? categoryId)
    {
        if (categoryId is null)
        {
            return null;
        }

        var exists = await _db.DefaultCharacterCategories.AnyAsync(c => c.Id == categoryId && c.DefaultCharacterId == defaultCharacterId);
        return exists ? null : "That category doesn't exist in this default character.";
    }

    private static ConflictResponse AlreadyAdded(string abilityName, Guid abilityId) =>
        new("AlreadyInDefaultCharacter", $"'{abilityName}' is already in this default character.", abilityId);
}
