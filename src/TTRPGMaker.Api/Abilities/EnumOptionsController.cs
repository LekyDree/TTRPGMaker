using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// CRUD for the valid options on an Enum-typed attribute. Nested under
/// the attribute's route, same ownership-checking pattern as
/// AttributesController: every endpoint walks attribute -> ability ->
/// owner to confirm the current user actually owns this chain before
/// touching anything.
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

        if (string.IsNullOrWhiteSpace(request.Value))
        {
            return BadRequest("Value is required.");
        }

        var option = new EnumOption
        {
            AttributeId = attributeId,
            Value = request.Value,
            DisplayOrder = request.DisplayOrder,
        };

        _db.EnumOptions.Add(option);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(List), new { attributeId }, EnumOptionResponse.From(option));
    }

    [HttpPut("{id}")]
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

        option.Value = request.Value;
        option.DisplayOrder = request.DisplayOrder;

        await _db.SaveChangesAsync();

        return EnumOptionResponse.From(option);
    }

    [HttpDelete("{id}")]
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

        _db.EnumOptions.Remove(option);
        await _db.SaveChangesAsync();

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
