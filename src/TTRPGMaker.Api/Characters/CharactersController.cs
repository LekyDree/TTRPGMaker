using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Characters;

/// <summary>
/// The current user's characters. A character is created either from one of
/// a package's default-character templates (copying its categories and
/// abilities) or standalone, with no package. Character names don't have to
/// be unique.
/// </summary>
[ApiController]
[Route("api/characters")]
[Authorize]
public class CharactersController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly CharacterResolution _resolution;

    public CharactersController(TTRPGMakerDbContext db, CharacterResolution resolution)
    {
        _db = db;
        _resolution = resolution;
    }

    /// <summary>Your characters, by name. ?packageId= limits it to characters made from that package.</summary>
    [HttpGet]
    public async Task<ActionResult<List<CharacterSummary>>> List([FromQuery] Guid? packageId = null)
    {
        var userId = User.RequireUserId();

        var query = _db.Characters.Where(c => c.OwnerId == userId);
        if (packageId is not null)
        {
            query = query.Where(c => c.PackageId == packageId);
        }

        return await query
            .OrderBy(c => c.Name)
            .ThenBy(c => c.CreatedAt)
            .Select(c => new CharacterSummary(
                c.Id, c.Name, c.PackageId, c.DefaultCharacterId, c.CreatedAt, c.UpdatedAt,
                c.Categories.Count, c.Abilities.Count))
            .ToListAsync();
    }

    /// <summary>The whole sheet: categories with their abilities, then the uncategorized abilities.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<CharacterResponse>> Get(Guid id)
    {
        var sheet = await CharacterQueries.LoadSheet(_db, User.RequireUserId(), id);
        return sheet is null ? NotFound() : sheet;
    }

    [HttpPost]
    public async Task<ActionResult<CharacterResponse>> Create(CreateCharacterRequest request)
    {
        var error = ValidateName(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();
        var character = new Character { OwnerId = userId, Name = request.Name };

        if (request.DefaultCharacterId is { } templateId)
        {
            var template = await _db.DefaultCharacters
                .AsNoTracking()
                .Include(d => d.Categories)
                .Include(d => d.Abilities).ThenInclude(e => e.Ability).ThenInclude(a => a.Attributes).ThenInclude(at => at.EnumOptions)
                .AsSplitQuery()
                .FirstOrDefaultAsync(d => d.Id == templateId && d.Package.OwnerId == userId && d.Package.GroupId == null);
            if (template is null)
            {
                return BadRequest("That default character doesn't exist.");
            }

            character.PackageId = template.PackageId;
            character.DefaultCharacterId = template.Id;

            // Copy the categories, keeping their order.
            var categories = new Dictionary<Guid, CharacterCategory>();
            foreach (var source in template.Categories)
            {
                var category = new CharacterCategory { Character = character, Name = source.Name, DisplayOrder = source.DisplayOrder };
                categories[source.Id] = category;
                character.Categories.Add(category);
            }

            // Snapshot each starting ability into its category (or uncategorized), keeping its position.
            foreach (var entry in template.Abilities)
            {
                var instance = CharacterQueries.Snapshot(entry.Ability, entry.Ability.Name, entry.DisplayOrder);
                instance.Character = character;
                if (entry.CategoryId is { } categoryId)
                {
                    instance.Category = categories[categoryId];
                }

                character.Abilities.Add(instance);
            }
        }

        _db.Characters.Add(character);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            // The template's package or one of its abilities was deleted mid-way.
            return Conflict(new ConflictResponse("Changed", "The default character changed while the character was being created. Please try again."));
        }

        if (character.Abilities.Count > 0)
        {
            await _resolution.RecomputeAsync(character.Id);
        }

        var sheet = await CharacterQueries.LoadSheet(_db, userId, character.Id);
        return CreatedAtAction(nameof(Get), new { id = character.Id }, sheet);
    }

    /// <summary>Renames the character. (Its package and template can't change.)</summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<CharacterResponse>> Update(Guid id, UpdateCharacterRequest request)
    {
        var error = ValidateName(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var userId = User.RequireUserId();
        var character = await _db.Characters.FirstOrDefaultAsync(c => c.Id == id && c.OwnerId == userId);
        if (character is null)
        {
            return NotFound();
        }

        character.Name = request.Name;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound(); // Deleted by another request.
        }

        var sheet = await CharacterQueries.LoadSheet(_db, userId, id);
        return sheet is null ? NotFound() : sheet;
    }

    /// <summary>Deletes the character with its categories and abilities. The definitions it copied are untouched.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var userId = User.RequireUserId();
        var character = await _db.Characters.FirstOrDefaultAsync(c => c.Id == id && c.OwnerId == userId);
        if (character is null)
        {
            return NotFound();
        }

        _db.Characters.Remove(character);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Already deleted - the goal is met.
        }

        return NoContent();
    }

    private string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        return FieldValidation.CheckText<Character>(_db, nameof(Character.Name), name, "Name");
    }
}
