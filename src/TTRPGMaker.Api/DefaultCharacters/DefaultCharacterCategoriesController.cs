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
/// The categories of a default-character template. A template can have
/// none. Names are unique within a template (case-sensitive). Deleting a
/// category removes the ability entries in it from the template (the
/// abilities themselves stay in the package). A category only has a name,
/// so there's no PATCH: PUT covers it.
/// </summary>
[ApiController]
[Route("api/default-characters/{defaultCharacterId:guid}/categories")]
[Authorize]
public class DefaultCharacterCategoriesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ContentAccess _access;

    public DefaultCharacterCategoriesController(TTRPGMakerDbContext db, ContentAccess access)
    {
        _db = db;
        _access = access;
    }

    /// <summary>The template's categories in order, each with its abilities.</summary>
    [HttpGet]
    public async Task<ActionResult<List<DefaultCharacterCategoryResponse>>> List(Guid defaultCharacterId)
    {
        var response = await DefaultCharacterQueries.LoadResponse(_db, _access, User.RequireUserId(), defaultCharacterId);
        return response is null ? NotFound() : response.Categories;
    }

    [HttpGet("{categoryId:guid}")]
    public async Task<ActionResult<DefaultCharacterCategoryResponse>> Get(Guid defaultCharacterId, Guid categoryId)
    {
        var response = await DefaultCharacterQueries.LoadResponse(_db, _access, User.RequireUserId(), defaultCharacterId);
        var category = response?.Categories.FirstOrDefault(c => c.Id == categoryId);
        return category is null ? NotFound() : category;
    }

    [HttpPost]
    public async Task<ActionResult<DefaultCharacterCategoryResponse>> Create(Guid defaultCharacterId, CreateDefaultCharacterCategoryRequest request)
    {
        var error = Validate(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (await _access.CheckDefaultCharacter(defaultCharacterId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        if (await _db.DefaultCharacterCategories.AnyAsync(c => c.DefaultCharacterId == defaultCharacterId && c.Name == request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        var lastPosition = await _db.DefaultCharacterCategories
            .Where(c => c.DefaultCharacterId == defaultCharacterId)
            .MaxAsync(c => (int?)c.DisplayOrder) ?? 0;

        var category = new DefaultCharacterCategory
        {
            DefaultCharacterId = defaultCharacterId,
            Name = request.Name,
            DisplayOrder = lastPosition + 1,
        };
        _db.DefaultCharacterCategories.Add(category);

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
            return NotFound(); // The template was deleted mid-way.
        }

        return CreatedAtAction(nameof(Get), new { defaultCharacterId, categoryId = category.Id },
            new DefaultCharacterCategoryResponse(category.Id, category.Name, category.DisplayOrder, new()));
    }

    /// <summary>Renames the category.</summary>
    [HttpPut("{categoryId:guid}")]
    public async Task<ActionResult<DefaultCharacterCategoryResponse>> Update(Guid defaultCharacterId, Guid categoryId, UpdateDefaultCharacterCategoryRequest request)
    {
        var error = Validate(request.Name);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (await _access.CheckDefaultCharacter(defaultCharacterId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var category = await FindCategory(defaultCharacterId, categoryId);
        if (category is null)
        {
            return NotFound();
        }

        if (request.Name != category.Name &&
            await _db.DefaultCharacterCategories.AnyAsync(c =>
                c.DefaultCharacterId == defaultCharacterId && c.Name == request.Name && c.Id != categoryId))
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

        return await Get(defaultCharacterId, categoryId);
    }

    /// <summary>
    /// Sets the order of the template's categories. The body is the complete
    /// list of its category ids in the desired order: { "ids": [...] }.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<DefaultCharacterCategoryResponse>>> Reorder(Guid defaultCharacterId, ReorderRequest request)
    {
        if (await _access.CheckDefaultCharacter(defaultCharacterId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var categories = await _db.DefaultCharacterCategories.Where(c => c.DefaultCharacterId == defaultCharacterId).ToListAsync();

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

        return await List(defaultCharacterId);
    }

    /// <summary>Deletes the category and removes the abilities in it from the template.</summary>
    [HttpDelete("{categoryId:guid}")]
    public async Task<IActionResult> Delete(Guid defaultCharacterId, Guid categoryId)
    {
        if (await _access.CheckDefaultCharacter(defaultCharacterId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var category = await FindCategory(defaultCharacterId, categoryId);
        if (category is null)
        {
            return NotFound();
        }

        // The database cascades the delete to the category's entries.
        _db.DefaultCharacterCategories.Remove(category);

        var remaining = await _db.DefaultCharacterCategories
            .Where(c => c.DefaultCharacterId == defaultCharacterId && c.Id != categoryId)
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
            var stillExists = await _db.DefaultCharacterCategories.AsNoTracking().AnyAsync(c => c.Id == categoryId);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        return NoContent();
    }

    /// <summary>The category (tracked). Check access to the template first.</summary>
    private Task<DefaultCharacterCategory?> FindCategory(Guid defaultCharacterId, Guid categoryId) =>
        _db.DefaultCharacterCategories.FirstOrDefaultAsync(c => c.Id == categoryId && c.DefaultCharacterId == defaultCharacterId);

    private static ConflictResponse NameTaken(string name) =>
        new("NameConflict", $"This default character already has a category named '{name}'.");

    private string? Validate(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        return FieldValidation.CheckText<DefaultCharacterCategory>(_db, nameof(DefaultCharacterCategory.Name), name, "Name");
    }
}
