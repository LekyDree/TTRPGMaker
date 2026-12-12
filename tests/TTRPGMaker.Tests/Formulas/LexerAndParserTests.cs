using TTRPGMaker.Formulas;
using Xunit;

namespace TTRPGMaker.Tests.Formulas;

public class LexerAndParserTests
{
    /// <summary>Helper: lex + parse a formula string into an AST.</summary>
    private static AstNode Parse(string formula)
    {
        var tokens = new Lexer(formula).Tokenize();
        return new Parser(tokens).ParseFormula();
    }

    [Fact]
    public void ParsesSimpleArithmeticWithCorrectPrecedence()
    {
        // 2 + 3 * 4 should parse as 2 + (3 * 4), not (2 + 3) * 4
        var ast = Parse("2 + 3 * 4");

        var plus = Assert.IsType<BinaryOp>(ast);
        Assert.Equal(TokenType.Plus, plus.Operator);
        Assert.IsType<NumberLiteral>(plus.Left);

        var times = Assert.IsType<BinaryOp>(plus.Right);
        Assert.Equal(TokenType.Star, times.Operator);
    }

    [Fact]
    public void ParsesAttributeReferences()
    {
        var ast = Parse("this.[Base] + [Strength].[Modifier]");

        var plus = Assert.IsType<BinaryOp>(ast);
        var left = Assert.IsType<AttributeReference>(plus.Left);
        var right = Assert.IsType<AttributeReference>(plus.Right);

        Assert.Null(left.AbilityName);
        Assert.Equal("Base", left.AttributeName);
        Assert.Equal("Strength", right.AbilityName);
        Assert.Equal("Modifier", right.AttributeName);
    }

    [Fact]
    public void ParsesNestedIfElseAsDanglingElseToNearestIf()
    {
        // else-if chains parse as nested IfExpressions in the Else branch
        var ast = Parse("if [a].[b] > 20 then \"Large\" else if [a].[b] > 10 then \"Medium\" else \"Small\"");

        var outer = Assert.IsType<IfExpression>(ast);
        Assert.IsType<StringLiteral>(outer.Then);

        var inner = Assert.IsType<IfExpression>(outer.Else);
        Assert.IsType<StringLiteral>(inner.Then);
        Assert.IsType<StringLiteral>(inner.Else);
    }

    [Fact]
    public void ParsesFunctionCallsWithMultipleArguments()
    {
        var ast = Parse("max(0, [a].[b] - [c].[d])");

        var call = Assert.IsType<FunctionCall>(ast);
        Assert.Equal("max", call.Name);
        Assert.Equal(2, call.Arguments.Count);
        Assert.IsType<NumberLiteral>(call.Arguments[0]);
        Assert.IsType<BinaryOp>(call.Arguments[1]);
    }

    [Fact]
    public void ConcatenationIsLeftAssociative()
    {
        var ast = Parse("\"a\" & \"b\" & \"c\"");

        // Should be ("a" & "b") & "c"
        var outer = Assert.IsType<BinaryOp>(ast);
        Assert.Equal(TokenType.Concat, outer.Operator);
        Assert.IsType<StringLiteral>(outer.Right);

        var innerLeft = Assert.IsType<BinaryOp>(outer.Left);
        Assert.Equal(TokenType.Concat, innerLeft.Operator);
    }

    [Fact]
    public void ThrowsFriendlyErrorForUnterminatedString()
    {
        var ex = Assert.Throws<FormulaException>(() => Parse("\"unterminated"));
        Assert.Contains("closing quote", ex.Message);
    }

    [Fact]
    public void ThrowsFriendlyErrorForMissingThen()
    {
        var ex = Assert.Throws<FormulaException>(() => Parse("if [a].[b] > 1 else \"x\""));
        Assert.Contains("'then'", ex.Message);
    }

    [Fact]
    public void ThrowsFriendlyErrorForBareIdentifier()
    {
        // "Strength" by itself isn't valid - must be [Strength].[Something]
        var ex = Assert.Throws<FormulaException>(() => Parse("Strength + 1"));
        Assert.Contains("by itself isn't something I can use", ex.Message);
    }
}
