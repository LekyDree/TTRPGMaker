using TTRPGMaker.Formulas;
using Xunit;

namespace TTRPGMaker.Tests.Formulas;

public class FormulaRewriterTests
{
    [Fact]
    public void QuoteNameEscapesBracketsAndBackslashes()
    {
        Assert.Equal("[Max HP]", FormulaRewriter.QuoteName("Max HP"));
        Assert.Equal(@"[a\]b\\c]", FormulaRewriter.QuoteName(@"a]b\c"));
    }

    [Fact]
    public void RenameAbilityRewritesOnlyThatAbilityAndKeepsFormatting()
    {
        var formula = "floor(([Strength].[Score]  - 10) / 2) + [Strengthy].[Score] // [Strength].[x] in a comment";

        var result = FormulaRewriter.RenameAbility(formula, "Strength", "Might (2)");

        Assert.Equal("floor(([Might (2)].[Score]  - 10) / 2) + [Strengthy].[Score] // [Strength].[x] in a comment", result);
    }

    [Fact]
    public void RenameAbilityIgnoresTextLiteralsAndThis()
    {
        var formula = "\"[Strength].[Score]\" & this.[Score] & [Strength].[Score]";

        var result = FormulaRewriter.RenameAbility(formula, "Strength", "Might");

        Assert.Equal("\"[Strength].[Score]\" & this.[Score] & [Might].[Score]", result);
    }

    [Fact]
    public void RenameAttributeRewritesNamedAndSelfReferencesWhenOwnAbility()
    {
        var formula = "this.[Score] + [Strength].[Score] + [Other].[Score]";

        Assert.Equal("this.[Base] + [Strength].[Base] + [Other].[Score]",
            FormulaRewriter.RenameAttribute(formula, "Strength", "Score", "Base", isOwnAbility: true));
        Assert.Equal("this.[Score] + [Strength].[Base] + [Other].[Score]",
            FormulaRewriter.RenameAttribute(formula, "Strength", "Score", "Base", isOwnAbility: false));
    }

    [Fact]
    public void DetectsReferences()
    {
        Assert.True(FormulaRewriter.ReferencesAbility("[A].[x] + 1", "A"));
        Assert.False(FormulaRewriter.ReferencesAbility("this.[x]", "A"));
        Assert.True(FormulaRewriter.ReferencesAttribute("this.[x]", "A", "x", isOwnAbility: true));
        Assert.False(FormulaRewriter.ReferencesAttribute("this.[x]", "A", "x", isOwnAbility: false));
    }

    [Fact]
    public void WorksOnFormulasThatDontParseButSkipsOnesThatDontLex()
    {
        // Parses badly (missing operand) but lexes fine: still rewritten.
        Assert.Equal("[B].[x] +", FormulaRewriter.RenameAbility("[A].[x] +", "A", "B"));
        // Doesn't lex (unclosed text): left alone.
        Assert.Empty(FormulaRewriter.FindReferences("[A].[x] & \"unclosed"));
    }
}
