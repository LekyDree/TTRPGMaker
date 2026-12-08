using System.Text.RegularExpressions;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// The one place that defines what a stored tag name looks like: trimmed,
/// internal whitespace collapsed to single spaces, and lowercase. Tags are
/// ALWAYS stored this way (the front-end capitalizes for display), which is
/// what lets a plain unique index on Tags.Name behave as a case-insensitive
/// one - "MAGIC", "Magic" and "magic" all normalize to the same string
/// before they ever reach the database.
/// </summary>
public static class TagNames
{
    public const int MaxLength = 50;

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>Returns the stored form of a tag name, or an empty string if there's nothing usable.</summary>
    public static string Normalize(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? string.Empty
            : Whitespace.Replace(name.Trim(), " ").ToLowerInvariant();
}
