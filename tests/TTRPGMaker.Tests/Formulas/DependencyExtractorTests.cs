using TTRPGMaker.Formulas;
using Xunit;

namespace TTRPGMaker.Tests.Formulas;

public class DependencyExtractorTests
{
    private static List<AttributeReferenceInfo> ExtractFrom(string formula)
    {
        var tokens = new Lexer(formula).Tokenize();
        var ast = new Parser(tokens).ParseFormula();
        return DependencyExtractor.ExtractReferences(ast);
    }

    [Fact]
    public void FindsAllReferencesAcrossOperatorsAndFunctions()
    {
        var refs = ExtractFrom("([Endurance].[Score] * 2) + this.[Base] + [Level].[Value]");

        Assert.Equal(3, refs.Count);
        Assert.Contains(refs, r => r.AbilityName == "Endurance" && r.AttributeName == "Score");
        Assert.Contains(refs, r => r.AbilityName == null && r.AttributeName == "Base");
        Assert.Contains(refs, r => r.AbilityName == "Level" && r.AttributeName == "Value");
    }

    [Fact]
    public void FindsReferencesInsideIfExpressions()
    {
        var refs = ExtractFrom(
            "if [Strength].[Score] > 20 then \"Large\" else if [Strength].[Score] > 10 then \"Medium\" else this.[Default]");

        // [Strength].[Score] appears twice (condition of outer if, condition of inner if)
        Assert.Equal(3, refs.Count);
        Assert.Equal(2, refs.Count(r => r.AbilityName == "Strength" && r.AttributeName == "Score"));
        Assert.Contains(refs, r => r.AbilityName == null && r.AttributeName == "Default");
    }

    [Fact]
    public void ReturnsEmptyListForFormulaWithNoReferences()
    {
        var refs = ExtractFrom("floor(3.7) + 1");

        Assert.Empty(refs);
    }
}
