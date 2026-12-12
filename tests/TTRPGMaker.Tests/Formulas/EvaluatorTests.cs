using TTRPGMaker.Domain;
using TTRPGMaker.Formulas;
using Xunit;

namespace TTRPGMaker.Tests.Formulas;

public class EvaluatorTests
{
    /// <summary>
    /// Helper: lex + parse + evaluate a formula in the context of a tiny
    /// fake character with Strength, Agility, Acrobatics, and Health
    /// abilities.
    /// </summary>
    private static FormulaValue Evaluate(
        string formula,
        string selfAbility,
        AttributeType expectedType,
        IReadOnlyList<string>? enumOptions = null)
    {
        var abilities = new Dictionary<string, Dictionary<string, FormulaValue>>
        {
            ["Strength"] = new()
            {
                ["Score"] = new FormulaValue.Number(16),
                ["Modifier"] = new FormulaValue.Number(3),
            },
            ["Agility"] = new()
            {
                ["Score"] = new FormulaValue.Number(14),
                ["Modifier"] = new FormulaValue.Number(2),
            },
            ["Acrobatics"] = new()
            {
                ["Base"] = new FormulaValue.Number(1),
            },
            ["Health"] = new()
            {
                ["Current"] = new FormulaValue.Number(0),
                ["Max"] = new FormulaValue.Number(30),
            },
        };

        var tokens = new Lexer(formula).Tokenize();
        var ast = new Parser(tokens).ParseFormula();
        var context = new SimpleFormulaContext(abilities, selfAbility);
        return new Evaluator(context).Evaluate(ast, expectedType, enumOptions);
    }

    [Fact]
    public void EvaluatesArithmeticWithFunctionCall()
    {
        var result = Evaluate("floor(([Strength].[Score] - 10) / 2)", "Strength", AttributeType.Number);

        var number = Assert.IsType<FormulaValue.Number>(result);
        Assert.Equal(3, number.Value);
    }

    [Fact]
    public void ResolvesThisAsTheOwningAbility()
    {
        var result = Evaluate("this.[Base] + [Agility].[Modifier]", "Acrobatics", AttributeType.Number);

        var number = Assert.IsType<FormulaValue.Number>(result);
        Assert.Equal(3, number.Value); // 1 + 2
    }

    [Fact]
    public void ConcatenatesMixedTypesIntoText()
    {
        var result = Evaluate("\"HP: \" & this.[Current] & \" / \" & this.[Max]", "Health", AttributeType.String);

        var text = Assert.IsType<FormulaValue.Text>(result);
        Assert.Equal("HP: 0 / 30", text.Value);
    }

    [Fact]
    public void EvaluatesBooleanComparison()
    {
        var result = Evaluate("this.[Current] > 0", "Health", AttributeType.Boolean);

        var boolean = Assert.IsType<FormulaValue.Boolean>(result);
        Assert.False(boolean.Value);
    }

    [Fact]
    public void EvaluatesNestedIfElseToEnumValue()
    {
        var options = new[] { "Small", "Medium", "Large" };

        var result = Evaluate(
            "if [Strength].[Score] > 20 then \"Large\" else if [Strength].[Score] > 10 then \"Medium\" else \"Small\"",
            "Strength",
            AttributeType.Enum,
            options);

        var text = Assert.IsType<FormulaValue.Text>(result);
        Assert.Equal("Medium", text.Value);
    }

    [Theory]
    [InlineData("[Strenght].[Modifier]", "Did you mean [Strength]?")]
    [InlineData("[Strength].[Modifer]", "Did you mean [Modifier]?")]
    public void SuggestsCorrectionsForTypos(string formula, string expectedSuggestion)
    {
        var ex = Assert.Throws<FormulaException>(
            () => Evaluate(formula, "Acrobatics", AttributeType.Number));

        Assert.Contains(expectedSuggestion, ex.Message);
    }

    [Fact]
    public void PlusOnTextSuggestsConcatOperator()
    {
        var ex = Assert.Throws<FormulaException>(
            () => Evaluate("\"HP: \" + this.[Current]", "Health", AttributeType.String));

        Assert.Contains("'&' instead of '+'", ex.Message);
    }

    [Fact]
    public void DivisionByZeroThrowsFriendlyError()
    {
        var ex = Assert.Throws<FormulaException>(
            () => Evaluate("this.[Current] / 0", "Health", AttributeType.Number));

        Assert.Contains("divides by zero", ex.Message);
    }

    [Fact]
    public void WrongFunctionArgumentCountThrows()
    {
        var ex = Assert.Throws<FormulaException>(
            () => Evaluate("floor(1, 2)", "Health", AttributeType.Number));

        Assert.Contains("takes 1 argument", ex.Message);
    }

    [Fact]
    public void UnknownFunctionSuggestsClosestMatch()
    {
        var ex = Assert.Throws<FormulaException>(
            () => Evaluate("flor(1.5)", "Health", AttributeType.Number));

        Assert.Contains("Did you mean 'floor'?", ex.Message);
    }

    [Fact]
    public void ResultNotInEnumOptionsThrows()
    {
        var ex = Assert.Throws<FormulaException>(
            () => Evaluate("\"Huge\"", "Strength", AttributeType.Enum, new[] { "Small", "Medium", "Large" }));

        Assert.Contains("not one of this attribute's options", ex.Message);
    }

    [Fact]
    public void ResultTypeMismatchThrows()
    {
        // This formula produces a number, but we're saying the attribute is a string
        var ex = Assert.Throws<FormulaException>(
            () => Evaluate("[Strength].[Score]", "Strength", AttributeType.String));

        Assert.Contains("expects text", ex.Message);
    }
}
