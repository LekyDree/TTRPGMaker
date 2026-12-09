using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// CRUD for the valid options on an Enum-typed attribute. Every endpoint
/// walks attribute -> ability -> owner to confirm the current user owns
/// the chain. This controller also keeps the attribute's DefaultValue in
/// sync with its options: the first option added becomes the default,
/// renaming the default option renames the default, and deleting it
/// promotes the next option (or null if none remain).
///
/// Ordering is server-managed: new options are appended, deleting one
/// closes the gap, and PUT .../order sets a new order. Positions are always
/// exactly 1..n. An option only has one editable field (its value), so
/// there's no PATCH here - PUT already covers it.
/// </summary>
[ApiController]
[Route("api/attributes/{attributeId}/enum-options")]
[Authorize]
public class EnumOptionsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public EnumOptionsController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<List<EnumOptionResponse>>> List(Guid attributeId)
    {
        var attribute = await GetOwnedAttributeOrNull(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var options = await _db.EnumOptions
            .Where(o => o.AttributeId == attributeId)
            .OrderBy(o => o.DisplayOrder)
            .ThenBy(o => o.Id)
            .ToListAsync();

        return options.Select(EnumOptionResponse.From).ToList();
    }

    [HttpPost]
    public async Task<ActionResult<EnumOptionResponse>> Create(Guid attributeId, CreateEnumOptionRequest request)
    {
        var attribute = await GetOwnedAttributeOrNull(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        if (attribute.Type != AttributeType.Enum)
        {
            return BadRequest("Options can only be added to attributes of type Enum.");
        }

        if (string.IsNullOrWhiteSpace(request.Value))
        {
            return BadRequest("Value is required.");
        }

        var textError = FieldValidation.CheckText<EnumOption>(_db, nameof(EnumOption.Value), request.Value, "Value");
        if (textError is not null)
        {
            return BadRequest(textError);
        }

        var duplicate = await _db.EnumOptions.AnyAsync(o =>
            o.AttributeId == attributeId && o.Value.ToLower() == request.Value.ToLower());
        if (duplicate)
        {
            return Conflict($"This attribute already has an option '{request.Value}'.");
        }

        // Append to the end of the list.
        var lastPosition = await _db.EnumOptions
            .Where(o => o.AttributeId == attributeId)
            .MaxAsync(o => (int?)o.DisplayOrder) ?? 0;

        var option = new EnumOption
        {
            AttributeId = attributeId,
            Value = request.Value,
            DisplayOrder = lastPosition + 1,
        };

        _db.EnumOptions.Add(option);

        // First option becomes the default (unless a formula determines
        // the value, in which case there's no default to maintain).
        if (attribute.Formula is null && attribute.DefaultValue is null)
        {
            attribute.DefaultValue = option.Value;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound(); // The attribute was deleted by another request mid-way.
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return NotFound(); // Same: the attribute no longer exists.
        }

        return CreatedAtAction(nameof(List), new { attributeId }, EnumOptionResponse.From(option));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<EnumOptionResponse>> Update(Guid attributeId, Guid id, UpdateEnumOptionRequest request)
    {
        var attribute = await GetOwnedAttributeOrNull(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var option = await _db.EnumOptions.FirstOrDefaultAsync(o => o.Id == id && o.AttributeId == attributeId);
        if (option is null)
        {
            return NotFound();
        }

        if (string.IsNullOrWhiteSpace(request.Value))
        {
            return BadRequest("Value is required.");
        }

        var textError = FieldValidation.CheckText<EnumOption>(_db, nameof(EnumOption.Value), request.Value, "Value");
        if (textError is not null)
        {
            return BadRequest(textError);
        }

        var duplicate = await _db.EnumOptions.AnyAsync(o =>
            o.AttributeId == attributeId && o.Id != id && o.Value.ToLower() == request.Value.ToLower());
        if (duplicate)
        {
            return Conflict($"This attribute already has an option '{request.Value}'.");
        }

        // If this option is the current default, the default follows the rename.
        if (attribute.DefaultValue == option.Value)
        {
            attribute.DefaultValue = request.Value;
        }

        option.Value = request.Value;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound(); // Deleted by another request between loading it and saving.
        }

        return EnumOptionResponse.From(option);
    }

    /// <summary>
    /// Sets the order of the attribute's options. The body is the complete
    /// list of this attribute's option ids in the desired order, e.g.
    /// { "ids": ["...", "...", "..."] }.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<EnumOptionResponse>>> Reorder(Guid attributeId, ReorderRequest request)
    {
        var attribute = await GetOwnedAttributeOrNull(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var options = await _db.EnumOptions.Where(o => o.AttributeId == attributeId).ToListAsync();

        var error = OrderingHelper.TryReorder(options, request.Ids, o => o.Id, (o, position) => o.DisplayOrder = position);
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

        return options.OrderBy(o => o.DisplayOrder).Select(EnumOptionResponse.From).ToList();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid attributeId, Guid id)
    {
        var attribute = await GetOwnedAttributeOrNull(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var option = await _db.EnumOptions.FirstOrDefaultAsync(o => o.Id == id && o.AttributeId == attributeId);
        if (option is null)
        {
            return NotFound();
        }

        var wasDefault = attribute.DefaultValue == option.Value;

        _db.EnumOptions.Remove(option);

        // The options that remain, in order. Used both to close the gap in
        // positions and, if we just deleted the default, to promote the next one.
        var remaining = await _db.EnumOptions
            .Where(o => o.AttributeId == attributeId && o.Id != id)
            .OrderBy(o => o.DisplayOrder)
            .ThenBy(o => o.Id)
            .ToListAsync();

        OrderingHelper.Renumber(remaining, (o, position) => o.DisplayOrder = position);

        if (wasDefault)
        {
            attribute.DefaultValue = remaining.FirstOrDefault()?.Value;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request changed these rows first. If the option is already gone
            // (e.g. a double-click) the goal is met; otherwise the caller should retry.
            var stillExists = await _db.EnumOptions.AsNoTracking().AnyAsync(o => o.Id == id);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        return NoContent();
    }

    private async Task<AttributeDefinition?> GetOwnedAttributeOrNull(Guid attributeId)
    {
        var userId = User.RequireUserId();

        return await _db.AttributeDefinitions
            .Include(a => a.Ability)
            .FirstOrDefaultAsync(a => a.Id == attributeId && a.Ability.OwnerId == userId);
    }
}
