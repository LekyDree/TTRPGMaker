namespace TTRPGMaker.Formulas;

/// <summary>
/// Base type for every node in a formula's Abstract Syntax Tree (AST).
///
/// The AST is a tree representation of a formula that captures its
/// *structure* - which operations apply to which sub-expressions, and
/// in what order. For example, the formula:
///
///     (Strength.Score - 10) / 2
///
/// becomes a tree like:
///
///     BinaryOp("/")
///       ├── BinaryOp("-")
///       │     ├── AttributeReference(Strength, Score)
///       │     └── NumberLiteral(10)
///       └── NumberLiteral(2)
///
/// The <see cref="Evaluator"/> walks this tree and computes a final
/// <see cref="FormulaValue"/>.
///
/// Every node carries a <c>Position</c> (character index in the original
/// formula text) so that runtime errors - like dividing by zero - can
/// point back to the exact spot in the formula that caused them.
/// </summary>
public abstract record AstNode
{
    public required int Position { get; init; }
}

/// <summary>A literal number, e.g. <c>42</c> or <c>3.14</c>.</summary>
public sealed record NumberLiteral(double Value) : AstNode;

/// <summary>A literal piece of text, e.g. <c>"Medium"</c>.</summary>
public sealed record StringLiteral(string Value) : AstNode;

/// <summary>A literal true/false, e.g. <c>true</c>.</summary>
public sealed record BooleanLiteral(bool Value) : AstNode;

/// <summary>
/// A reference to another attribute's value, written as
/// <c>[AbilityName].[AttributeName]</c> or <c>this.[AttributeName]</c>.
///
/// <c>AbilityName</c> is the name inside the first brackets, or null for
/// <c>this</c> (the ability that owns the formula). Keeping "this" as null
/// rather than the string "this" means an ability that is literally named
/// "this" can still be referenced, as <c>[this].[X]</c>.
/// </summary>
public sealed record AttributeReference(string? AbilityName, string AttributeName) : AstNode;

/// <summary>
/// A two-operand operation: math (<c>+ - * / %</c>), comparison
/// (<c>== != &gt; &lt; &gt;= &lt;=</c>), string concatenation (<c>&amp;</c>),
/// or boolean logic (<c>and</c> / <c>or</c>).
///
/// <c>Operator</c> is the token type of the operator, e.g.
/// <see cref="TokenType.Plus"/> or <see cref="TokenType.And"/>.
/// </summary>
public sealed record BinaryOp(TokenType Operator, AstNode Left, AstNode Right) : AstNode;

/// <summary>
/// A one-operand operation. Currently used for unary minus
/// (<c>-Strength.Modifier</c>) and <c>not</c> (<c>not Health.IsAlive</c>).
/// </summary>
public sealed record UnaryOp(TokenType Operator, AstNode Operand) : AstNode;

/// <summary>
/// A call to one of the built-in functions, e.g. <c>floor(Strength.Score / 2)</c>
/// or <c>max(0, Speed.Base - Encumbrance.Penalty)</c>.
/// </summary>
public sealed record FunctionCall(string Name, List<AstNode> Arguments) : AstNode;

/// <summary>
/// An <c>if / then / else</c> expression. All three parts are themselves
/// expressions (any <see cref="AstNode"/>), which is what allows nesting:
/// the <c>Then</c> or <c>Else</c> branch can itself be another
/// <see cref="IfExpression"/>. Chained <c>else if</c> is just an
/// <see cref="IfExpression"/> sitting in the <c>Else</c> slot.
/// </summary>
public sealed record IfExpression(AstNode Condition, AstNode Then, AstNode Else) : AstNode;
