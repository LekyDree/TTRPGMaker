using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>Moving and copying an ability between the personal library and packages.</summary>
[ApiController]
[Route("api/abilities/{id}")]
[Authorize]
public class AbilityTransfersController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public AbilityTransfersController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    [HttpPost("move")]
    public async Task<ActionResult<AbilityResponse>> Move(
        Guid id,
        MoveAbilityRequest request,
        [FromQuery] bool replaceExisting = false,
        [FromQuery] DefaultCharacterChoice? defaultCharacters = null)
    {
        var userId = User.RequireUserId();

        var ability = await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == userId);
        if (ability is null)
        {
            return NotFound();
        }

        if (request.PackageId == ability.PackageId)
        {
            return BadRequest("The ability is already there.");
        }

        if (request.PackageId is { } targetId && !await _db.Packages.AnyAsync(p => p.Id == targetId && p.OwnerId == userId))
        {
            return BadRequest("That package doesn't exist.");
        }

        // Name clash in the target package (the library never clashes).
        AbilityDefinition? existing = null;
        if (request.PackageId is { } target)
        {
            existing = await _db.AbilityDefinitions
                .FirstOrDefaultAsync(a => a.PackageId == target && a.Name == ability.Name && a.Id != id);
        }

        if (existing is not null && !replaceExisting)
        {
            return Conflict(new ConflictResponse("NameConflict",
                $"The target package already has an ability named '{ability.Name}'. Resend with '?replaceExisting=true' to replace it.", existing.Id));
        }

        if (existing is not null && await _db.AbilityInstances.AnyAsync(i => i.SourceId == existing.Id))
        {
            return Conflict(new ConflictResponse("AbilityInUse",
                $"'{existing.Name}' can't be replaced while a character has it.", existing.Id));
        }

        // Default-character entries: the moved ability leaves its old package,
        // so its entries there are removed; the replaced ability's entries are
        // removed or re-pointed at the moved ability.
        var movedEntries = ability.PackageId is null
            ? new List<DefaultCharacterAbility>()
            : await DefaultCharacterUsages.FindEntries(_db, id);
        var replacedEntries = existing is null
            ? new List<DefaultCharacterAbility>()
            : await DefaultCharacterUsages.FindEntries(_db, existing.Id);

        if ((movedEntries.Count > 0 || replacedEntries.Count > 0) && defaultCharacters is null)
        {
            return Conflict(new ConflictResponse("UsedInDefaultCharacters",
                "An ability involved in this move is used in one or more default characters. " +
                "Resend with '?defaultCharacters=Remove' or '?defaultCharacters=ReplaceWithMoved' to continue.",
                existing?.Id,
                DefaultCharacterUsages.ToUsages(movedEntries.Concat(replacedEntries))));
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.DefaultCharacterAbilities.RemoveRange(movedEntries);

            if (defaultCharacters == DefaultCharacterChoice.ReplaceWithMoved)
            {
                foreach (var entry in replacedEntries)
                {
                    entry.AbilityId = id;
                }
            }
            else
            {
                _db.DefaultCharacterAbilities.RemoveRange(replacedEntries);
            }

            await _db.SaveChangesAsync();

            if (existing is not null)
            {
                _db.AbilityDefinitions.Remove(existing);
                await _db.SaveChangesAsync();
            }

            ability.PackageId = request.PackageId;
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while moving. Please try again."));
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation() || ex.IsForeignKeyViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while moving. Please try again."));
        }

        var moved = await _db.AbilityDefinitions
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .FirstAsync(a => a.Id == id);
        return AbilityResponse.From(moved);
    }

    /// <summary>
    /// Copies the ability (attributes, enum options, tags and community origin included). Copying
    /// into the same package (or library) names it "X Copy", "X Copy 2", ... A
    /// different package keeps the name, and a name clash there is handled like a move.
    /// </summary>
    [HttpPost("copy")]
    public async Task<ActionResult<AbilityResponse>> Copy(
        Guid id,
        CopyAbilityRequest request,
        [FromQuery] bool replaceExisting = false,
        [FromQuery] DefaultCharacterChoice? defaultCharacters = null)
    {
        var userId = User.RequireUserId();

        var source = await _db.AbilityDefinitions
            .AsNoTracking()
            .Include(a => a.Attributes).ThenInclude(at => at.EnumOptions)
            .Include(a => a.Tags)
            .FirstOrDefaultAsync(a => a.Id == id && a.OwnerId == userId);
        if (source is null)
        {
            return NotFound();
        }

        if (request.PackageId is { } targetId && !await _db.Packages.AnyAsync(p => p.Id == targetId && p.OwnerId == userId))
        {
            return BadRequest("That package doesn't exist.");
        }

        var name = source.Name;
        var sameContainer = request.PackageId == source.PackageId;
        AbilityDefinition? existing = null;

        if (sameContainer)
        {
            // Copying next to the original: add "Copy" to the name.
            var taken = (await _db.AbilityDefinitions
                .Where(a => a.OwnerId == userId && a.PackageId == request.PackageId)
                .Select(a => a.Name).ToListAsync()).ToHashSet();
            name = CopyNaming.UniqueCopyName(source.Name, taken, FieldValidation.MaxLength<AbilityDefinition>(_db, nameof(AbilityDefinition.Name)));
        }
        else if (request.PackageId is { } target)
        {
            existing = await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.PackageId == target && a.Name == name);

            if (existing is not null && !replaceExisting)
            {
                return Conflict(new ConflictResponse("NameConflict",
                    $"The target package already has an ability named '{name}'. Resend with '?replaceExisting=true' to replace it.", existing.Id));
            }

            if (existing is not null && await _db.AbilityInstances.AnyAsync(i => i.SourceId == existing.Id))
            {
                return Conflict(new ConflictResponse("AbilityInUse",
                    $"'{existing.Name}' can't be replaced while a character has it.", existing.Id));
            }
        }

        var replacedEntries = existing is null
            ? new List<DefaultCharacterAbility>()
            : await DefaultCharacterUsages.FindEntries(_db, existing.Id);

        if (replacedEntries.Count > 0 && defaultCharacters is null)
        {
            return Conflict(new ConflictResponse("UsedInDefaultCharacters",
                "The ability to be replaced is used in one or more default characters. " +
                "Resend with '?defaultCharacters=Remove' or '?defaultCharacters=ReplaceWithMoved' to continue.",
                existing!.Id,
                DefaultCharacterUsages.ToUsages(replacedEntries)));
        }

        var copy = new AbilityDefinition
        {
            OwnerId = userId,
            // Saved without a package first when replacing, so it can't clash with the ability being replaced.
            PackageId = existing is null ? request.PackageId : null,
            Name = name,
            Description = source.Description,
            // A copy of something downloaded still came from that posting.
            OriginPostingId = source.OriginPostingId,
            Attributes = source.Attributes.Select(at => new AttributeDefinition
            {
                Name = at.Name,
                Description = at.Description,
                Type = at.Type,
                DefaultValue = at.DefaultValue,
                Formula = at.Formula,
                IsDisplayedInCard = at.IsDisplayedInCard,
                DisplayOrder = at.DisplayOrder,
                EnumOptions = at.EnumOptions.Select(o => new EnumOption { Value = o.Value, DisplayOrder = o.DisplayOrder }).ToList(),
            }).ToList(),
            Tags = source.Tags.Select(t => new AbilityDefinitionTag { TagId = t.TagId }).ToList(),
        };

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.AbilityDefinitions.Add(copy);
            await _db.SaveChangesAsync(); // the database assigns copy.Id

            if (existing is not null)
            {
                if (defaultCharacters == DefaultCharacterChoice.ReplaceWithMoved)
                {
                    foreach (var entry in replacedEntries)
                    {
                        entry.AbilityId = copy.Id;
                    }
                }
                else
                {
                    _db.DefaultCharacterAbilities.RemoveRange(replacedEntries);
                }

                await _db.SaveChangesAsync();

                _db.AbilityDefinitions.Remove(existing);
                await _db.SaveChangesAsync();

                copy.PackageId = request.PackageId;
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation() || ex.IsForeignKeyViolation())
        {
            // A name was taken, or the package/tag/ability was deleted or picked up, mid-request.
            return Conflict(new ConflictResponse("Changed", "Something changed while copying. Please try again."));
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while copying. Please try again."));
        }

        var created = await _db.AbilityDefinitions
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .FirstAsync(a => a.Id == copy.Id);
        return CreatedAtAction(nameof(AbilitiesController.Get), "Abilities", new { id = copy.Id }, AbilityResponse.From(created));
    }
}
