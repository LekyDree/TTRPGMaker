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
    public async Task<ActionResult<AbilityResponse>> Move(Guid id, MoveAbilityRequest request)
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

        if (existing is not null && !request.ReplaceExisting)
        {
            return Conflict(new ConflictResponse("NameConflict",
                $"The target package already has an ability named '{ability.Name}'.", existing.Id));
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

        if ((movedEntries.Count > 0 || replacedEntries.Count > 0) && request.DefaultCharacters is null)
        {
            return Conflict(new ConflictResponse("UsedInDefaultCharacters",
                "An ability involved in this move is used in one or more default characters. " +
                "Resend with 'defaultCharacters' set to 'Remove' or 'ReplaceWithMoved' to continue.",
                existing?.Id,
                DefaultCharacterUsages.ToUsages(movedEntries.Concat(replacedEntries))));
        }

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.DefaultCharacterAbilities.RemoveRange(movedEntries);

            if (request.DefaultCharacters == DefaultCharacterChoice.ReplaceWithMoved)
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
    /// Copies the ability (attributes, enum options and tags included). Where the
    /// copy lands in a package that already has that name - always the case when
    /// copying within the same package - it's named "X (copy)", "X (copy 2)", ...
    /// </summary>
    [HttpPost("copy")]
    public async Task<ActionResult<AbilityResponse>> Copy(Guid id, CopyAbilityRequest request)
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
        // Library copies of library abilities get a suffix too, so they can be told apart.
        var needsSuffix = request.PackageId == source.PackageId && request.PackageId is null;
        HashSet<string> taken;

        if (request.PackageId is { } package)
        {
            taken = (await _db.AbilityDefinitions.Where(a => a.PackageId == package).Select(a => a.Name).ToListAsync()).ToHashSet();
            needsSuffix = taken.Contains(name);
        }
        else
        {
            taken = (await _db.AbilityDefinitions.Where(a => a.OwnerId == userId && a.PackageId == null).Select(a => a.Name).ToListAsync()).ToHashSet();
        }

        if (needsSuffix)
        {
            name = CopyNaming.UniqueCopyName(source.Name, taken, FieldValidation.MaxLength<AbilityDefinition>(_db, nameof(AbilityDefinition.Name)));
        }

        var copy = new AbilityDefinition
        {
            OwnerId = userId,
            PackageId = request.PackageId,
            Name = name,
            Description = source.Description,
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

            _db.AbilityLineages.Add(new AbilityLineage { ChildId = copy.Id, ParentId = source.Id });
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict(new ConflictResponse("Changed", "Something changed while copying. Please try again."));
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            // The package, or a tag, was deleted mid-request.
            return Conflict(new ConflictResponse("Changed", "Something changed while copying. Please try again."));
        }

        var created = await _db.AbilityDefinitions
            .Include(a => a.Tags).ThenInclude(t => t.Tag)
            .FirstAsync(a => a.Id == copy.Id);
        return CreatedAtAction(nameof(AbilitiesController.Get), "Abilities", new { id = copy.Id }, AbilityResponse.From(created));
    }
}
