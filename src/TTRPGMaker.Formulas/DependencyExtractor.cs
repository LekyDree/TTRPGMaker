namespace TTRPGMaker.Formulas;

/// <summary>
/// One reference found inside a formula, e.g. the <c>Strength.Modifier</c>
/// in <c>this.Base + Strength.Modifier</c>.
///
/// <c>AbilityName</c> is exactly what was written in the formula -
/// including the literal string <c>"this"</c> for self-references. It's
/// up to the caller (which knows which ability this formula belongs to)
/// to resolve <c>"this"</c> to a real ability when turning these into
/// rows in the <c>AttributeDependencies</c> table.
/// </summary>
public sealed record AttributeReferenceInfo(string AbilityName, string AttributeName, int Position);

/// <summary>
/// Walks a parsed formula and collects every attribute reference it
/// contains. This is used to populate the <c>AttributeDependencies</c>
/// table whenever a formula is created or edited - each reference becomes
/// one "this attribute depends on that attribute" edge.
/// </summary>
public static class DependencyExtractor
{
    /// <summary>
    /// Returns every <see cref="AttributeReference"/> node in the formula,
    /// in the order they appear. Duplicates are possible if a formula
    /// references the same attribute more than once (e.g.
    /// <c>this.Current / this.Max</c> doesn't reference the same thing
    /// twice, but <c>this.Current + this.Current</c> would) - callers
    /// that build dependency edges should de-duplicate as needed, since a
    /// dependency either exists or doesn't; it doesn't matter how many
    /// times it's referenced.
    /// </summary>
    public static List<AttributeReferenceInfo> ExtractReferences(AstNode root)
    {
        var results = new List<AttributeReferenceInfo>();
        Walk(root, results);
        return results;
    }

    private static void Walk(AstNode node, List<AttributeReferenceInfo> results)
    {
        switch (node)
        {
            case AttributeReference r:
                results.Add(new AttributeReferenceInfo(r.AbilityName, r.AttributeName, r.Position));
                break;

            case UnaryOp u:
                Walk(u.Operand, results);
                break;

            case BinaryOp b:
                Walk(b.Left, results);
                Walk(b.Right, results);
                break;

            case FunctionCall f:
                foreach (var arg in f.Arguments)
                {
                    Walk(arg, results);
                }
                break;

            case IfExpression i:
                Walk(i.Condition, results);
                Walk(i.Then, results);
                Walk(i.Else, results);
                break;

            // Literals (NumberLiteral, StringLiteral, BooleanLiteral) have
            // no children and contain no references - nothing to do.
        }
    }
}
