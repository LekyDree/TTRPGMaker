using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;
using TTRPGMaker.Formulas;

namespace TTRPGMaker.Api.Characters;

/// <summary>
/// The abilities on a character. Listing, adding and reordering happen under
/// the character (/api/characters/{characterId}/abilities); a single ability
/// is addressed directly (/api/ability-instances/{id}). An ability is either a
/// copy of a definition you own (an independent snapshot) or a custom one
/// with no source. Names are unique per character. Each ability is in one of
/// the character's categories or uncategorized, ordered within that group.
/// </summary>
[ApiController]
[Authorize]
public class AbilityInstancesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly CharacterResolution _resolution;

    public AbilityInstancesController(TTRPGMakerDbContext db, CharacterResolution resolution)
    {
        _db = db;
        _resolution = resolution;
    }

    /// <summary>Every ability on the character: categorized ones in category order, then the uncategorized ones.</summary>
    [HttpGet("api/characters/{characterId:guid}/abilities")]
    public async Task<ActionResult<List<AbilityInstanceResponse>>> List(Guid characterId)
    {
        var sheet = await CharacterQueries.LoadSheet(_db, User.RequireUserId(), characterId);
        if (sheet is null)
        {
            return NotFound();
        }

        return sheet.Categories.SelectMany(c => c.Abilities).Concat(sheet.UncategorizedAbilities).ToList();
    }

    /// <summary>
    /// Adds an ability: a copy of SourceAbilityId, or a custom one (Name
    /// required) when that's left out. If the name is already on the character
    /// the answer is 409 NameConflict (with the existing ability's id) until
    /// ?onNameConflict=Replace or ?onNameConflict=KeepBoth is sent.
    /// </summary>
    [HttpPost("api/characters/{characterId:guid}/abilities")]
    public async Task<ActionResult<AbilityInstanceResponse>> Add(
        Guid characterId,
        AddAbilityInstanceRequest request,
        [FromQuery] NameConflictChoice? onNameConflict = null)
    {
        var userId = User.RequireUserId();
        if (!await CharacterQueries.IsOwned(_db, userId, characterId))
        {
            return NotFound();
        }

        AbilityDefinition? source = null;
        string name;

        if (request.SourceAbilityId is { } sourceId)
        {
            if (request.Name is not null || request.Description is not null)
            {
                return BadRequest("Leave out 'name' and 'description' when copying an ability; it keeps the original's. Rename it afterwards if you like.");
            }

            source = await _db.AbilityDefinitions
                .AsNoTracking()
                .Include(a => a.Attributes).ThenInclude(at => at.EnumOptions)
                .AsSplitQuery()
                .FirstOrDefaultAsync(a => a.Id == sourceId && a.OwnerId == userId && (a.PackageId == null || a.Package!.GroupId == null));
            if (source is null)
            {
                return BadRequest("That ability doesn't exist.");
            }

            name = source.Name;
        }
        else
        {
            var error = Validate(request.Name, request.Description);
            if (error is not null)
            {
                return BadRequest(error);
            }

            name = request.Name!;
        }

        var categoryError = await CharacterQueries.CheckCategory(_db, characterId, request.CategoryId);
        if (categoryError is not null)
        {
            return BadRequest(categoryError);
        }

        var categoryId = request.CategoryId;
        int? position = null;

        var existing = await _db.AbilityInstances.FirstOrDefaultAsync(a => a.CharacterId == characterId && a.Name == name);
        if (existing is not null)
        {
            switch (onNameConflict)
            {
                case null:
                    return Conflict(new ConflictResponse("NameConflict",
                        $"This character already has an ability named '{name}'. " +
                        "Resend with '?onNameConflict=Replace' or '?onNameConflict=KeepBoth' to continue.",
                        existing.Id));

                case NameConflictChoice.KeepBoth:
                    var taken = (await _db.AbilityInstances
                        .Where(a => a.CharacterId == characterId)
                        .Select(a => a.Name)
                        .ToListAsync()).ToHashSet();
                    name = CopyNaming.UniqueNumberedName(name, taken, FieldValidation.MaxLength<AbilityInstance>(_db, nameof(AbilityInstance.Name)));
                    existing = null;
                    break;

                case NameConflictChoice.Replace:
                    // The new ability takes the replaced one's place.
                    categoryId = existing.CategoryId;
                    position = existing.DisplayOrder;
                    break;
            }
        }

        var instance = source is not null
            ? CharacterQueries.Snapshot(source, name, 0)
            : new AbilityInstance { Name = name, Description = request.Description };
        instance.CharacterId = characterId;
        instance.CategoryId = categoryId;
        instance.DisplayOrder = position ?? await CharacterQueries.NextPosition(_db, characterId, categoryId);

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            if (existing is not null)
            {
                // Delete first: the unique name index would reject the new row otherwise.
                _db.AbilityInstances.Remove(existing);
                await _db.SaveChangesAsync();
            }

            _db.AbilityInstances.Add(instance);
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(new ConflictResponse("NameConflict",
                $"This character now has an ability named '{name}'. Please try again."));
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while adding the ability. Please try again."));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while adding the ability. Please try again."));
        }

        // A new name on the sheet: formulas that reference it (or the replaced ability) change.
        await _resolution.RecomputeAsync(characterId);

        var response = await CharacterQueries.LoadAbilityResponse(_db, userId, instance.Id);
        return CreatedAtAction(nameof(Get), new { id = instance.Id }, response);
    }

    /// <summary>
    /// Sets the order of one group: { "categoryId": ..., "ids": [...] }, where
    /// categoryId null means the uncategorized abilities and ids lists every
    /// ability in that group exactly once.
    /// </summary>
    [HttpPut("api/characters/{characterId:guid}/abilities/order")]
    public async Task<ActionResult<List<AbilityInstanceResponse>>> Reorder(Guid characterId, ReorderAbilityInstancesRequest request)
    {
        var userId = User.RequireUserId();
        if (!await CharacterQueries.IsOwned(_db, userId, characterId))
        {
            return NotFound();
        }

        var categoryError = await CharacterQueries.CheckCategory(_db, characterId, request.CategoryId);
        if (categoryError is not null)
        {
            return BadRequest(categoryError);
        }

        var group = await CharacterQueries.Group(_db, characterId, request.CategoryId);

        var error = OrderingHelper.TryReorder(group, request.Ids, a => a.Id, (a, position) => a.DisplayOrder = position);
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

        var sheet = await CharacterQueries.LoadSheet(_db, userId, characterId);
        if (sheet is null)
        {
            return NotFound();
        }

        return request.CategoryId is null
            ? sheet.UncategorizedAbilities
            : sheet.Categories.FirstOrDefault(c => c.Id == request.CategoryId)?.Abilities ?? new();
    }

    [HttpGet("api/ability-instances/{id:guid}")]
    public async Task<ActionResult<AbilityInstanceResponse>> Get(Guid id)
    {
        var ability = await CharacterQueries.LoadOwnedAbility(_db, User.RequireUserId(), id);
        return ability is null ? NotFound() : AbilityInstanceResponse.From(ability);
    }

    /// <summary>
    /// Full replace of the ability's own fields (its attributes have their own
    /// endpoints). A rename that formulas on the character use answers 409
    /// UsedInFormulas until ?formulas=Rewrite or ?formulas=Keep is sent.
    /// </summary>
    [HttpPut("api/ability-instances/{id:guid}")]
    public async Task<ActionResult<AbilityInstanceResponse>> Update(Guid id, UpdateAbilityInstanceRequest request, [FromQuery] FormulaReferenceChoice? formulas = null)
    {
        var error = Validate(request.Name, request.Description);
        if (error is not null)
        {
            return BadRequest(error);
        }

        return await Apply(id, request.Name, request.Description, formulas);
    }

    private static readonly string[] PatchableFields = { "name", "description" };

    /// <summary>Partial update of name and description, with the same formula check as PUT.</summary>
    [HttpPatch("api/ability-instances/{id:guid}")]
    public async Task<ActionResult<AbilityInstanceResponse>> Patch(Guid id, [FromBody] JsonElement body, [FromQuery] FormulaReferenceChoice? formulas = null)
    {
        var patch = PatchBody.TryParse(body, PatchableFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        var userId = User.RequireUserId();
        var current = await _db.AbilityInstances.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id && a.Character.OwnerId == userId);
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

        return await Apply(id, name, description, formulas);
    }

    private async Task<ActionResult<AbilityInstanceResponse>> Apply(Guid id, string name, string? description, FormulaReferenceChoice? formulas)
    {
        var userId = User.RequireUserId();
        var ability = await CharacterQueries.LoadOwnedAbility(_db, userId, id);
        if (ability is null)
        {
            return NotFound();
        }

        var renamed = name != ability.Name;
        if (renamed)
        {
            var clash = await _db.AbilityInstances
                .FirstOrDefaultAsync(a => a.CharacterId == ability.CharacterId && a.Name == name && a.Id != id);
            if (clash is not null)
            {
                return Conflict(NameTaken(name, clash.Id));
            }

            // Formulas on the character that reference the old name.
            var affected = (await _db.AttributeInstances
                    .Include(t => t.AbilityInstance)
                    .Where(t => t.AbilityInstance.CharacterId == ability.CharacterId && t.Formula != null)
                    .ToListAsync())
                .Where(t => FormulaRewriter.ReferencesAbility(t.Formula!, ability.Name))
                .ToList();

            if (affected.Count > 0 && formulas is null)
            {
                return Conflict(FormulaRenames.UsedInFormulas($"'{ability.Name}'", affected
                    .Select(t => new FormulaUsage(t.AbilityInstanceId, t.AbilityInstance.Name, t.Id, t.Name, t.Formula!))
                    .ToList()));
            }

            if (formulas == FormulaReferenceChoice.Rewrite)
            {
                var maxLength = FieldValidation.MaxLength<AttributeInstance>(_db, nameof(AttributeInstance.Formula));
                foreach (var attribute in affected)
                {
                    var rewritten = FormulaRewriter.RenameAbility(attribute.Formula!, ability.Name, name);
                    var lengthError = FormulaRenames.CheckRewrittenLength(attribute.AbilityInstance.Name, attribute.Name, rewritten, maxLength);
                    if (lengthError is not null)
                    {
                        return BadRequest(lengthError);
                    }

                    attribute.Formula = rewritten;
                }
            }
        }

        ability.Name = name;
        ability.Description = description;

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
            return Conflict(NameTaken(name, null));
        }

        if (renamed)
        {
            // Formulas find abilities by name, so the rename changes what they see.
            await _resolution.RecomputeAsync(ability.CharacterId);
        }

        var response = await CharacterQueries.LoadAbilityResponse(_db, userId, id);
        return response is null ? NotFound() : response;
    }

    /// <summary>
    /// Moves the ability to another category of its character (categoryId null
    /// = uncategorized). It goes at the end of that group. Moving it to the
    /// group it's already in changes nothing.
    /// </summary>
    [HttpPost("api/ability-instances/{id:guid}/move")]
    public async Task<ActionResult<AbilityInstanceResponse>> Move(Guid id, MoveAbilityInstanceRequest request)
    {
        var ability = await CharacterQueries.LoadOwnedAbility(_db, User.RequireUserId(), id);
        if (ability is null)
        {
            return NotFound();
        }

        if (ability.CategoryId == request.CategoryId)
        {
            return AbilityInstanceResponse.From(ability);
        }

        var categoryError = await CharacterQueries.CheckCategory(_db, ability.CharacterId, request.CategoryId);
        if (categoryError is not null)
        {
            return BadRequest(categoryError);
        }

        // Close the gap in the old group, then append to the new one.
        var oldGroup = await CharacterQueries.Group(_db, ability.CharacterId, ability.CategoryId);
        OrderingHelper.Renumber(oldGroup.Where(a => a.Id != id), (a, position) => a.DisplayOrder = position);

        ability.DisplayOrder = await CharacterQueries.NextPosition(_db, ability.CharacterId, request.CategoryId);
        ability.CategoryId = request.CategoryId;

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

        return AbilityInstanceResponse.From(ability);
    }

    /// <summary>Deletes the ability (and its attributes) from the character. The definition it was copied from is untouched.</summary>
    [HttpDelete("api/ability-instances/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = User.RequireUserId();
        var ability = await _db.AbilityInstances.FirstOrDefaultAsync(a => a.Id == id && a.Character.OwnerId == userId);
        if (ability is null)
        {
            return NotFound();
        }

        _db.AbilityInstances.Remove(ability);

        var group = await CharacterQueries.Group(_db, ability.CharacterId, ability.CategoryId);
        OrderingHelper.Renumber(group.Where(a => a.Id != id), (a, position) => a.DisplayOrder = position);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var stillExists = await _db.AbilityInstances.AsNoTracking().AnyAsync(a => a.Id == id);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        await _resolution.RecomputeAsync(ability.CharacterId);
        return NoContent();
    }

    private static ConflictResponse NameTaken(string name, Guid? existingId) =>
        new("NameConflict", $"This character already has an ability named '{name}'.", existingId);

    private string? Validate(string? name, string? description)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        return FieldValidation.FirstError(
            FieldValidation.CheckText<AbilityInstance>(_db, nameof(AbilityInstance.Name), name, "Name"),
            FieldValidation.CheckText<AbilityInstance>(_db, nameof(AbilityInstance.Description), description, "Description"));
    }
}
