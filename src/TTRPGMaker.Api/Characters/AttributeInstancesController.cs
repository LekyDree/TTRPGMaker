using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Abilities;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;
using TTRPGMaker.Formulas;

namespace TTRPGMaker.Api.Characters;

/// <summary>
/// The attributes of an ability on a character. Every part of the shape can
/// be changed (name, description, type, formula, shown-in-card), mirroring
/// definition attributes. The value itself isn't edited here - that's the
/// resolution service's /resolve endpoint. Instead:
/// <list type="bullet">
/// <item>A formula attribute has no stored value until the resolution service computes one.</item>
/// <item>A plain attribute starts at its type's blank value, and falls back to it
/// when its type changes or its formula is removed ("0", "false", empty, or the
/// first enum option).</item>
/// </list>
/// Changing the type away from Enum deletes its options. Ordering is
/// server-managed, like definition attributes.
/// </summary>
[ApiController]
[Route("api/ability-instances/{abilityInstanceId:guid}/attributes")]
[Authorize]
public class AttributeInstancesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly CharacterResolution _resolution;

    public AttributeInstancesController(TTRPGMakerDbContext db, CharacterResolution resolution)
    {
        _db = db;
        _resolution = resolution;
    }

    [HttpGet]
    public async Task<ActionResult<List<AttributeInstanceResponse>>> List(Guid abilityInstanceId)
    {
        if (!await IsAbilityOwned(abilityInstanceId))
        {
            return NotFound();
        }

        var attributes = await _db.AttributeInstances
            .Include(a => a.EnumOptions)
            .Where(a => a.AbilityInstanceId == abilityInstanceId)
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.Id)
            .ToListAsync();

        return attributes.Select(AttributeInstanceResponse.From).ToList();
    }

    [HttpGet("{attributeId:guid}")]
    public async Task<ActionResult<AttributeInstanceResponse>> Get(Guid abilityInstanceId, Guid attributeId)
    {
        var attribute = await LoadOwnedAttribute(abilityInstanceId, attributeId);
        return attribute is null ? NotFound() : AttributeInstanceResponse.From(attribute);
    }

    [HttpPost]
    public async Task<ActionResult<AttributeInstanceResponse>> Create(Guid abilityInstanceId, CreateAttributeInstanceRequest request)
    {
        var userId = User.RequireUserId();
        var characterId = await _db.AbilityInstances
            .Where(a => a.Id == abilityInstanceId && a.Character.OwnerId == userId)
            .Select(a => (Guid?)a.CharacterId)
            .FirstOrDefaultAsync();
        if (characterId is null)
        {
            return NotFound();
        }

        var formula = NormalizeFormula(request.Formula);

        var error = Validate(request.Name, request.Description, formula);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (await _db.AttributeInstances.AnyAsync(a => a.AbilityInstanceId == abilityInstanceId && a.Name == request.Name))
        {
            return Conflict(NameTaken(request.Name));
        }

        var lastPosition = await _db.AttributeInstances
            .Where(a => a.AbilityInstanceId == abilityInstanceId)
            .MaxAsync(a => (int?)a.DisplayOrder) ?? 0;

        var attribute = new AttributeInstance
        {
            AbilityInstanceId = abilityInstanceId,
            Name = request.Name,
            Description = request.Description,
            Type = request.Type,
            // A new attribute has no enum options yet, so an Enum starts with no value.
            Value = formula is null ? CharacterQueries.BlankValue(request.Type, Array.Empty<string>()) : null,
            Formula = formula,
            IsDisplayedInCard = request.IsDisplayedInCard,
            DisplayOrder = lastPosition + 1,
        };
        _db.AttributeInstances.Add(attribute);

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
            return NotFound(); // The ability was deleted mid-way.
        }

        await _resolution.RecomputeAsync(characterId.Value);

        var response = await CharacterQueries.LoadAttributeResponse(_db, attribute.Id);
        return CreatedAtAction(nameof(Get), new { abilityInstanceId, attributeId = attribute.Id }, response);
    }

    /// <summary>
    /// Full replace: every field must be sent. To change only some fields, use
    /// PATCH. A rename that formulas on the character use answers 409
    /// UsedInFormulas until ?formulas=Rewrite or ?formulas=Keep is sent.
    /// </summary>
    [HttpPut("{attributeId:guid}")]
    public async Task<ActionResult<AttributeInstanceResponse>> Update(Guid abilityInstanceId, Guid attributeId, UpdateAttributeInstanceRequest request, [FromQuery] FormulaReferenceChoice? formulas = null)
    {
        var attribute = await LoadOwnedAttribute(abilityInstanceId, attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        return await Apply(attribute, request.Name, request.Description, request.Type, request.Formula, request.IsDisplayedInCard, formulas);
    }

    private static readonly string[] PatchableFields = { "name", "description", "type", "formula", "isDisplayedInCard" };

    /// <summary>Partial update of name, description, type, formula and isDisplayedInCard. Sending a field as null clears it (where allowed). Same formula check as PUT.</summary>
    [HttpPatch("{attributeId:guid}")]
    public async Task<ActionResult<AttributeInstanceResponse>> Patch(Guid abilityInstanceId, Guid attributeId, [FromBody] JsonElement body, [FromQuery] FormulaReferenceChoice? formulas = null)
    {
        var patch = PatchBody.TryParse(body, PatchableFields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        var attribute = await LoadOwnedAttribute(abilityInstanceId, attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var name = attribute.Name;
        var description = attribute.Description;
        var type = attribute.Type;
        var formula = attribute.Formula;
        var isDisplayedInCard = attribute.IsDisplayedInCard;
        string? error;

        if (patch.Has("name"))
        {
            if (!patch.TryGetString("name", allowNull: false, out var newName, out error)) return BadRequest(error);
            name = newName!;
        }

        if (patch.Has("description") && !patch.TryGetString("description", allowNull: true, out description, out error)) return BadRequest(error);
        if (patch.Has("type") && !patch.TryGetEnum("type", out type, out error)) return BadRequest(error);
        if (patch.Has("formula") && !patch.TryGetString("formula", allowNull: true, out formula, out error)) return BadRequest(error);
        if (patch.Has("isDisplayedInCard") && !patch.TryGetBool("isDisplayedInCard", out isDisplayedInCard, out error)) return BadRequest(error);

        return await Apply(attribute, name, description, type, formula, isDisplayedInCard, formulas);
    }

    /// <summary>
    /// Sets the order of the ability's attributes. The body is the complete
    /// list of its attribute ids in the desired order: { "ids": [...] }.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<AttributeInstanceResponse>>> Reorder(Guid abilityInstanceId, ReorderRequest request)
    {
        if (!await IsAbilityOwned(abilityInstanceId))
        {
            return NotFound();
        }

        var attributes = await _db.AttributeInstances
            .Include(a => a.EnumOptions)
            .Where(a => a.AbilityInstanceId == abilityInstanceId)
            .ToListAsync();

        var error = OrderingHelper.TryReorder(attributes, request.Ids, a => a.Id, (a, position) => a.DisplayOrder = position);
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

        return attributes.OrderBy(a => a.DisplayOrder).Select(AttributeInstanceResponse.From).ToList();
    }

    [HttpDelete("{attributeId:guid}")]
    public async Task<IActionResult> Delete(Guid abilityInstanceId, Guid attributeId)
    {
        var attribute = await LoadOwnedAttribute(abilityInstanceId, attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        _db.AttributeInstances.Remove(attribute);

        var remaining = await _db.AttributeInstances
            .Where(a => a.AbilityInstanceId == abilityInstanceId && a.Id != attributeId)
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.Id)
            .ToListAsync();
        OrderingHelper.Renumber(remaining, (a, position) => a.DisplayOrder = position);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            var stillExists = await _db.AttributeInstances.AsNoTracking().AnyAsync(a => a.Id == attributeId);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        await _resolution.RecomputeAsync(attribute.AbilityInstance.CharacterId);
        return NoContent();
    }

    /// <summary>The shared update path for PUT and PATCH. Position is never touched here.</summary>
    private async Task<ActionResult<AttributeInstanceResponse>> Apply(
        AttributeInstance attribute, string name, string? description, AttributeType type, string? formula, bool isDisplayedInCard,
        FormulaReferenceChoice? formulas)
    {
        formula = NormalizeFormula(formula);

        var error = Validate(name, description, formula);
        if (error is not null)
        {
            return BadRequest(error);
        }

        if (name != attribute.Name &&
            await _db.AttributeInstances.AnyAsync(a => a.AbilityInstanceId == attribute.AbilityInstanceId && a.Name == name && a.Id != attribute.Id))
        {
            return Conflict(NameTaken(name));
        }

        if (name != attribute.Name)
        {
            var formulaResult = await HandleFormulaReferences(attribute, name, formulas);
            if (formulaResult is not null)
            {
                return formulaResult;
            }
        }

        // Changing away from Enum removes its options.
        var remainingOptions = attribute.EnumOptions.OrderBy(o => o.DisplayOrder).ThenBy(o => o.Id).Select(o => o.Value).ToList();
        if (attribute.Type == AttributeType.Enum && type != AttributeType.Enum)
        {
            _db.EnumInstanceOptions.RemoveRange(attribute.EnumOptions.ToList());
            remainingOptions.Clear();
        }

        if (formula is not null)
        {
            // The formula determines the value; the resolution service computes it.
            attribute.Value = null;
        }
        else if (type != attribute.Type || attribute.Formula is not null)
        {
            // The old value doesn't apply to the new type, or there was only a computed value.
            attribute.Value = CharacterQueries.BlankValue(type, remainingOptions);
        }

        attribute.Name = name;
        attribute.Description = description;
        attribute.Type = type;
        attribute.Formula = formula;
        attribute.IsDisplayedInCard = isDisplayedInCard;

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
            return Conflict(NameTaken(name));
        }

        await _resolution.RecomputeAsync(attribute.AbilityInstance.CharacterId);

        var response = await CharacterQueries.LoadAttributeResponse(_db, attribute.Id);
        return response is null ? NotFound() : response;
    }

    /// <summary>
    /// For a rename: finds the other formulas on the character that reference
    /// this attribute ([Ability].[Old], or this.[Old] within the same ability).
    /// Returns a 409 UsedInFormulas if there are some and no choice was made, a
    /// 400 if rewriting would overflow a formula, or null to go ahead (having
    /// rewritten them, tracked, if asked).
    /// </summary>
    private async Task<ObjectResult?> HandleFormulaReferences(AttributeInstance attribute, string newName, FormulaReferenceChoice? choice)
    {
        var owner = attribute.AbilityInstance;

        var affected = (await _db.AttributeInstances
                .Include(t => t.AbilityInstance)
                .Where(t => t.AbilityInstance.CharacterId == owner.CharacterId && t.Formula != null && t.Id != attribute.Id)
                .ToListAsync())
            .Where(t => FormulaRewriter.ReferencesAttribute(t.Formula!, owner.Name, attribute.Name, isOwnAbility: t.AbilityInstanceId == owner.Id))
            .ToList();

        if (affected.Count == 0 || choice == FormulaReferenceChoice.Keep)
        {
            return null;
        }

        if (choice is null)
        {
            return Conflict(FormulaRenames.UsedInFormulas($"'{owner.Name}.{attribute.Name}'", affected
                .Select(t => new FormulaUsage(t.AbilityInstanceId, t.AbilityInstance.Name, t.Id, t.Name, t.Formula!))
                .ToList()));
        }

        var maxLength = FieldValidation.MaxLength<AttributeInstance>(_db, nameof(AttributeInstance.Formula));
        foreach (var other in affected)
        {
            var rewritten = FormulaRewriter.RenameAttribute(other.Formula!, owner.Name, attribute.Name, newName, isOwnAbility: other.AbilityInstanceId == owner.Id);
            var error = FormulaRenames.CheckRewrittenLength(other.AbilityInstance.Name, other.Name, rewritten, maxLength);
            if (error is not null)
            {
                return BadRequest(error);
            }

            other.Formula = rewritten;
        }

        return null;
    }

    private Task<bool> IsAbilityOwned(Guid abilityInstanceId)
    {
        var userId = User.RequireUserId();
        return _db.AbilityInstances.AnyAsync(a => a.Id == abilityInstanceId && a.Character.OwnerId == userId);
    }

    private Task<AttributeInstance?> LoadOwnedAttribute(Guid abilityInstanceId, Guid attributeId)
    {
        var userId = User.RequireUserId();
        return _db.AttributeInstances
            .Include(a => a.EnumOptions)
            .Include(a => a.AbilityInstance)
            .FirstOrDefaultAsync(a =>
                a.Id == attributeId && a.AbilityInstanceId == abilityInstanceId && a.AbilityInstance.Character.OwnerId == userId);
    }

    private static string NameTaken(string name) => $"This ability already has an attribute named '{name}'.";

    /// <summary>A blank formula means "no formula".</summary>
    private static string? NormalizeFormula(string? formula) =>
        string.IsNullOrWhiteSpace(formula) ? null : formula;

    private string? Validate(string? name, string? description, string? formula)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        var textError = FieldValidation.FirstError(
            FieldValidation.CheckText<AttributeInstance>(_db, nameof(AttributeInstance.Name), name, "Name"),
            FieldValidation.CheckText<AttributeInstance>(_db, nameof(AttributeInstance.Description), description, "Description"),
            FieldValidation.CheckText<AttributeInstance>(_db, nameof(AttributeInstance.Formula), formula, "Formula"));
        if (textError is not null)
        {
            return textError;
        }

        if (formula is not null)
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
