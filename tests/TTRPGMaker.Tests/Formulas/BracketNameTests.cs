using TTRPGMaker.Formulas;
using Xunit;

namespace TTRPGMaker.Tests.Formulas;

public class BracketNameTests
{
    private static AstNode Parse(string formula) => new Parser(new Lexer(formula).Tokenize()).ParseFormula();

    [Fact]
    public void NamesCanContainSpacesAndSymbols()
    {
        var reference = Assert.IsType<AttributeReference>(Parse("[Fireball (2)].[Max HP]"));

        Assert.Equal("Fireball (2)", reference.AbilityName);
        Assert.Equal("Max HP", reference.AttributeName);
    }

    [Fact]
    public void EscapedBracketAndBackslashInsideNames()
    {
        var reference = Assert.IsType<AttributeReference>(Parse(@"[a\]b].[c\\d]"));

        Assert.Equal("a]b", reference.AbilityName);
        Assert.Equal(@"c\d", reference.AttributeName);
    }

    [Fact]
    public void ThisIsASelfReferenceButBracketedThisIsAnAbilityNamedThis()
    {
        var self = Assert.IsType<AttributeReference>(Parse("this.[Score]"));
        var named = Assert.IsType<AttributeReference>(Parse("[this].[Score]"));

        Assert.Null(self.AbilityName);
        Assert.Equal("this", named.AbilityName);
    }

    [Fact]
    public void NameTokenCoversItsWholeSourceText()
    {
        var tokens = new Lexer(@"1 + [a\]b].[c]").Tokenize();
        var name = tokens.First(t => t.Type == TokenType.Name);

        Assert.Equal(4, name.Position);
        Assert.Equal(@"[a\]b]", name.Text);
        Assert.Equal("a]b", name.StringValue);
    }

    [Theory]
    [InlineData("Strength.Score", "Did you mean [Strength].[Score]?")]
    [InlineData("[Strength].Score", "like [Strength].[Score]")]
    [InlineData("this.Score", "like this.[Score]")]
    public void UnbracketedNamesGiveAHint(string formula, string expectedHint)
    {
        var ex = Assert.Throws<FormulaException>(() => Parse(formula));
        Assert.Contains(expectedHint, ex.Message);
    }

    [Theory]
    [InlineData("[Strength", "closing bracket")]
    [InlineData("[]", "can't be empty")]
    [InlineData("[Strength]", "needs an attribute after it")]
    [InlineData("this", "needs an attribute after it")]
    [InlineData(@"[a\x].[b]", "isn't a recognized way to escape")]
    [InlineData("1 ] 2", "doesn't close anything")]
    public void MalformedNamesThrowFriendlyErrors(string formula, string expected)
    {
        var ex = Assert.Throws<FormulaException>(() => Parse(formula));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void FunctionsStayBare()
    {
        var call = Assert.IsType<FunctionCall>(Parse("floor([Strength].[Score] / 2)"));
        Assert.Equal("floor", call.Name);
    }
}
