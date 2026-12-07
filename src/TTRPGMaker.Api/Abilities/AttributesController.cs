using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// CRUD for the attributes belonging to one ability. Nested under the
/// ability's own route (/api/abilities/{abilityId}/attributes) since an
/// attribute only ever makes sense in the context of its owning ability -
/// every endpoint here re-checks that the ability exists AND belongs to
/// the current user before touching its attributes, so there's no way to
/// reach another user's data by guessing an attribute id.
/// </summary>
[ApiController]
[Route("api/abilities/{abilityId}/attributes")]
[Authorize]
public class AttributesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;

    public AttributesController(TTRPGMakerDbContext db)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<ActionResult<List<AttributeResponse>>> List(Guid abilityId)
    {
        var ability = await GetOwnedAbilityOrNull(abilityId);
        if (ability is null)
        {
            return NotFound();
        }

        var attributes = await _db.AttributeDefinitions
            .Include(a => a.EnumOptions)
            .Where(a => a.AbilityId == abilityId)
            .OrderBy(a => a.DisplayOrder)
            .ToListAsync();

        return attributes.Select(AttributeResponse.From).ToList();
    }

    [HttpGet("{attributeId}")]
    public async Task<ActionResult<AttributeResponse>> Get(Guid abilityId, Guid attributeId)
    {
        var ability = await GetOwnedAbilityOrNull(abilityId);
        if (ability is null)
        {
            return NotFound();
        }

        var attribute = await _db.AttributeDefinitions
            .Include(a => a.EnumOptions)
            .FirstOrDefaultAsync(a => a.Id == attributeId && a.AbilityId == abilityId);

        if (attribute is null)
        {
            return NotFound();
        }

        return AttributeResponse.From(attribute);
    }

    [HttpPost]
    public async Task<ActionResult<AttributeResponse>> Create(Guid abilityId, CreateAttributeRequest request)
    {
        var ability = await GetOwnedAbilityOrNull(abilityId);
        if (ability is null)
        {
            return NotFound();
        }

        var validationError = ValidateRequest(request.Name, request.Formula);
        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        if (request.Type == AttributeType.Enum && request.Formula is null && request.DefaultValue is not null)
        {
            return BadRequest("An Enum attribute can't have a default value until it has options. Add options first; the first one becomes the default.");
        }

        var nameTaken = await _db.AttributeDefinitions.AnyAsync(a => a.AbilityId == abilityId && a.Name == request.Name);
        if (nameTaken)
        {
            return Conflict($"This ability already has an attribute named '{request.Name}'.");
        }

        var attribute = new AttributeDefinition
        {
            AbilityId = abilityId,
            Name = request.Name,
            Type = request.Type,
            DefaultValue = request.Formula is null ? request.DefaultValue : null,
            Formula = request.Formula,
            IsDisplayedInCard = request.IsDisplayedInCard,
            DisplayOrder = request.DisplayOrder,
        };

        _db.AttributeDefinitions.Add(attribute);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(Get), new { abilityId, attributeId = attribute.Id }, AttributeResponse.From(attribute));
    }

    [HttpPut("{attributeId}")]
    public async Task<ActionResult<AttributeResponse>> Update(Guid abilityId, Guid attributeId, UpdateAttributeRequest request)
    {
        var ability = await GetOwnedAbilityOrNull(abilityId);
        if (ability is null)
        {
            return NotFound();
        }

        var attribute = await _db.AttributeDefinitions
            .Include(a => a.EnumOptions)
            .FirstOrDefaultAsync(a => a.Id == attributeId && a.AbilityId == abilityId);

        if (attribute is null)
        {
            return NotFound();
        }

        var validationError = ValidateRequest(request.Name, request.Formula);
        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        var nameTaken = await _db.AttributeDefinitions
            .AnyAsync(a => a.AbilityId == abilityId && a.Name == request.Name && a.Id != attributeId);
        if (nameTaken)
        {
            return Conflict($"This ability already has an attribute named '{request.Name}'.");
        }

        // A formula fully determines the attribute's value when present, so
        // DefaultValue only applies when there's no formula.
        var newDefault = request.Formula is null ? request.DefaultValue : null;

        if (request.Type == AttributeType.Enum && request.Formula is null)
        {
            var options = attribute.EnumOptions.OrderBy(o => o.DisplayOrder).ToList();

            if (newDefault is null)
            {
                // An Enum with options always has a default; fall back to the first.
                newDefault = options.FirstOrDefault()?.Value;
            }
            else if (!options.Any(o => o.Value == newDefault))
            {
                return BadRequest($"'{newDefault}' isn't one of this attribute's options.");
            }
        }

        // Changing away from Enum removes its options.
        if (attribute.Type == AttributeType.Enum && request.Type != AttributeType.Enum)
        {
            _db.EnumOptions.RemoveRange(attribute.EnumOptions.ToList());
        }

        attribute.Name = request.Name;
        attribute.Type = request.Type;
        attribute.DefaultValue = newDefault;
        attribute.Formula = request.Formula;
        attribute.IsDisplayedInCard = request.IsDisplayedInCard;
        attribute.DisplayOrder = request.DisplayOrder;

        await _db.SaveChangesAsync();

        return AttributeResponse.From(attribute);
    }

    [HttpDelete("{attributeId}")]
    public async Task<IActionResult> Delete(Guid abilityId, Guid attributeId)
    {
        var ability = await GetOwnedAbilityOrNull(abilityId);
        if (ability is null)
        {
            return NotFound();
        }

        var attribute = await _db.AttributeDefinitions.FirstOrDefaultAsync(a => a.Id == attributeId && a.AbilityId == abilityId);
        if (attribute is null)
        {
            return NotFound();
        }

        _db.AttributeDefinitions.Remove(attribute);
        await _db.SaveChangesAsync();

        return NoContent();
    }

    private async Task<AbilityDefinition?> GetOwnedAbilityOrNull(Guid abilityId)
    {
        var userId = User.RequireUserId();
        return await _db.AbilityDefinitions.FirstOrDefaultAsync(a => a.Id == abilityId && a.OwnerId == userId);
    }

    /// <summary>
    /// Shared validation for create/update: required name, and if a
    /// formula is present, it must parse. (DefaultValue has no format to
    /// validate here - it's a free-text field whose interpretation depends
    /// on Type, and type-specific value validation is left for later
    /// rather than duplicating the formula engine's type-checking here.)
    /// </summary>
    private static string? ValidateRequest(string name, string? formula)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        if (!string.IsNullOrWhiteSpace(formula))
        {
            var formulaError = FormulaValidator.Validate(formula);
            if (formulaError is not null)
            {
                return $"Formula error: {formulaError}";
            }
        }

        return null;
    }
}
