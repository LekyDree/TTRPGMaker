using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Characters;

/// <summary>
/// The categories on a character's sheet. A character can have none. Names
/// are unique within a character (case-sensitive). Deleting a category
/// deletes the abilities in it. A category only has a name, so there's no
/// PATCH: PUT covers it.
/// </summary>
[ApiController]
[Route("api/characters/{characterId:guid}/categories")]
[Authorize]
public class CharacterCategoriesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly CharacterResolution _resolution;

    public CharacterCategoriesController(TTRPGMakerDbContext db, CharacterResolution resolution)
    {
        _db = db;
        _resolution = resolution;
    }

    /// <summary>The character's categories in order, each with its abilities.</summary>
    [HttpGet]
    public async Task<ActionResult<List<CharacterCategoryResponse>>> List(Guid characterId)
    {
        var sheet = await CharacterQueries.LoadSheet(_db, User.RequireUserId(), characterId);
        return sheet is null ? NotFound() : sheet.Categories;
    }

    [HttpGet("{categoryId:guid}")]
    public async Task<ActionResult<CharacterCategoryResponse>> Get(Guid characterId, Guid categoryId)
    {
        var sheet = await CharacterQueries.LoadSheet(_db, User.RequireUserId(), characterId);
        var category = sheet?.Categories.FirstOrDefault(c => c.Id == categoryId);
        return category is null ? NotFound() : category;
    }

    [HttpPost]
    public async Task<ActionResult<CharacterCategoryResponse>> Create(Guid characterId, CreateCharacterCategoryRequest request)
    {
        var error = Validate(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (!await CharacterQueries.IsOwned(_db, User.RequireUserId(), characterId))
        {
            return NotFound();
        }

        if (await _db.CharacterCategories.AnyAsync(c => c.CharacterId == characterId && c.Name == request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        var lastPosition = await _db.CharacterCategories
            .Where(c => c.CharacterId == characterId)
            .MaxAsync(c => (int?)c.DisplayOrder) ?? 0;

        var category = new CharacterCategory
        {
            CharacterId = characterId,
            Name = request.Name,
            DisplayOrder = lastPosition + 1,
        };
        _db.CharacterCategories.Add(category);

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
            return NotFound(); // The character was deleted mid-way.
        }

        return CreatedAtAction(nameof(Get), new { characterId, categoryId = category.Id },
            new CharacterCategoryResponse(category.Id, category.Name, category.DisplayOrder, new()));
    }

    /// <summary>Renames the category.</summary>
    [HttpPut("{categoryId:guid}")]
    public async Task<ActionResult<CharacterCategoryResponse>> Update(Guid characterId, Guid categoryId, UpdateCharacterCategoryRequest request)
    {
        var error = Validate(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        var category = await FindOwnedCategory(characterId, categoryId);
        if (category is null)
        {
            return NotFound();
        }

        if (request.Name != category.Name &&
            await _db.CharacterCategories.AnyAsync(c => c.CharacterId == characterId && c.Name == request.Name && c.Id != categoryId))
        {
            return Conflict(NameTaken(request.Name));
        }

        category.Name = request.Name;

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
            return Conflict(NameTaken(request.Name));
        }

        return await Get(characterId, categoryId);
    }

    /// <summary>
    /// Sets the order of the character's categories. The body is the complete
    /// list of its category ids in the desired order: { "ids": [...] }.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<CharacterCategoryResponse>>> Reorder(Guid characterId, ReorderRequest request)
    {
        if (!await CharacterQueries.IsOwned(_db, User.RequireUserId(), characterId))
        {
            return NotFound();
        }

        var categories = await _db.CharacterCategories.Where(c => c.CharacterId == characterId).ToListAsync();

        var error = OrderingHelper.TryReorder(categories, request.Ids, c => c.Id, (c, position) => c.DisplayOrder = position);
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

        return await List(characterId);
    }

    /// <summary>Deletes the category and the abilities in it.</summary>
    [HttpDelete("{categoryId:guid}")]
    public async Task<IActionResult> Delete(Guid characterId, Guid categoryId)
    {
        var category = await FindOwnedCategory(characterId, categoryId);
        if (category is null)
        {
            return NotFound();
        }

        // The database cascades the delete to the category's abilities.
        _db.CharacterCategories.Remove(category);

        var remaining = await _db.CharacterCategories
            .Where(c => c.CharacterId == characterId && c.Id != categoryId)
            .OrderBy(c => c.DisplayOrder)
            .ThenBy(c => c.Id)
            .ToListAsync();
        OrderingHelper.Renumber(remaining, (c, position) => c.DisplayOrder = position);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var stillExists = await _db.CharacterCategories.AsNoTracking().AnyAsync(c => c.Id == categoryId);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        // Abilities went with the category, so formulas that used them change.
        await _resolution.RecomputeAsync(characterId);
        return NoContent();
    }

    private Task<CharacterCategory?> FindOwnedCategory(Guid characterId, Guid categoryId)
    {
        var userId = User.RequireUserId();
        return _db.CharacterCategories.FirstOrDefaultAsync(c =>
            c.Id == categoryId && c.CharacterId == characterId && c.Character.OwnerId == userId);
    }

    private static ConflictResponse NameTaken(string name) =>
        new("NameConflict", $"This character already has a category named '{name}'.");

    private string? Validate(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        return FieldValidation.CheckText<CharacterCategory>(_db, nameof(CharacterCategory.Name), name, "Name");
    }
}
