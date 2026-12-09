using Microsoft.EntityFrameworkCore;

namespace TTRPGMaker.Api.Common;

/// <summary>
/// Checks user-supplied text before it reaches the database, so a bad value
/// becomes a clear 400 instead of a database error (a 500). Length limits are
/// read from the EF model - i.e. the HasMaxLength(...) in each entity's
/// configuration - so each limit is defined in exactly one place.
/// </summary>
public static class FieldValidation
{
    /// <summary>
    /// Checks a text value for the given entity property: it can't contain
    /// null characters (Postgres can't store them) and can't exceed the
    /// property's configured maximum length. Returns an error message, or
    /// null if the value is fine (or is null).
    /// </summary>
    public static string? CheckText<TEntity>(DbContext db, string propertyName, string? value, string displayName)
    {
        if (value is null)
        {
            return null;
        }

        var nullError = CheckNoNulls(value, displayName);
        if (nullError is not null)
        {
            return nullError;
        }

        var max = MaxLength<TEntity>(db, propertyName);

        // Postgres counts characters (code points), not UTF-16 units, so an
        // emoji is one character there but two in a .NET string's Length.
        if (max is not null && value.EnumerateRunes().Count() > max)
        {
            return $"{displayName} can be at most {max} characters.";
        }

        return null;
    }

    /// <summary>
    /// Null characters (\u0000) are valid in a JSON string but Postgres can't
    /// store or search for them, which would otherwise surface as a 500. Use
    /// this alone for values that only get searched, like query parameters.
    /// </summary>
    public static string? CheckNoNulls(string? value, string displayName) =>
        value is not null && value.Contains('\0')
            ? $"{displayName} can't contain null characters."
            : null;

    /// <summary>The configured maximum length of an entity's property, or null if none is set.</summary>
    public static int? MaxLength<TEntity>(DbContext db, string propertyName) =>
        db.Model.FindEntityType(typeof(TEntity))?.FindProperty(propertyName)?.GetMaxLength();

    /// <summary>Returns the first non-null error, so several checks can be combined into one.</summary>
    public static string? FirstError(params string?[] errors) =>
        errors.FirstOrDefault(error => error is not null);
}
