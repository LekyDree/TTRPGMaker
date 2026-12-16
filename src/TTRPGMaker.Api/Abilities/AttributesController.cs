using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Api.Auth;
using TTRPGMaker.Api.Common;
using TTRPGMaker.Api.Groups;
using TTRPGMaker.Data;
using TTRPGMaker.Domain;
using TTRPGMaker.Formulas;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// CRUD for the attributes belonging to one ability. Nested under the
/// ability's own route (/api/abilities/{abilityId}/attributes) since an
/// attribute only ever makes sense in the context of its owning ability -
/// every endpoint here re-checks that the ability exists AND belongs to
/// the current user before touching its attributes, so there's no way to
/// reach another user's data by guessing an attribute id.
///
/// Ordering is server-managed: new attributes are appended, deleting one
/// closes the gap, and PUT .../order sets a new order. Positions are always
/// exactly 1..n.
/// </summary>
[ApiController]
[Route("api/abilities/{abilityId}/attributes")]
[Authorize]
public class AttributesController : ControllerBase
{
    private readonly TTRPGMakerDbContext _db;
    private readonly ContentAccess _access;

    public AttributesController(TTRPGMakerDbContext db, ContentAccess access)
    {
        _db = db;
        _access = access;
    }

    [HttpGet]
    public async Task<ActionResult<List<AttributeResponse>>> List(Guid abilityId)
    {
        if (await _access.CheckAbility(abilityId, User.RequireUserId(), Need.View) is { } problem)
        {
            return problem;
        }

        var attributes = await _db.AttributeDefinitions
            .Include(a => a.EnumOptions)
            .Where(a => a.AbilityId == abilityId)
            .OrderBy(a => a.DisplayOrder)
            .ThenBy(a => a.Id)
            .ToListAsync();

        return attributes.Select(AttributeResponse.From).ToList();
    }

