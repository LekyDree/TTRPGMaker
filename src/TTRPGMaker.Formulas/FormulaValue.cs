using TTRPGMaker.Domain;

namespace TTRPGMaker.Formulas;

/// <summary>
/// Represents a value produced while evaluating a formula. This is the
/// "everything" type that flows through the evaluator - every literal,
/// reference, and sub-expression evaluates down to one of these.
///
/// We only need three runtime shapes even though attributes have four
/// declared types (Number, String, Boolean, Enum). An "Enum" attribute's
/// value is just a string that happens to be restricted to a list of
/// valid options - that restriction is checked separately, not baked
/// into the runtime value itself.
///
/// This is modeled as an abstract record with three sealed subtypes.
/// C# doesn't have built-in union types, but this pattern gets us very
/// close: you can pattern-match on the concrete type with a switch
/// expression, and the compiler will warn you if you forget a case.
/// </summary>
public abstract record FormulaValue
{
    /// <summary>A numeric result, e.g. from math or a number attribute.</summary>
    public sealed record Number(double Value) : FormulaValue;

    /// <summary>A text result - used for both String and Enum attribute types.</summary>
    public sealed record Text(string Value) : FormulaValue;

    /// <summary>A true/false result.</summary>
    public sealed record Boolean(bool Value) : FormulaValue;

    /// <summary>
    /// A human-readable name for this value's type, used in error messages.
    /// e.g. "a number", "text", "true/false".
    /// </summary>
    public string DescribeType() => this switch
    {
        Number => "a number",
        Text => "text",
        Boolean => "true/false",
        _ => "an unknown value" // unreachable, but keeps the compiler happy
    };

    /// <summary>
    /// A human-readable representation of the value itself, used in error
    /// messages, e.g. "12.5", "\"Medium\"", "true".
    /// </summary>
    public string DescribeValue() => this switch
    {
        Number n => n.Value.ToString("G"),
        Text t => $"\"{t.Value}\"",
        Boolean b => b.Value ? "true" : "false",
        _ => "?"
    };

    /// <summary>
    /// Checks whether this runtime value is compatible with a declared
    /// attribute type. Enum attributes are satisfied by a Text value -
    /// whether it's one of the *allowed* enum options is checked
    /// separately by whoever has the option list (the evaluator doesn't
    /// know about enum options, only about shapes of values).
    /// </summary>
    public bool MatchesAttributeType(AttributeType type) => (this, type) switch
    {
        (Number, AttributeType.Number) => true,
        (Text, AttributeType.String) => true,
        (Text, AttributeType.Enum) => true,
        (Boolean, AttributeType.Boolean) => true,
        _ => false
    };
}
