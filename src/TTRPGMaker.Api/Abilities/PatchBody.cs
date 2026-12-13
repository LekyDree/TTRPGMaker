using System.Text.Json;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// Reads a PATCH request body so we can tell "field not sent" (leave it
/// alone) apart from "field sent as null" (clear it) - something a normal
/// C# record can't express, because both end up as null. Field names are
/// matched case-insensitively, and any field not in the allowed list is
/// rejected so a typo like "desription" fails loudly instead of being
/// silently ignored.
/// </summary>
public sealed class PatchBody
{
    private readonly Dictionary<string, JsonElement> _fields;

    private PatchBody(Dictionary<string, JsonElement> fields)
    {
        _fields = fields;
    }

    /// <summary>Returns null (with an error message) if the body isn't a JSON object or has unknown/duplicate fields.</summary>
    public static PatchBody? TryParse(JsonElement body, IReadOnlyCollection<string> allowedFields, out string? error)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            error = "The request body must be a JSON object.";
            return null;
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in body.EnumerateObject())
        {
            if (!allowedFields.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
            {
                error = $"Unknown field '{property.Name}'. Allowed fields: {string.Join(", ", allowedFields)}.";
                return null;
            }

            if (!fields.TryAdd(property.Name, property.Value))
            {
                error = $"Field '{property.Name}' appears more than once.";
                return null;
            }
        }

        error = null;
        return new PatchBody(fields);
    }

    /// <summary>True if the client sent this field at all (even as null).</summary>
    public bool Has(string name) => _fields.ContainsKey(name);

    // The TryGet methods below assume the caller already checked Has(name).

    public bool TryGetString(string name, bool allowNull, out string? value, out string? error)
    {
        value = null;
        error = null;
        var element = _fields[name];

        if (element.ValueKind == JsonValueKind.Null)
        {
            if (allowNull) return true;
            error = $"'{name}' can't be null.";
            return false;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            error = $"'{name}' must be a string.";
            return false;
        }

        value = element.GetString();
        return true;
    }

    public bool TryGetBool(string name, out bool value, out string? error)
    {
        value = false;
        error = null;
        var element = _fields[name];

        if (element.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            value = element.GetBoolean();
            return true;
        }

        error = $"'{name}' must be true or false.";
        return false;
    }

    public bool TryGetGuid(string name, out Guid value, out string? error)
    {
        value = default;
        error = null;
        var element = _fields[name];

        if (element.ValueKind == JsonValueKind.String && element.TryGetGuid(out value))
        {
            return true;
        }

        error = $"'{name}' must be an id.";
        return false;
    }

    /// <summary>
    /// Reads a nested object (or null, if allowed) into a request record, so
    /// its own [JsonRequired] fields are enforced. Options should match the
    /// API's (string enums).
    /// </summary>
    public bool TryGetObject<T>(string name, bool allowNull, JsonSerializerOptions options, out T? value, out string? error) where T : class
    {
        value = null;
        error = null;
        var element = _fields[name];

        if (element.ValueKind == JsonValueKind.Null)
        {
            if (allowNull) return true;
            error = $"'{name}' can't be null.";
            return false;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            error = $"'{name}' must be an object.";
            return false;
        }

        try
        {
            value = element.Deserialize<T>(options);
            return value is not null;
        }
        catch (JsonException)
        {
            error = $"'{name}' is invalid or is missing a required field.";
            return false;
        }
    }

    /// <summary>Accepts the enum member's name (any casing) as a JSON string - never a number, matching how the rest of the API serializes enums.</summary>
    public bool TryGetEnum<TEnum>(string name, out TEnum value, out string? error) where TEnum : struct, Enum
    {
        value = default;
        error = null;
        var element = _fields[name];

        if (element.ValueKind == JsonValueKind.String)
        {
            var text = element.GetString();
            var match = Enum.GetNames<TEnum>().FirstOrDefault(n => string.Equals(n, text, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                value = Enum.Parse<TEnum>(match);
                return true;
            }
        }

        error = $"'{name}' must be one of: {string.Join(", ", Enum.GetNames<TEnum>())}.";
        return false;
    }
}
