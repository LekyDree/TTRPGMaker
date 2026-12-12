using TTRPGMaker.Formulas;
using Xunit;

namespace TTRPGMaker.Tests.Formulas;

/// <summary>
/// The parser refuses formulas that are nested or chained deeply enough to
/// risk overflowing the call stack (which would crash the whole process
/// rather than throw), while leaving every realistic formula untouched.
/// </summary>
public class ParserLimitsTests
{
    private static AstNode Parse(string formula)
    {
        var tokens = new Lexer(formula).Tokenize();
        return new Parser(tokens).ParseFormula();
    }

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    [Fact]
    public void AcceptsRealisticNesting()
    {
        Parse("floor(min(max((this.[Score] - 10) / 2, 0), 5))");
        Parse("if [a].[B] > 1 then (if [a].[C] > 2 then 1 else 2) else if [a].[D] then 3 else 4");
    }

    [Fact]
    public void AcceptsNestingExactlyAtTheLimit()
    {
        // ParseFormula itself is one level, so this many brackets reaches the limit exactly.
        var depth = Parser.MaxNestingDepth - 1;
        Parse(Repeat("(", depth) + "1" + Repeat(")", depth));
    }

    [Fact]
    public void RejectsBracketsNestedPastTheLimit()
    {
        var depth = Parser.MaxNestingDepth + 1;
        var ex = Assert.Throws<FormulaException>(() => Parse(Repeat("(", depth) + "1" + Repeat(")", depth)));
        Assert.Contains("nested too deeply", ex.Message);
    }

    [Fact]
    public void RejectsThe2000CharacterBracketFormulaThatCrashedTheServer()
    {
        // 999 brackets + "1" + 999 brackets fits the 2000-character field limit.
        Assert.Throws<FormulaException>(() => Parse(Repeat("(", 999) + "1" + Repeat(")", 999)));
    }

    [Theory]
    [InlineData("-", 1999, "1")]
    [InlineData("not ", 499, "true")]
    [InlineData("abs(", 399, "1")]
    [InlineData("if true then 1 else ", 99, "1")]
    public void RejectsOtherDeeplyNestedShapes(string repeated, int count, string tail)
    {
        var formula = Repeat(repeated, count) + tail + (repeated == "abs(" ? Repeat(")", count) : "");
        Assert.Throws<FormulaException>(() => Parse(formula));
    }

    [Fact]
    public void RejectsVeryLongOperatorChains()
    {
        // Parsed in a loop, so this isn't nesting - but it builds a very deep tree.
        var ex = Assert.Throws<FormulaException>(() => Parse(Repeat("1+", 999) + "1"));
        Assert.Contains("operations deep", ex.Message);
    }

    [Fact]
    public void AcceptsReasonablyLongOperatorChains()
    {
        Parse(Repeat("this.[A] + ", 50) + "this.[A]");
        Parse(Repeat("true and ", 50) + "true");
    }

    [Fact]
    public void DepthErrorsReportAPosition()
    {
        var ex = Assert.Throws<FormulaException>(() => Parse(Repeat("(", 100) + "1" + Repeat(")", 100)));
        Assert.NotNull(ex.Position);
    }
}
