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
/// The options of an Enum attribute on a character's ability, editable
/// independently of the definition they were copied from. Keeps the
/// attribute's current value in sync, the same way definition options keep
/// the default in sync: the first option added becomes the value, renaming
/// the selected option renames the value, and deleting it selects the next
/// option (or nothing if none remain). Option values are unique per attribute,
/// ignoring case. Ordering is server-managed.
/// </summary>
[ApiController]
[Route("api/attribute-instances/{attributeId:guid}/enum-options")]
[Authorize]
public class EnumInstanceOptionsController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly CharacterResolution _resolution;

    public EnumInstanceOptionsController(TTRPGMakerDbContext db, CharacterResolution resolution)
    {
        _db = db;
        _resolution = resolution;
    }

    [HttpGet]
    public async Task<ActionResult<List<EnumInstanceOptionResponse>>> List(Guid attributeId)
    {
        if (await GetOwnedAttribute(attributeId) is null)
        {
            return NotFound();
        }

        var options = await _db.EnumInstanceOptions
            .Where(o => o.AttributeInstanceId == attributeId)
            .OrderBy(o => o.DisplayOrder)
            .ThenBy(o => o.Id)
            .ToListAsync();

        return options.Select(EnumInstanceOptionResponse.From).ToList();
    }

    [HttpPost]
    public async Task<ActionResult<EnumInstanceOptionResponse>> Create(Guid attributeId, CreateEnumInstanceOptionRequest request)
    {
        var attribute = await GetOwnedAttribute(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        if (attribute.Type != AttributeType.Enum)
        {
            return BadRequest("Options can only be added to attributes of type Enum.");
        }

        var error = Validate(request.Value);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (await _db.EnumInstanceOptions.AnyAsync(o => o.AttributeInstanceId == attributeId && o.Value.ToLower() == request.Value.ToLower()))
        {
            return Conflict($"This attribute already has an option '{request.Value}'.");
        }

        var lastPosition = await _db.EnumInstanceOptions
            .Where(o => o.AttributeInstanceId == attributeId)
            .MaxAsync(o => (int?)o.DisplayOrder) ?? 0;

        var option = new EnumInstanceOption
        {
            AttributeInstanceId = attributeId,
            Value = request.Value,
            DisplayOrder = lastPosition + 1,
        };
        _db.EnumInstanceOptions.Add(option);

        // The first option becomes the value (unless a formula determines it).
        if (attribute.Formula is null && attribute.Value is null)
        {
            attribute.Value = option.Value;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound(); // The attribute was deleted mid-way.
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return NotFound();
        }

        // The value may have changed (first option), and enum formulas are checked against the options.
        await _resolution.RecomputeAsync(attribute.AbilityInstance.CharacterId);
        return CreatedAtAction(nameof(List), new { attributeId }, EnumInstanceOptionResponse.From(option));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<EnumInstanceOptionResponse>> Update(Guid attributeId, Guid id, UpdateEnumInstanceOptionRequest request)
    {
        var attribute = await GetOwnedAttribute(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var option = await _db.EnumInstanceOptions.FirstOrDefaultAsync(o => o.Id == id && o.AttributeInstanceId == attributeId);
        if (option is null)
        {
            return NotFound();
        }

        var error = Validate(request.Value);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (await _db.EnumInstanceOptions.AnyAsync(o =>
                o.AttributeInstanceId == attributeId && o.Id != id && o.Value.ToLower() == request.Value.ToLower()))
        {
            return Conflict($"This attribute already has an option '{request.Value}'.");
        }

        // If this option is the selected value, the value follows the rename.
        if (attribute.Formula is null && attribute.Value == option.Value)
        {
            attribute.Value = request.Value;
        }

        option.Value = request.Value;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return NotFound(); // Deleted by another request.
        }

        await _resolution.RecomputeAsync(attribute.AbilityInstance.CharacterId);
        return EnumInstanceOptionResponse.From(option);
    }

    /// <summary>
    /// Sets the order of the attribute's options. The body is the complete list
    /// of its option ids in the desired order: { "ids": [...] }.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<EnumInstanceOptionResponse>>> Reorder(Guid attributeId, ReorderRequest request)
    {
        if (await GetOwnedAttribute(attributeId) is null)
        {
            return NotFound();
        }

        var options = await _db.EnumInstanceOptions.Where(o => o.AttributeInstanceId == attributeId).ToListAsync();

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

        return options.OrderBy(o => o.DisplayOrder).Select(EnumInstanceOptionResponse.From).ToList();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid attributeId, Guid id)
    {
        var attribute = await GetOwnedAttribute(attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var option = await _db.EnumInstanceOptions.FirstOrDefaultAsync(o => o.Id == id && o.AttributeInstanceId == attributeId);
        if (option is null)
        {
            return NotFound();
        }

        var wasSelected = attribute.Formula is null && attribute.Value == option.Value;

        _db.EnumInstanceOptions.Remove(option);

        var remaining = await _db.EnumInstanceOptions
            .Where(o => o.AttributeInstanceId == attributeId && o.Id != id)
            .OrderBy(o => o.DisplayOrder)
            .ThenBy(o => o.Id)
            .ToListAsync();
        OrderingHelper.Renumber(remaining, (o, position) => o.DisplayOrder = position);

        if (wasSelected)
        {
            attribute.Value = remaining.FirstOrDefault()?.Value;
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var stillExists = await _db.EnumInstanceOptions.AsNoTracking().AnyAsync(o => o.Id == id);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        await _resolution.RecomputeAsync(attribute.AbilityInstance.CharacterId);
        return NoContent();
    }

    private Task<AttributeInstance?> GetOwnedAttribute(Guid attributeId)
    {
        var userId = User.RequireUserId();
        return _db.AttributeInstances
            .Include(a => a.AbilityInstance)
            .FirstOrDefaultAsync(a => a.Id == attributeId && a.AbilityInstance.Character.OwnerId == userId);
    }

    private string? Validate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Value is required.";
        }

        return FieldValidation.CheckText<EnumInstanceOption>(_db, nameof(EnumInstanceOption.Value), value, "Value");
    }
}
