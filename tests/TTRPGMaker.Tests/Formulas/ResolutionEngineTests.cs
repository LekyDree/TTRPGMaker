using TTRPGMaker.Domain;
using TTRPGMaker.Formulas.Resolution;
using Xunit;

namespace TTRPGMaker.Tests.Formulas;

public class ResolutionEngineTests
{
    private static ResolvableAttribute Plain(string name, AttributeType type, string? value, params string[] options) =>
        new() { Id = Guid.NewGuid(), Name = name, Type = type, Value = value, EnumOptions = options };

    private static ResolvableAttribute Formula(string name, AttributeType type, string formula, params string[] options) =>
        new() { Id = Guid.NewGuid(), Name = name, Type = type, Formula = formula, EnumOptions = options };

    private static ResolvableAbility Ability(string name, params ResolvableAttribute[] attributes) =>
        new() { Id = Guid.NewGuid(), Name = name, Attributes = attributes };

    [Fact]
    public void ResolvesChainsInDependencyOrder()
    {
        // Declared out of order on purpose: Attack depends on Modifier, which depends on Score.
        var attack = Formula("Bonus", AttributeType.Number, "[Strength].[Modifier] + 2");
        var modifier = Formula("Modifier", AttributeType.Number, "floor((this.[Score] - 10) / 2)");
        var score = Plain("Score", AttributeType.Number, "16");

        var engine = new ResolutionEngine(new[] { Ability("Attack", attack), Ability("Strength", modifier, score) });
        var edges = engine.ResolveAll();

        Assert.Equal("3", modifier.Value);
        Assert.Equal("5", attack.Value);
        Assert.Null(attack.FormulaError);
        Assert.Contains(new DependencyEdge(attack.Id, modifier.Id), edges);
        Assert.Contains(new DependencyEdge(modifier.Id, score.Id), edges);
        Assert.Equal(2, edges.Count);
    }

    [Fact]
    public void FormatsResultsLikePlainValues()
    {
        var half = Formula("Half", AttributeType.Number, "5 / 2");
        var whole = Formula("Whole", AttributeType.Number, "10 / 2");
        var flag = Formula("Flag", AttributeType.Boolean, "1 < 2");
        var label = Formula("Label", AttributeType.String, "\"HP \" & this.[Whole]");
        var size = Formula("Size", AttributeType.Enum, "if this.[Flag] then \"Large\" else \"Small\"", "Small", "Large");

        new ResolutionEngine(new[] { Ability("A", half, whole, flag, label, size) }).ResolveAll();

        Assert.Equal("2.5", half.Value);
        Assert.Equal("5", whole.Value);
        Assert.Equal("true", flag.Value);
        Assert.Equal("HP 5", label.Value);
        Assert.Equal("Large", size.Value);
    }

    [Fact]
    public void ErrorsAreRecordedAndPropagateDownstream()
    {
        var broken = Formula("Broken", AttributeType.Number, "[Missing].[X]");
        var downstream = Formula("Down", AttributeType.Number, "this.[Broken] + 1");
        var syntax = Formula("Syntax", AttributeType.Number, "1 +");
        var wrongType = Formula("Wrong", AttributeType.Number, "\"text\"");

        new ResolutionEngine(new[] { Ability("A", broken, downstream, syntax, wrongType) }).ResolveAll();

        Assert.Null(broken.Value);
        Assert.Contains("couldn't find an ability named [Missing]", broken.FormulaError);
        Assert.Null(downstream.Value);
        Assert.Contains("This uses [A].[Broken], which has an error", downstream.FormulaError);
        Assert.Contains("ends unexpectedly", syntax.FormulaError);
        Assert.Contains("expects a number", wrongType.FormulaError);
    }

    [Fact]
    public void CircularReferencesAreErrorsButOthersStillResolve()
    {
        var a = Formula("A", AttributeType.Number, "this.[B] + 1");
        var b = Formula("B", AttributeType.Number, "this.[A] + 1");
        var self = Formula("Self", AttributeType.Number, "this.[Self]");
        var fine = Formula("Fine", AttributeType.Number, "2 * 2");
        var downstream = Formula("Down", AttributeType.Number, "this.[A]");

        new ResolutionEngine(new[] { Ability("X", a, b, self, fine, downstream) }).ResolveAll();

        Assert.Contains("circular reference between", a.FormulaError);
        Assert.Contains("[X].[A]", a.FormulaError);
        Assert.Contains("[X].[B]", b.FormulaError);
        Assert.Contains("uses its own value", self.FormulaError);
        Assert.Contains("which has an error", downstream.FormulaError);
        Assert.Equal("4", fine.Value);
    }

    [Fact]
    public void ResolveDownstreamOnlyTouchesAffectedFormulas()
    {
        var score = Plain("Score", AttributeType.Number, "10");
        var modifier = Formula("Modifier", AttributeType.Number, "floor((this.[Score] - 10) / 2)");
        var unrelated = Formula("Unrelated", AttributeType.Number, "1 + 1");
        var ability = Ability("Strength", score, modifier, unrelated);

        var engine = new ResolutionEngine(new[] { ability });
        var edges = engine.ResolveAll();
        Assert.Equal("0", modifier.Value);

        // Pretend Unrelated's stored value is stale; a downstream resolve from Score must not touch it.
        unrelated.Value = "stale";
        score.Value = "18";
        new ResolutionEngine(new[] { ability }).ResolveDownstream(new[] { score.Id }, edges);

        Assert.Equal("4", modifier.Value);
        Assert.Equal("stale", unrelated.Value);
    }

    [Fact]
    public void ReferencedPlainValuesConvertByType()
    {
        var flag = Plain("Flag", AttributeType.Boolean, "true");
        var text = Plain("Text", AttributeType.String, null);
        var choice = Plain("Choice", AttributeType.Enum, "Big", "Big", "Small");
        var result = Formula("Result", AttributeType.String, "if this.[Flag] then this.[Choice] & this.[Text] else \"no\"");

        new ResolutionEngine(new[] { Ability("A", flag, text, choice, result) }).ResolveAll();

        Assert.Equal("Big", result.Value);
    }

    [Fact]
    public void TextResultsLongerThanTheLimitAreErrors()
    {
        var text = Formula("Long", AttributeType.String, "\"abcdef\"");

        new ResolutionEngine(new[] { Ability("A", text) }, maxValueLength: 5).ResolveAll();

        Assert.Null(text.Value);
        Assert.Contains("longer than 5 characters", text.FormulaError);
    }
}
