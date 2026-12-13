using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// Tags are a shared, global lookup table (not owned by any one user -
/// "Combat" is the same Tag row no matter whose ability uses it), so
/// unlike AbilitiesController this isn't scoped to "your" tags. Anyone
/// authenticated can search/create tags and attach them to their OWN
/// abilities (attach/detach endpoints still check ability ownership).
/// </summary>
[ApiController]
[Authorize]
public class TagsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public TagsController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// Autosuggest endpoint - returns existing tags matching the search
    /// text, for the "type to search, see existing matches" half of the
    /// AO3-style tag picker. Doesn't create anything.
    /// </summary>
    [HttpGet("api/tags")]
    public async Task<ActionResult<List<TagResponse>>> Search([FromQuery] string? search)
    {
        var searchError = FieldValidation.CheckNoNulls(search, "Search");
        if (searchError is not null)
        {
            return BadRequest(searchError);
        }

        var query = _db.Tags.AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var trimmed = search.Trim();
            query = query.Where(t => EF.Functions.ILike(t.Name, $"%{trimmed}%"));
        }

        var tags = await query.OrderBy(t => t.Name).Take(20).ToListAsync();
        return tags.Select(TagResponse.From).ToList();
    }

    /// <summary>
    /// The "confirm creation" step of the AO3-style flow: the frontend
    /// calls this once the user has explicitly confirmed they want to
    /// create a tag that didn't show up in Search results. Names are
    /// normalized first (trimmed, whitespace collapsed, lowercased - see
    /// TagNames), so "MAGIC" and "magic" are the same tag. This is a safe
    /// "get or create": if the tag already exists, including because
    /// someone else created it a moment ago, the existing one is returned.
    /// </summary>
    [HttpPost("api/tags")]
    public async Task<ActionResult<TagResponse>> Create(CreateTagRequest request)
    {
        var name = TagNames.Normalize(request.Name);

        if (name.Length == 0)
        {
            return BadRequest("Name is required.");
        }

        var textError = FieldValidation.CheckText<Tag>(_db, nameof(Tag.Name), name, "Tag name");
        if (textError is not null)
        {
            return BadRequest(textError);
        }

        var existing = await _db.Tags.FirstOrDefaultAsync(t => t.Name == name);
        if (existing is not null)
        {
            return TagResponse.From(existing);
        }

        var tag = new Tag { Name = name };
        _db.Tags.Add(tag);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Two requests tried to create the same tag at the same moment
            // and the other one won (the unique index on Name rejected ours).
            // Forget our failed insert and return the winner's tag instead.
            _db.Entry(tag).State = EntityState.Detached;

            existing = await _db.Tags.FirstOrDefaultAsync(t => t.Name == name);
            if (existing is null)
            {
                throw; // Not a duplicate - a genuine failure, so don't hide it.
            }

            return TagResponse.From(existing);
        }

        return TagResponse.From(tag);
    }

    [HttpPost("api/abilities/{abilityId}/tags/{tagId}")]
    public async Task<IActionResult> AttachToAbility(Guid abilityId, Guid tagId)
    {
        var ability = await GetOwnedAbilityOrNull(abilityId);
        if (ability is null)
        {
            return NotFound("Ability not found.");
        }

        var tagExists = await _db.Tags.AnyAsync(t => t.Id == tagId);
        if (!tagExists)
        {
            return NotFound("Tag not found.");
        }

        var alreadyAttached = await _db.AbilityDefinitionTags
            .AnyAsync(t => t.AbilityDefinitionId == abilityId && t.TagId == tagId);

        if (!alreadyAttached)
        {
            _db.AbilityDefinitionTags.Add(new AbilityDefinitionTag { AbilityDefinitionId = abilityId, TagId = tagId });

            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateException ex) when (ex.IsUniqueViolation())
            {
                // An identical request attached it first - the goal is met.
            }
            catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
            {
                return NotFound("The ability or tag no longer exists.");
            }
        }

        return NoContent();
    }

    [HttpDelete("api/abilities/{abilityId}/tags/{tagId}")]
    public async Task<IActionResult> DetachFromAbility(Guid abilityId, Guid tagId)
    {
        var ability = await GetOwnedAbilityOrNull(abilityId);
        if (ability is null)
        {
            return NotFound("Ability not found.");
        }

        var link = await _db.AbilityDefinitionTags
            .FirstOrDefaultAsync(t => t.AbilityDefinitionId == abilityId && t.TagId == tagId);

        if (link is not null)
        {
            _db.AbilityDefinitionTags.Remove(link);

            try
            {
                await _db.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                // Already detached by another request (e.g. a double-click) - the goal is met.
            }
        }

        return NoContent();
    }

    /// <summary>
    /// Deletes a Tag outright (e.g. an unused-tag cleanup action) - blocked
    /// by the database (Restrict) if any ability still references it. We
    /// check up front to give a clear error rather than a raw 500.
    /// </summary>
    [HttpDelete("api/tags/{id}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var tag = await _db.Tags.FirstOrDefaultAsync(t => t.Id == id);
        if (tag is null)
        {
            return NotFound();
        }

        var inUse = await _db.AbilityDefinitionTags.AnyAsync(t => t.TagId == id)
            || await _db.PostingTags.AnyAsync(t => t.TagId == id);
        if (inUse)
        {
            return Conflict("This tag is still used by at least one ability or posting and can't be deleted.");
        }

        _db.Tags.Remove(tag);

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
            // An ability picked this tag up between our check above and the delete.
            return Conflict("This tag is still used by at least one ability or posting and can't be deleted.");
        }

        return NoContent();
    }

    private async Task<AbilityDefinition?> GetOwnedAbilityOrNull(Guid abilityId)
    {
        var userId = User.RequireUserId();
        return await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.Id == abilityId && a.OwnerId == userId);
    }
}
