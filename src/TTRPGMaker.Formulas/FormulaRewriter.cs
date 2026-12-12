using System.Text;

namespace TTRPGMaker.Formulas;

/// <summary>
/// One attribute reference found in a formula's text, with where its names
/// sit in the source. <see cref="AbilityName"/> is null for <c>this.[X]</c>.
/// The spans cover the whole bracketed name, brackets included.
/// </summary>
public sealed record ReferenceSpan(
    string? AbilityName,
    string AttributeName,
    int AbilityStart,
    int AbilityLength,
    int AttributeStart,
    int AttributeLength);

/// <summary>
/// Finds and rewrites ability/attribute references in formula text, for
/// renames. Works on tokens rather than the parse tree, so it also handles
/// formulas that have other syntax errors, and it changes only the names
/// being renamed - spacing, comments and everything else stay exactly as
/// written. A formula that can't even be tokenized has no references.
/// </summary>
public static class FormulaRewriter
{
    /// <summary>Writes a name as it appears in a formula: in brackets, with ] and \ escaped.</summary>
    public static string QuoteName(string name) =>
        "[" + name.Replace("\\", "\\\\").Replace("]", "\\]") + "]";

    /// <summary>Every reference in the formula, in order. Empty if the formula can't be tokenized.</summary>
    public static List<ReferenceSpan> FindReferences(string formula)
    {
        List<Token> tokens;
        try
        {
            tokens = new Lexer(formula).Tokenize();
        }
        catch (FormulaException)
        {
            return new List<ReferenceSpan>();
        }

        var references = new List<ReferenceSpan>();
        for (var i = 0; i + 2 < tokens.Count; i++)
        {
            var first = tokens[i];
            if (tokens[i + 1].Type != TokenType.Dot || tokens[i + 2].Type != TokenType.Name)
            {
                continue;
            }

            var attribute = tokens[i + 2];
            if (first.Type == TokenType.Name)
            {
                references.Add(new ReferenceSpan(first.StringValue!, attribute.StringValue!,
                    first.Position, first.Text.Length, attribute.Position, attribute.Text.Length));
                i += 2;
            }
            else if (first.Type == TokenType.Identifier && first.Text == "this")
            {
                references.Add(new ReferenceSpan(null, attribute.StringValue!,
                    first.Position, first.Text.Length, attribute.Position, attribute.Text.Length));
                i += 2;
            }
        }

        return references;
    }

    /// <summary>True if the formula references the ability <paramref name="abilityName"/> by name (this.[X] doesn't count).</summary>
    public static bool ReferencesAbility(string formula, string abilityName) =>
        FindReferences(formula).Any(r => r.AbilityName == abilityName);

    /// <summary>
    /// True if the formula references attribute <paramref name="attributeName"/>
    /// of the ability named <paramref name="abilityName"/>, either by name or,
    /// when <paramref name="isOwnAbility"/> is true, as this.[attributeName].
    /// </summary>
    public static bool ReferencesAttribute(string formula, string abilityName, string attributeName, bool isOwnAbility) =>
        FindReferences(formula).Any(r => IsAttributeMatch(r, abilityName, attributeName, isOwnAbility));

    /// <summary>Renames every [oldName].[X] reference to [newName].[X]. this.[X] references are left alone.</summary>
    public static string RenameAbility(string formula, string oldName, string newName)
    {
        var replacements = FindReferences(formula)
            .Where(r => r.AbilityName == oldName)
            .Select(r => (r.AbilityStart, r.AbilityLength, QuoteName(newName)));
        return Apply(formula, replacements);
    }

    /// <summary>
    /// Renames references to attribute <paramref name="oldName"/> of the ability
    /// named <paramref name="abilityName"/>: [abilityName].[oldName], and also
    /// this.[oldName] when the formula belongs to that same ability.
    /// </summary>
    public static string RenameAttribute(string formula, string abilityName, string oldName, string newName, bool isOwnAbility)
    {
        var replacements = FindReferences(formula)
            .Where(r => IsAttributeMatch(r, abilityName, oldName, isOwnAbility))
            .Select(r => (r.AttributeStart, r.AttributeLength, QuoteName(newName)));
        return Apply(formula, replacements);
    }

    private static bool IsAttributeMatch(ReferenceSpan reference, string abilityName, string attributeName, bool isOwnAbility) =>
        reference.AttributeName == attributeName &&
        (reference.AbilityName == abilityName || (reference.AbilityName is null && isOwnAbility));

    private static string Apply(string formula, IEnumerable<(int Start, int Length, string Text)> replacements)
    {
        var builder = new StringBuilder(formula);
        // Right to left, so earlier positions stay valid.
        foreach (var (start, length, text) in replacements.OrderByDescending(r => r.Start))
        {
            builder.Remove(start, length).Insert(start, text);
        }

        return builder.ToString();
    }
}
