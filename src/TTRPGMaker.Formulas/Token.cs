namespace TTRPGMaker.Formulas;

/// <summary>
/// Every kind of token the lexer can produce from a formula string.
///
/// Keywords (if/then/else/and/or/not/true/false) get their own types
/// rather than being generic "Identifier" tokens. This means the parser
/// can recognize them with a simple type check, and it also means a
/// formula can't accidentally use one of these words as an ability or
/// attribute name (the lexer would tokenize it as the keyword, not an
/// identifier) - we'll surface that as a friendly error if it happens.
/// </summary>
public enum TokenType
{
    // Literals
    Number,
    String,
    Identifier, // bare word: a function name, or the 'this' keyword
    Name,       // [Bracketed Name]: an ability or attribute name

    // Keywords
    If,
    Then,
    Else,
    And,
    Or,
    Not,
    True,
    False,

    // Punctuation
    Dot,        // .
    LParen,     // (
    RParen,     // )
    Comma,      // ,

    // Operators
    Plus,           // +
    Minus,          // -
    Star,           // *
    Slash,          // /
    Percent,        // %
    Concat,         // &
    Equal,          // ==
    NotEqual,       // !=
    Greater,        // >
    Less,           // <
    GreaterOrEqual, // >=
    LessOrEqual,    // <=

    EndOfFile
}

/// <summary>
/// A single token produced by the <see cref="Lexer"/>.
///
/// <para><c>Text</c> is always the raw source text of the token (useful
/// for error messages - e.g. showing the user exactly what they typed).</para>
///
/// <para><c>NumberValue</c> is only populated for <see cref="TokenType.Number"/>
/// tokens, and <c>StringValue</c> for <see cref="TokenType.String"/> and
/// <see cref="TokenType.Name"/> tokens - they hold the *parsed* value (e.g. the string token
/// <c>"Hello"</c> has Text = <c>"\"Hello\""</c> but StringValue = <c>"Hello"</c>,
/// with the quotes stripped off).</para>
///
/// <para><c>Position</c> is the zero-based character index in the original
/// formula where this token starts. Used for pointing to the location of
/// an error. The token covers exactly <c>Text.Length</c> characters of the
/// source, which <see cref="FormulaRewriter"/> relies on.</para>
/// </summary>
public sealed record Token(
    TokenType Type,
    string Text,
    int Position,
    double? NumberValue = null,
    string? StringValue = null
);
