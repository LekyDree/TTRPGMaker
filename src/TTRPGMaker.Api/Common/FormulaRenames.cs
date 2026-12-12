namespace TTRPGMaker.Api.Common;

/// <summary>
/// What a rename does to formulas that reference the old name, sent as
/// ?formulas=... on the rename request once the API has answered 409
/// UsedInFormulas. (Renames in the personal library never touch formulas.)
/// </summary>
public enum FormulaReferenceChoice
{
    /// <summary>Update every affected formula to the new name.</summary>
    Rewrite,

    /// <summary>Rename only; the formulas keep the old name (and stop finding it).</summary>
    Keep,
}

public static class FormulaRenames
{
    /// <summary>The 409 a rename returns when formulas reference the old name and no choice was sent.</summary>
    public static ConflictResponse UsedInFormulas(string subject, List<FormulaUsage> usages) => new(
        "UsedInFormulas",
        $"{subject} is used in {usages.Count} formula{(usages.Count == 1 ? "" : "s")}. " +
        "Resend with '?formulas=Rewrite' to update them to the new name, or '?formulas=Keep' to leave them as they are.",
        FormulaUsages: usages);

    /// <summary>Error message if a rewritten formula no longer fits its column, otherwise null.</summary>
    public static string? CheckRewrittenLength(string abilityName, string attributeName, string formula, int? maxLength) =>
        maxLength is { } max && formula.EnumerateRunes().Count() > max
            ? $"Rewriting the formula on {abilityName}.{attributeName} would make it longer than {max} characters. " +
              "Shorten it first, or rename with '?formulas=Keep'."
            : null;
}
