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
/// Setting a plain attribute's value on a character. This is the only way a
/// value changes directly; formulas that depend on it, directly or
/// indirectly, are recomputed in the same request, and the response lists
/// everything that changed so the frontend can update just those cells.
/// </summary>
[ApiController]
[Route("api/attribute-instances/{attributeId:guid}/value")]
[Authorize]
public class AttributeValuesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly CharacterResolution _resolution;

    public AttributeValuesController(TTRPGMakerDbContext db, CharacterResolution resolution)
    {
        _db = db;
        _resolution = resolution;
    }

    /// <summary>
    /// Sets the value: { "value": "..." }. Number and Boolean values are
    /// normalized like defaults ("+5" becomes "5", blank becomes "0" / "false"),
    /// an Enum value must be one of the attribute's options, and a formula
    /// attribute's value can't be set. Returns every attribute whose value or
    /// formula error changed, this one included.
    /// </summary>
    [HttpPut]
    public async Task<ActionResult<List<AttributeValueChange>>> Set(Guid attributeId, SetAttributeValueRequest request)
    {
        var userId = User.RequireUserId();
        var attribute = await _db.AttributeInstances
            .AsNoTracking()
            .Include(a => a.EnumOptions)
            .Include(a => a.AbilityInstance)
            .FirstOrDefaultAsync(a => a.Id == attributeId && a.AbilityInstance.Character.OwnerId == userId);
        if (attribute is null)
        {
            return NotFound();
        }

        if (attribute.Formula is not null)
        {
            return BadRequest("This attribute's value comes from its formula, so it can't be set directly. Remove the formula first.");
        }

        var textError = FieldValidation.CheckText<AttributeInstance>(_db, nameof(AttributeInstance.Value), request.Value, "Value");
        if (textError is not null)
        {
            return BadRequest(textError);
        }

        string? value;
        if (attribute.Type == AttributeType.Enum)
        {
            var options = attribute.EnumOptions.Select(o => o.Value).ToList();
            if (options.Count == 0)
            {
                return BadRequest("This attribute has no options yet. Add an option first.");
            }

            if (request.Value is null || !options.Contains(request.Value))
            {
                return BadRequest($"'{request.Value}' isn't one of this attribute's options ({string.Join(", ", options)}).");
            }

            value = request.Value;
        }
        else if (!AttributeValueRules.TryNormalizeValue(attribute.Type, request.Value, out value, out var valueError))
        {
            return BadRequest(valueError);
        }

        try
        {
            var changes = await _resolution.SetValueAsync(attribute.AbilityInstance.CharacterId, attributeId, value);
            return changes is null ? NotFound() : changes;
        }
        catch (ResolutionConflictException)
        {
            return Conflict(new ConflictResponse("Changed", "The character kept changing while saving the value. Please try again."));
        }
    }
}
