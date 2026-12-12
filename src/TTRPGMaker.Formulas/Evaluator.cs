using System.Globalization;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Formulas;

/// <summary>
/// Walks an <see cref="AstNode"/> tree and computes its
/// <see cref="FormulaValue"/> result.
///
/// <para><b>Important:</b> this evaluator computes a single formula given
/// the *already-known* values of everything it references (via
/// <see cref="IFormulaContext"/>). It does not itself recursively evaluate
/// other attributes' formulas. In the full system, a separate resolution
/// service walks the attribute dependency graph in topological order,
/// evaluating each formula once its dependencies are already resolved,
/// and feeding those results into the context for the next formula. That
/// design is also what keeps circular references from causing infinite
/// recursion here - cycles are detected and rejected when the dependency
/// graph is built, before any evaluation happens.</para>
/// </summary>
public sealed class Evaluator
{
    private readonly IFormulaContext _context;

    public Evaluator(IFormulaContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Evaluates a formula and checks that its result matches the
    /// attribute type it's assigned to.
    /// </summary>
    /// <param name="root">The parsed formula.</param>
    /// <param name="expectedType">The declared type of the attribute this formula belongs to.</param>
    /// <param name="enumOptions">
    /// If <paramref name="expectedType"/> is <see cref="AttributeType.Enum"/>,
    /// the list of valid option values for that attribute. The formula's
    /// result must be one of these. Ignored for other types.
    /// </param>
    public FormulaValue Evaluate(AstNode root, AttributeType expectedType, IReadOnlyList<string>? enumOptions = null)
    {
        var result = EvaluateNode(root);

        if (!result.MatchesAttributeType(expectedType))
        {
            throw new FormulaException(
                $"This attribute expects {DescribeAttributeType(expectedType)}, but this " +
                $"formula produces {result.DescribeType()} ({result.DescribeValue()}). " +
                "If this formula has an if/then/else, make sure every branch returns " +
                $"{DescribeAttributeType(expectedType)}.",
                root.Position);
        }

        if (expectedType == AttributeType.Enum && enumOptions is not null)
        {
            var text = ((FormulaValue.Text)result).Value;

            if (!enumOptions.Contains(text))
            {
                throw new FormulaException(
                    $"This formula produces \"{text}\", but that's not one of this " +
                    $"attribute's options ({string.Join(", ", enumOptions.Select(o => $"\"{o}\""))}).",
                    root.Position);
            }
        }

        return result;
    }

    // ----- Tree walk -----

    private FormulaValue EvaluateNode(AstNode node) => node switch
    {
        NumberLiteral n => new FormulaValue.Number(n.Value),
        StringLiteral s => new FormulaValue.Text(s.Value),
        BooleanLiteral b => new FormulaValue.Boolean(b.Value),
        AttributeReference r => EvaluateReference(r),
        UnaryOp u => EvaluateUnary(u),
        BinaryOp b => EvaluateBinary(b),
        FunctionCall f => EvaluateFunctionCall(f),
        IfExpression i => EvaluateIf(i),
        _ => throw new FormulaException("Internal error: unknown formula node type.", node.Position)
    };

    private FormulaValue EvaluateReference(AttributeReference node)
    {
        if (_context.TryResolve(node.AbilityName, node.AttributeName, out var value))
        {
            return value;
        }

        var knownAbilities = _context.GetKnownAbilityNames();

        if (node.AbilityName is not null && !knownAbilities.Contains(node.AbilityName))
        {
            var suggestion = NameSuggester.SuggestClosest(node.AbilityName, knownAbilities);

            string message = suggestion is not null
                ? $"I couldn't find an ability named [{node.AbilityName}]. Did you mean [{suggestion}]?"
                : $"I couldn't find an ability named [{node.AbilityName}].";

            throw new FormulaException(message, node.Position);
        }

        // The ability exists, but it doesn't have this attribute.
        var knownAttributes = _context.GetAttributeNames(node.AbilityName);
        var attrSuggestion = NameSuggester.SuggestClosest(node.AttributeName, knownAttributes);

        string abilityLabel = node.AbilityName is null ? "This ability" : $"[{node.AbilityName}]";

        string attrMessage = attrSuggestion is not null
            ? $"{abilityLabel} doesn't have an attribute named [{node.AttributeName}]. Did you mean [{attrSuggestion}]?"
            : $"{abilityLabel} doesn't have an attribute named [{node.AttributeName}].";

        throw new FormulaException(attrMessage, node.Position);
    }

    private FormulaValue EvaluateUnary(UnaryOp node)
    {
        var operand = EvaluateNode(node.Operand);

        return node.Operator switch
        {
            TokenType.Minus when operand is FormulaValue.Number n =>
                new FormulaValue.Number(-n.Value),

            TokenType.Minus =>
                throw new FormulaException(
                    $"'-' negates a number, but this is {operand.DescribeType()} " +
                    $"({operand.DescribeValue()}).",
                    node.Position),

            TokenType.Not when operand is FormulaValue.Boolean b =>
                new FormulaValue.Boolean(!b.Value),

            TokenType.Not =>
                throw new FormulaException(
                    $"'not' flips a true/false value, but this is {operand.DescribeType()} " +
                    $"({operand.DescribeValue()}).",
                    node.Position),

            _ => throw new FormulaException("Internal error: unknown unary operator.", node.Position)
        };
    }

    private FormulaValue EvaluateBinary(BinaryOp node)
    {
        var left = EvaluateNode(node.Left);
        var right = EvaluateNode(node.Right);

        return node.Operator switch
        {
            TokenType.Plus => EvaluateArithmetic(node, left, right, "+", (a, b) => a + b),
            TokenType.Minus => EvaluateArithmetic(node, left, right, "-", (a, b) => a - b),
            TokenType.Star => EvaluateArithmetic(node, left, right, "*", (a, b) => a * b),
            TokenType.Slash => EvaluateDivision(node, left, right),
            TokenType.Percent => EvaluateModulo(node, left, right),

            TokenType.Concat => new FormulaValue.Text(ToDisplayString(left) + ToDisplayString(right)),

            TokenType.Equal => EvaluateEquality(node, left, right, negate: false),
            TokenType.NotEqual => EvaluateEquality(node, left, right, negate: true),

            TokenType.Greater => EvaluateOrderingComparison(node, left, right, ">", (a, b) => a > b),
            TokenType.Less => EvaluateOrderingComparison(node, left, right, "<", (a, b) => a < b),
            TokenType.GreaterOrEqual => EvaluateOrderingComparison(node, left, right, ">=", (a, b) => a >= b),
            TokenType.LessOrEqual => EvaluateOrderingComparison(node, left, right, "<=", (a, b) => a <= b),

            TokenType.And => EvaluateLogic(node, left, right, "and", (a, b) => a && b),
            TokenType.Or => EvaluateLogic(node, left, right, "or", (a, b) => a || b),

            _ => throw new FormulaException("Internal error: unknown binary operator.", node.Position)
        };
    }

    private FormulaValue EvaluateArithmetic(
        BinaryOp node, FormulaValue left, FormulaValue right, string symbol, Func<double, double, double> op)
    {
        if (left is FormulaValue.Number l && right is FormulaValue.Number r)
        {
            return new FormulaValue.Number(op(l.Value, r.Value));
        }

        string hint = symbol == "+"
            ? " If you're trying to join text together, use '&' instead of '+'."
            : "";

        throw new FormulaException(
            $"'{symbol}' works with numbers, but " +
            $"{DescribeMismatch(left, right)}.{hint}",
            node.Position);
    }

    private FormulaValue EvaluateDivision(BinaryOp node, FormulaValue left, FormulaValue right)
    {
        if (left is FormulaValue.Number l && right is FormulaValue.Number r)
        {
            if (r.Value == 0)
            {
                throw new FormulaException(
                    "This formula divides by zero - the right side of '/' resolved to 0.",
                    node.Position);
            }

            return new FormulaValue.Number(l.Value / r.Value);
        }

        throw new FormulaException(
            $"'/' divides numbers, but {DescribeMismatch(left, right)}.",
            node.Position);
    }

    private FormulaValue EvaluateModulo(BinaryOp node, FormulaValue left, FormulaValue right)
    {
        if (left is FormulaValue.Number l && right is FormulaValue.Number r)
        {
            if (r.Value == 0)
            {
                throw new FormulaException(
                    "This formula uses '%' with zero on the right side, which isn't allowed.",
                    node.Position);
            }

            return new FormulaValue.Number(l.Value % r.Value);
        }

        throw new FormulaException(
            $"'%' works with numbers, but {DescribeMismatch(left, right)}.",
            node.Position);
    }

    private FormulaValue EvaluateEquality(BinaryOp node, FormulaValue left, FormulaValue right, bool negate)
    {
        bool? equal = (left, right) switch
        {
            (FormulaValue.Number l, FormulaValue.Number r) => l.Value == r.Value,
            (FormulaValue.Text l, FormulaValue.Text r) => l.Value == r.Value,
            (FormulaValue.Boolean l, FormulaValue.Boolean r) => l.Value == r.Value,
            _ => null
        };

        if (equal is null)
        {
            string symbol = negate ? "!=" : "==";
            throw new FormulaException(
                $"'{symbol}' can only compare two values of the same kind, but " +
                $"{DescribeMismatch(left, right)}.",
                node.Position);
        }

        return new FormulaValue.Boolean(negate ? !equal.Value : equal.Value);
    }

    private FormulaValue EvaluateOrderingComparison(
        BinaryOp node, FormulaValue left, FormulaValue right, string symbol, Func<double, double, bool> op)
    {
        if (left is FormulaValue.Number l && right is FormulaValue.Number r)
        {
            return new FormulaValue.Boolean(op(l.Value, r.Value));
        }

        throw new FormulaException(
            $"'{symbol}' compares numbers, but {DescribeMismatch(left, right)}.",
            node.Position);
    }

    private FormulaValue EvaluateLogic(
        BinaryOp node, FormulaValue left, FormulaValue right, string word, Func<bool, bool, bool> op)
    {
        if (left is FormulaValue.Boolean l && right is FormulaValue.Boolean r)
        {
            return new FormulaValue.Boolean(op(l.Value, r.Value));
        }

        throw new FormulaException(
            $"'{word}' combines true/false values, but {DescribeMismatch(left, right)}.",
            node.Position);
    }

    private FormulaValue EvaluateIf(IfExpression node)
    {
        var condition = EvaluateNode(node.Condition);

        if (condition is not FormulaValue.Boolean cond)
        {
            throw new FormulaException(
                $"The condition after 'if' must be true or false, but this is " +
                $"{condition.DescribeType()} ({condition.DescribeValue()}).",
                node.Condition.Position);
        }

        return cond.Value ? EvaluateNode(node.Then) : EvaluateNode(node.Else);
    }

    private FormulaValue EvaluateFunctionCall(FunctionCall node)
    {
        if (!Functions.TryGetValue(node.Name, out var function))
        {
            var suggestion = NameSuggester.SuggestClosest(node.Name, Functions.Keys);

            string message = suggestion is not null
                ? $"'{node.Name}' isn't a function I know. Did you mean '{suggestion}'?"
                : $"'{node.Name}' isn't a function I know. Available functions: " +
                  string.Join(", ", Functions.Keys.Select(k => $"{k}()"));

            throw new FormulaException(message, node.Position);
        }

        if (node.Arguments.Count != function.ArgCount)
        {
            string plural = function.ArgCount == 1 ? "argument" : "arguments";
            throw new FormulaException(
                $"'{node.Name}()' takes {function.ArgCount} {plural}, but this has " +
                $"{node.Arguments.Count}.",
                node.Position);
        }

        var args = new double[node.Arguments.Count];

        for (int i = 0; i < node.Arguments.Count; i++)
        {
            var argValue = EvaluateNode(node.Arguments[i]);

            if (argValue is not FormulaValue.Number argNumber)
            {
                throw new FormulaException(
                    $"'{node.Name}()' expects numbers, but argument {i + 1} is " +
                    $"{argValue.DescribeType()} ({argValue.DescribeValue()}).",
                    node.Arguments[i].Position);
            }

            args[i] = argNumber.Value;
        }

        return new FormulaValue.Number(function.Implementation(args));
    }

    // ----- Helpers -----

    /// <summary>
    /// Converts any value to a plain-text representation, used by the
    /// '&amp;' concatenation operator so it can join numbers, text, and
    /// booleans together (e.g. <c>"HP: " &amp; Health.Current</c>).
    /// </summary>
    private static string ToDisplayString(FormulaValue value) => value switch
    {
        FormulaValue.Number n => n.Value.ToString("G", CultureInfo.InvariantCulture),
        FormulaValue.Text t => t.Value,
        FormulaValue.Boolean b => b.Value ? "true" : "false",
        _ => ""
    };

    /// <summary>
    /// Builds the "left side is X, right side is Y" portion of a type
    /// mismatch error message.
    /// </summary>
    private static string DescribeMismatch(FormulaValue left, FormulaValue right) =>
        $"the left side is {left.DescribeType()} ({left.DescribeValue()}) and the right " +
        $"side is {right.DescribeType()} ({right.DescribeValue()})";

    private static string DescribeAttributeType(AttributeType type) => type switch
    {
        AttributeType.Number => "a number",
        AttributeType.String => "text",
        AttributeType.Boolean => "true/false",
        AttributeType.Enum => "one of this attribute's allowed options",
        _ => "a value"
    };

    /// <summary>
    /// The built-in math functions available to formulas, as discussed:
    /// floor, ceil, round, abs (one argument), and min, max (two arguments).
    /// </summary>
    private static readonly Dictionary<string, (int ArgCount, Func<double[], double> Implementation)> Functions = new()
    {
        ["floor"] = (1, args => Math.Floor(args[0])),
        ["ceil"] = (1, args => Math.Ceiling(args[0])),
        ["round"] = (1, args => Math.Round(args[0], MidpointRounding.AwayFromZero)),
        ["abs"] = (1, args => Math.Abs(args[0])),
        ["min"] = (2, args => Math.Min(args[0], args[1])),
        ["max"] = (2, args => Math.Max(args[0], args[1])),
    };
}