    [HttpGet("{attributeId:guid}")]
    public async Task<ActionResult<AttributeResponse>> Get(Guid abilityId, Guid attributeId)
    {
        if (await _access.CheckAbility(abilityId, User.RequireUserId(), Need.View) is { } problem)
        {
            return problem;
        }

        var attribute = await LoadAttributeOrNull(abilityId, attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        return AttributeResponse.From(attribute);
    }

    [HttpPost]
    public async Task<ActionResult<AttributeResponse>> Create(Guid abilityId, CreateAttributeRequest request)
    {
        if (await _access.CheckAbility(abilityId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var formula = NormalizeFormula(request.Formula);

        var validationError = ValidateRequest(request.Name, request.Description, formula, request.DefaultValue);
        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        // A new attribute has no enum options yet, so an Enum can't be given a default here.
        if (!AttributeValueRules.TryResolveDefault(request.Type, formula, request.DefaultValue, new List<string>(), out var resolvedDefault, out var defaultError))
        {
            return BadRequest(defaultError);
        }

        var nameTaken = await _db.AttributeDefinitions.AnyAsync(a => a.AbilityId == abilityId && a.Name == request.Name);
        if (nameTaken)
        {
            return Conflict($"This ability already has an attribute named '{request.Name}'.");
        }

        // Append to the end of the list.
        var lastPosition = await _db.AttributeDefinitions
            .Where(a => a.AbilityId == abilityId)
            .MaxAsync(a => (int?)a.DisplayOrder) ?? 0;

        var attribute = new AttributeDefinition
        {
            AbilityId = abilityId,
            Name = request.Name,
            Description = request.Description,
            Type = request.Type,
            DefaultValue = resolvedDefault,
            Formula = formula,
            IsDisplayedInCard = request.IsDisplayedInCard,
            DisplayOrder = lastPosition + 1,
        };

        _db.AttributeDefinitions.Add(attribute);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // An identical request created this attribute between our name check and the insert.
            return Conflict($"This ability already has an attribute named '{request.Name}'.");
        }

        return CreatedAtAction(nameof(Get), new { abilityId, attributeId = attribute.Id }, AttributeResponse.From(attribute));
    }

    /// <summary>Full replace: every field must be sent. To change only some fields, use PATCH.</summary>
    [HttpPut("{attributeId:guid}")]
    public async Task<ActionResult<AttributeResponse>> Update(Guid abilityId, Guid attributeId, UpdateAttributeRequest request, [FromQuery] FormulaReferenceChoice? formulas = null)
    {
        if (await _access.CheckAbility(abilityId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var attribute = await LoadAttributeOrNull(abilityId, attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        return await ApplyUpdate(attribute, new AttributeValues(
            request.Name, request.Type, request.DefaultValue, request.Formula, request.IsDisplayedInCard, request.Description), formulas);
    }

    /// <summary>
    /// Partial update: only the fields present in the body change. Accepts
    /// name, description, type, defaultValue, formula and isDisplayedInCard. Sending a
    /// field as null clears it (where allowed); leaving it out leaves it alone.
    /// Renaming an attribute of a package ability that formulas in the package
    /// use answers 409 UsedInFormulas until ?formulas=Rewrite or ?formulas=Keep is sent.
    /// </summary>
    [HttpPatch("{attributeId:guid}")]
    public async Task<ActionResult<AttributeResponse>> Patch(Guid abilityId, Guid attributeId, [FromBody] JsonElement body, [FromQuery] FormulaReferenceChoice? formulas = null)
    {
        var patch = PatchBody.TryParse(body, AttributePatching.Fields, out var parseError);
        if (patch is null)
        {
            return BadRequest(parseError);
        }

        if (await _access.CheckAbility(abilityId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var attribute = await LoadAttributeOrNull(abilityId, attributeId);
        if (attribute is null)
        {
            return NotFound();
        }

        var current = new AttributeValues(
            attribute.Name, attribute.Type, attribute.DefaultValue, attribute.Formula, attribute.IsDisplayedInCard, attribute.Description);

        var merged = AttributePatching.Merge(current, patch, out var mergeError);
        if (merged is null)
        {
            return BadRequest(mergeError);
        }

        return await ApplyUpdate(attribute, merged, formulas);
    }

    /// <summary>
    /// Sets the order of the ability's attributes. The body is the complete
    /// list of this ability's attribute ids in the desired order, e.g.
    /// { "ids": ["...", "...", "..."] }.
    /// </summary>
    [HttpPut("order")]
    public async Task<ActionResult<List<AttributeResponse>>> Reorder(Guid abilityId, ReorderRequest request)
    {
        if (await _access.CheckAbility(abilityId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var attributes = await _db.AttributeDefinitions
            .Include(a => a.EnumOptions)
            .Where(a => a.AbilityId == abilityId)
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

        return attributes.OrderBy(a => a.DisplayOrder).Select(AttributeResponse.From).ToList();
    }

    [HttpDelete("{attributeId:guid}")]
    public async Task<IActionResult> Delete(Guid abilityId, Guid attributeId)
    {
        if (await _access.CheckAbility(abilityId, User.RequireUserId(), Need.Modify) is { } problem)
        {
            return problem;
        }

        var attribute = await _db.AttributeDefinitions.FirstOrDefaultAsync(a => a.Id == attributeId && a.AbilityId == abilityId);
        if (attribute is null)
        {
            return NotFound();
        }

        _db.AttributeDefinitions.Remove(attribute);

        // Close the gap so positions stay 1..n.
        var remaining = await _db.AttributeDefinitions
            .Where(a => a.AbilityId == abilityId && a.Id != attributeId)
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
            // Another request changed these rows first. If the attribute is already gone
            // (e.g. a double-click) the goal is met; otherwise the caller should retry.
            var stillExists = await _db.AttributeDefinitions.AsNoTracking().AnyAsync(a => a.Id == attributeId);
            return stillExists ? Conflict("The list changed while deleting. Please try again.") : NoContent();
        }

        return NoContent();
    }

    /// <summary>
    /// The shared update path for PUT and PATCH: validates the final set of
    /// values, enforces the enum/default rules, and saves. Position is never
    /// touched here - that's only changed by append, delete, and reorder.
    /// </summary>
    private async Task<ActionResult<AttributeResponse>> ApplyUpdate(AttributeDefinition attribute, AttributeValues values, FormulaReferenceChoice? formulas)
    {
        var formula = NormalizeFormula(values.Formula);

        var validationError = ValidateRequest(values.Name, values.Description, formula, values.DefaultValue);
        if (validationError is not null)
        {
            return BadRequest(validationError);
        }

        var nameTaken = await _db.AttributeDefinitions
            .AnyAsync(a => a.AbilityId == attribute.AbilityId && a.Name == values.Name && a.Id != attribute.Id);
        if (nameTaken)
        {
            return Conflict($"This ability already has an attribute named '{values.Name}'.");
        }

        if (values.Name != attribute.Name)
        {
            var formulaResult = await HandleFormulaReferences(attribute, values.Name, formulas);
            if (formulaResult is not null)
            {
                return formulaResult;
            }
        }

        // Works out the default to store: none for formula attributes (the
        // formula determines the value), "0" / "false" for Number / Boolean
        // when blank, and for Enum the first option unless another is chosen.
        // Number and Boolean defaults must be a real number / true or false.
        var optionValues = attribute.EnumOptions
            .OrderBy(o => o.DisplayOrder).ThenBy(o => o.Id)
            .Select(o => o.Value)
            .ToList();

        if (!AttributeValueRules.TryResolveDefault(values.Type, formula, values.DefaultValue, optionValues, out var newDefault, out var defaultError))
        {
            return BadRequest(defaultError);
        }

        // Changing away from Enum removes its options.
        if (attribute.Type == AttributeType.Enum && values.Type != AttributeType.Enum)
        {
            _db.EnumOptions.RemoveRange(attribute.EnumOptions.ToList());
        }

        attribute.Name = values.Name;
        attribute.Description = values.Description;
        attribute.Type = values.Type;
        attribute.DefaultValue = newDefault;
        attribute.Formula = formula;
        attribute.IsDisplayedInCard = values.IsDisplayedInCard;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Deleted by another request between loading it and saving.
            return NotFound();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return Conflict($"This ability already has an attribute named '{values.Name}'.");
        }

        return AttributeResponse.From(attribute);
    }

    /// <summary>
    /// For a rename of an attribute of an ability in a package: finds the other
    /// formulas in that package that reference it ([Ability].[Old], or this.[Old]
    /// within the same ability). Returns a 409 UsedInFormulas if there are some
    /// and no choice was made, a 400 if rewriting would overflow a formula, or
    /// null to go ahead (having rewritten them, tracked, if asked). Library
    /// renames never touch formulas.
    /// </summary>
    private async Task<ObjectResult?> HandleFormulaReferences(AttributeDefinition attribute, string newName, FormulaReferenceChoice? choice)
    {
        var ability = await _db.AbilityDefinitions.AsNoTracking().FirstAsync(a => a.Id == attribute.AbilityId);
        if (ability.PackageId is not { } packageId)
        {
            return null;
        }

        var affected = (await _db.AttributeDefinitions
                .Include(t => t.Ability)
                .Where(t => t.Ability.PackageId == packageId && t.Formula != null && t.Id != attribute.Id)
                .ToListAsync())
            .Where(t => FormulaRewriter.ReferencesAttribute(t.Formula!, ability.Name, attribute.Name, isOwnAbility: t.AbilityId == ability.Id))
            .ToList();

        if (affected.Count == 0 || choice == FormulaReferenceChoice.Keep)
        {
            return null;
        }

        // In a group, only formulas the user can see are listed; with none visible, they're rewritten.
        var package = (await _access.Ability(ability.Id, User.RequireUserId()))?.Package;
        var visible = affected.Where(t => package is null || package.SeesAbility(t.AbilityId)).ToList();
        if (choice is null && visible.Count > 0)
        {
            return Conflict(FormulaRenames.UsedInFormulas($"'{ability.Name}.{attribute.Name}'", visible
                .Select(t => new FormulaUsage(t.AbilityId, t.Ability.Name, t.Id, t.Name, t.Formula!))
                .ToList()));
        }

        var maxLength = FieldValidation.MaxLength<AttributeDefinition>(_db, nameof(AttributeDefinition.Formula));
        foreach (var other in affected)
        {
            var rewritten = FormulaRewriter.RenameAttribute(other.Formula!, ability.Name, attribute.Name, newName, isOwnAbility: other.AbilityId == ability.Id);
            var error = FormulaRenames.CheckRewrittenLength(other.Ability.Name, other.Name, rewritten, maxLength);
            if (error is not null)
            {
                return BadRequest(error);
            }

            other.Formula = rewritten;
        }

        return null;
    }

    /// <summary>Loads an attribute (with its enum options) only if it belongs to the given ability. Check access to the ability first.</summary>
    private Task<AttributeDefinition?> LoadAttributeOrNull(Guid abilityId, Guid attributeId) =>
        _db.AttributeDefinitions
            .Include(a => a.EnumOptions)
            .FirstOrDefaultAsync(a => a.Id == attributeId && a.AbilityId == abilityId);

    /// <summary>A blank formula means "no formula" - store null rather than an empty string that would make the attribute formula-driven.</summary>
    private static string? NormalizeFormula(string? formula) =>
        string.IsNullOrWhiteSpace(formula) ? null : formula;

    /// <summary>
    /// Shared validation for create/update: a name is required, every text
    /// field must fit its column (limits come from the EF configuration) and
    /// contain no null characters, and a formula must parse. (Whether the
    /// default value suits the attribute's type is checked separately by
    /// AttributeValueRules.)
    /// </summary>
    private string? ValidateRequest(string? name, string? description, string? formula, string? defaultValue)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        var textError = FieldValidation.FirstError(
            FieldValidation.CheckText<AttributeDefinition>(_db, nameof(AttributeDefinition.Name), name, "Name"),
            FieldValidation.CheckText<AttributeDefinition>(_db, nameof(AttributeDefinition.Description), description, "Description"),
            FieldValidation.CheckText<AttributeDefinition>(_db, nameof(AttributeDefinition.Formula), formula, "Formula"),
            FieldValidation.CheckText<AttributeDefinition>(_db, nameof(AttributeDefinition.DefaultValue), defaultValue, "Default value"));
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
