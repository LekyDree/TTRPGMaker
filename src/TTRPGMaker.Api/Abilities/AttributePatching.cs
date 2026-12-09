using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>The editable fields of an attribute, as one value both PUT and PATCH feed into the same validation/apply logic.</summary>
public sealed record AttributeValues(
    string Name,
    AttributeType Type,
    string? DefaultValue,
    string? Formula,
    bool IsDisplayedInCard,
    string? Description);

/// <summary>
/// Turns a PATCH body plus the attribute's current values into the complete
/// set of values to save. Kept separate from the controller (and free of any
/// database access) so the merge rules can be tested on their own.
/// </summary>
public static class AttributePatching
{
    public static readonly string[] Fields = { "name", "description", "type", "defaultValue", "formula", "isDisplayedInCard" };

    /// <summary>Returns the merged values, or null with an error message if a field is invalid.</summary>
    public static AttributeValues? Merge(AttributeValues current, PatchBody patch, out string? error)
    {
        var name = current.Name;
        var type = current.Type;
        var defaultValue = current.DefaultValue;
        var formula = current.Formula;
        var isDisplayedInCard = current.IsDisplayedInCard;
        var description = current.Description;

        if (patch.Has("name"))
        {
            if (!patch.TryGetString("name", allowNull: false, out var newName, out error)) return null;
            name = newName!;
        }

        if (patch.Has("description"))
        {
            if (!patch.TryGetString("description", allowNull: true, out description, out error)) return null;
        }

        if (patch.Has("type"))
        {
            if (!patch.TryGetEnum<AttributeType>("type", out type, out error)) return null;
        }

        if (patch.Has("formula"))
        {
            if (!patch.TryGetString("formula", allowNull: true, out formula, out error)) return null;
        }

        if (patch.Has("isDisplayedInCard"))
        {
            if (!patch.TryGetBool("isDisplayedInCard", out isDisplayedInCard, out error)) return null;
        }

        if (patch.Has("defaultValue"))
        {
            if (!patch.TryGetString("defaultValue", allowNull: true, out defaultValue, out error)) return null;

            // Setting a default on an attribute that's driven by a formula would
            // silently do nothing - say so instead.
            if (defaultValue is not null && !patch.Has("formula") && current.Formula is not null)
            {
                error = "This attribute has a formula, so it can't have a default value. Set 'formula' to null first.";
                return null;
            }
        }
        else if (type != current.Type || formula is not null)
        {
            // The old default no longer applies once the type changes or a
            // formula starts determining the value.
            defaultValue = null;
        }

        error = null;
        return new AttributeValues(name, type, defaultValue, formula, isDisplayedInCard, description);
    }
}
