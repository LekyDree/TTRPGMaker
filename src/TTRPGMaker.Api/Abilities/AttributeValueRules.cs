using System.Globalization;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// What a stored attribute value is allowed to look like for each type.
/// Values are stored as text regardless of type, so this is where "a Number
/// must be a number" and "a Boolean must be true or false" are enforced.
///
/// Free of any database access on purpose: it's used today for an
/// attribute's default value, and the same rules will apply again when a
/// character's attribute value is edited, so both can share one definition.
///
/// What this does NOT cover: whether a formula's result matches the
/// attribute's type. That can only be known by evaluating the formula, which
/// is the resolution service's job.
/// </summary>
public static class AttributeValueRules
{
    /// <summary>
    /// Checks and normalizes a value for the given type.
    ///   Number:  blank becomes "0"; otherwise it must be a plain number
    ///            (digits, optional leading minus/plus, optional decimal
    ///            point), stored in a canonical form: "+5" and "5.0" both
    ///            become "5".
    ///   Boolean: blank becomes "false"; otherwise it must be true or false
    ///            in any casing, stored lowercase.
    ///   String / Enum: returned unchanged (enum options are checked
    ///            separately, against the attribute's option list).
    /// </summary>
    public static bool TryNormalizeValue(AttributeType type, string? raw, out string? normalized, out string? error)
    {
        normalized = raw;
        error = null;

        switch (type)
        {
            case AttributeType.Number:
                return TryNormalizeNumber(raw, out normalized, out error);
            case AttributeType.Boolean:
                return TryNormalizeBoolean(raw, out normalized, out error);
            default:
                return true;
        }
    }

    /// <summary>
    /// Works out the default value to store for an attribute.
    /// <list type="bullet">
    /// <item>Formula attributes get no default - the formula determines the value.</item>
    /// <item>Number and Boolean fall back to "0" and "false" when none is given.</item>
    /// <item>Enum defaults to its first option, and can only be set to one of
    /// the options (so an Enum with no options yet can't have a default).</item>
    /// </list>
    /// </summary>
    /// <param name="enumOptionValues">The attribute's current options, in display order. Only used for Enum.</param>
    public static bool TryResolveDefault(
        AttributeType type,
        string? formula,
        string? requestedDefault,
        IReadOnlyList<string> enumOptionValues,
        out string? resolved,
        out string? error)
    {
        resolved = null;
        error = null;

        if (formula is not null)
        {
            return true;
        }

        if (type != AttributeType.Enum)
        {
            return TryNormalizeValue(type, requestedDefault, out resolved, out error);
        }

        if (string.IsNullOrWhiteSpace(requestedDefault))
        {
            resolved = enumOptionValues.FirstOrDefault();
            return true;
        }

        if (enumOptionValues.Count == 0)
        {
            error = "An Enum attribute can't have a default value until it has options. Add options first; the first one becomes the default.";
            return false;
        }

        if (!enumOptionValues.Contains(requestedDefault))
        {
            error = $"'{requestedDefault}' isn't one of this attribute's options.";
            return false;
        }

        resolved = requestedDefault;
        return true;
    }

    private static bool TryNormalizeNumber(string? raw, out string? normalized, out string? error)
    {
        normalized = null;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = "0";
            return true;
        }

        var text = raw.Trim();

        // Invariant culture so "12.5" means the same thing on every server,
        // and no thousands separators or exponents are accepted.
        var styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        if (!double.TryParse(text, styles, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
        {
            error = $"'{text}' isn't a number. Use digits with an optional minus sign and decimal point, like 12 or -3.5.";
            return false;
        }

        if (value == 0)
        {
            normalized = "0"; // also folds "-0" into "0"
            return true;
        }

        var canonical = value.ToString("R", CultureInfo.InvariantCulture);
        if (canonical.Contains('E'))
        {
            error = $"'{text}' is too large or too small to store as a plain number.";
            return false;
        }

        normalized = canonical;
        return true;
    }

    private static bool TryNormalizeBoolean(string? raw, out string? normalized, out string? error)
    {
        normalized = null;
        error = null;

        if (string.IsNullOrWhiteSpace(raw))
        {
            normalized = "false";
            return true;
        }

        var text = raw.Trim();

        if (text.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "true";
            return true;
        }

        if (text.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "false";
            return true;
        }

        error = $"'{text}' isn't a valid true/false value. Use true or false.";
        return false;
    }
}
