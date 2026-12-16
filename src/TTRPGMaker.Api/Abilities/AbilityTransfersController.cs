using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Api.Groups;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// Moving and copying an ability between the personal library and packages.
/// Group abilities can only be moved or copied between packages of the same
/// group (for now): moving needs permission to delete it where it is and to
/// add to the target, copying needs to see it and add to the target, and
/// replacing a clashing ability needs permission to delete that one. In a
/// group, only default characters the user can see are listed in
/// UsedInDefaultCharacters; entries in hidden ones are just removed.
/// </summary>
[ApiController]
[Route("api/abilities/{id}")]
[Authorize]
public class AbilityTransfersController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ContentAccess _access;

    public AbilityTransfersController(TTRPGMakerDbContext db, ContentAccess access)
    {
        _db = db;
        _access = access;
    }

    /// <summary>
    /// The target package's access (null = the library), or the 400/403 for
    /// a target the user can't add to or that's outside the source's group.
    /// </summary>
    private async Task<(PackageAccess? Target, ActionResult? Problem)> Target(Guid? targetId, PackageAccess? source, Guid userId)
    {
        PackageAccess? target = null;
        if (targetId is { } id)
        {
            target = await _access.Package(id, userId);
            if (target is null)
            {
                return (null, BadRequest("That package doesn't exist."));
            }
        }

        if (source?.Package.GroupId != target?.Package.GroupId)
        {
            return (null, BadRequest("Abilities can only be moved or copied between packages of the same group (or among your own) for now."));
        }

        return target is { CanAdd: false } ? (null, ContentAccess.NotAllowed()) : (target, null);
    }

    /// <summary>The ability with the target's name, and a 409 if the user can't replace it (hidden, or not allowed).</summary>
    private async Task<(AbilityDefinition? Existing, ActionResult? Problem)> Clash(PackageAccess? target, string name, Guid exceptId, bool replaceExisting)
    {
        if (target is null)
        {
            return (null, null); // the library never clashes
        }

        var existing = await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.PackageId == target.Package.Id && a.Name == name && a.Id != exceptId);
        if (existing is null)
        {
            return (null, null);
        }

        if (!target.SeesAbility(existing.Id))
        {
            return (null, Conflict(new ConflictResponse("NameConflict", $"The target package already has an ability named '{name}'.")));
        }

        if (!replaceExisting)
        {
            return (null, Conflict(new ConflictResponse("NameConflict",
                $"The target package already has an ability named '{name}'. Resend with '?replaceExisting=true' to replace it.", existing.Id)));
        }

        if (!target.CanDelete(existing.AddedById))
        {
            return (null, ContentAccess.NotAllowed());
        }

        if (await _db.AbilityInstances.AnyAsync(i => i.SourceId == existing.Id))
        {
            return (null, Conflict(new ConflictResponse("AbilityInUse", $"'{existing.Name}' can't be replaced while a character has it.", existing.Id)));
        }

        return (existing, null);
    }

    [HttpPost("move")]
    public async Task<ActionResult<AbilityResponse>> Move(
        Guid id,
        MoveAbilityRequest request,
        [FromQuery] bool replaceExisting = false,
        [FromQuery] DefaultCharacterChoice? defaultCharacters = null)
    {
        var userId = User.RequireUserId();

        var found = await _access.Ability(id, userId);
        if (found is not { } source)
        {
            return NotFound();
        }

        if (source.Package is { } sourcePackage && !sourcePackage.CanDelete(source.AddedById))
        {
            return ContentAccess.NotAllowed();
        }

        var ability = await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.Id == id);
        if (ability is null)
        {
            return NotFound();
        }

        if (request.PackageId == ability.PackageId)
        {
            return BadRequest("The ability is already there.");
        }

        var (target, targetProblem) = await Target(request.PackageId, source.Package, userId);
        if (targetProblem is not null)
        {
            return targetProblem;
        }

        var (existing, clashProblem) = await Clash(target, ability.Name, id, replaceExisting);
        if (clashProblem is not null)
        {
            return clashProblem;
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
        var visibleUsages = movedEntries.Where(e => source.Package is null || source.Package.SeesDefaultCharacter(e.DefaultCharacterId))
            .Concat(replacedEntries.Where(e => target is null || target.SeesDefaultCharacter(e.DefaultCharacterId)))
            .ToList();

        if (visibleUsages.Count > 0 && defaultCharacters is null)
        {
            return Conflict(new ConflictResponse("UsedInDefaultCharacters",
                "An ability involved in this move is used in one or more default characters. " +
                "Resend with '?defaultCharacters=Remove' or '?defaultCharacters=ReplaceWithMoved' to continue.",
                existing?.Id,
                DefaultCharacterUsages.ToUsages(visibleUsages)));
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
            ability.OwnerId = target is null ? userId : target.Package.OwnerId;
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

        if (await _access.Ability(id, userId) is not { } sourceAccess)
        {
            return NotFound();
        }

        var source = await _db.AbilityDefinitions
            .AsNoTracking()
            .Include(a => a.Attributes).ThenInclude(at => at.EnumOptions)
            .Include(a => a.Tags)
            .FirstOrDefaultAsync(a => a.Id == id);
        if (source is null)
        {
            return NotFound();
        }

        var (target, targetProblem) = await Target(request.PackageId, sourceAccess.Package, userId);
        if (targetProblem is not null)
        {
            return targetProblem;
        }

        var name = source.Name;
        var sameContainer = request.PackageId == source.PackageId;
        AbilityDefinition? existing = null;

        if (sameContainer)
        {
            // Copying next to the original: add "Copy" to the name.
            var taken = (await _db.AbilityDefinitions
                .Where(a => a.PackageId == request.PackageId && (request.PackageId != null || a.OwnerId == userId))
                .Select(a => a.Name).ToListAsync()).ToHashSet();
            name = CopyNaming.UniqueCopyName(source.Name, taken, FieldValidation.MaxLength<AbilityDefinition>(_db, nameof(AbilityDefinition.Name)));
        }
        else
        {
            var (clashing, clashProblem) = await Clash(target, name, Guid.Empty, replaceExisting);
            if (clashProblem is not null)
            {
                return clashProblem;
            }

            existing = clashing;
        }

        var replacedEntries = existing is null
            ? new List<DefaultCharacterAbility>()
            : await DefaultCharacterUsages.FindEntries(_db, existing.Id);
        var visibleUsages = replacedEntries.Where(e => target is null || target.SeesDefaultCharacter(e.DefaultCharacterId)).ToList();

        if (visibleUsages.Count > 0 && defaultCharacters is null)
        {
            return Conflict(new ConflictResponse("UsedInDefaultCharacters",
                "The ability to be replaced is used in one or more default characters. " +
                "Resend with '?defaultCharacters=Remove' or '?defaultCharacters=ReplaceWithMoved' to continue.",
                existing!.Id,
                DefaultCharacterUsages.ToUsages(visibleUsages)));
        }

        var copy = new AbilityDefinition
        {
            OwnerId = target is null ? userId : target.Package.OwnerId,
            AddedById = userId,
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
