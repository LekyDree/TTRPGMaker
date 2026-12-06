using TTRPGMaker.Formulas;

namespace TTRPGMaker.Api.Abilities;

/// <summary>
/// Validates that a formula string is syntactically well-formed before
/// it's saved, using the existing Lexer/Parser from TTRPGMaker.Formulas.
/// This deliberately stops at parsing - it does NOT evaluate the formula
/// or check that referenced attributes (e.g. "Strength.Score") actually
/// exist. That kind of check needs resolved values from other attributes
/// (or at least knowledge of the whole package's ability set), which is
/// the future resolution service's job, not something we can fully do at
/// save time - the referenced ability might not exist yet, or might live
/// in a package being assembled in a different order.
/// </summary>
public static class FormulaValidator
{
    /// <summary>
    /// Returns null if the formula is syntactically valid, or a
    /// human-readable error message (already plain-English, courtesy of
    /// FormulaException) if not.
    /// </summary>
    public static string? Validate(string formula)
    {
        try
        {
            var tokens = new Lexer(formula).Tokenize();
            new Parser(tokens).ParseFormula();
            return null;
        }
        catch (FormulaException ex)
        {
            return ex.Position is { } position
                ? $"{ex.Message} (position {position})"
                : ex.Message;
        }
    }
}
