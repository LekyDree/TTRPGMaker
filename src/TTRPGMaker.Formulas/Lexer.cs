using System.Globalization;
using System.Text;

namespace TTRPGMaker.Formulas;

/// <summary>
/// Converts a raw formula string into a list of <see cref="Token"/>s.
///
/// The lexer doesn't know anything about formula *structure* (it has no
/// idea that "if" needs a matching "then") - it just chops the input into
/// the smallest meaningful pieces. The <see cref="Parser"/> is what gives
/// those pieces structure.
///
/// Usage: <c>new Lexer(source).Tokenize()</c>
/// </summary>
public sealed class Lexer
{
    private readonly string _source;
    private int _pos;

    public Lexer(string source)
    {
        _source = source;
    }

    /// <summary>
    /// A lookup of reserved words to their keyword token type. Any
    /// identifier-shaped text that matches one of these (case-sensitive)
    /// becomes a keyword token instead of an Identifier token.
    /// </summary>
    private static readonly Dictionary<string, TokenType> Keywords = new()
    {
        ["if"] = TokenType.If,
        ["then"] = TokenType.Then,
        ["else"] = TokenType.Else,
        ["and"] = TokenType.And,
        ["or"] = TokenType.Or,
        ["not"] = TokenType.Not,
        ["true"] = TokenType.True,
        ["false"] = TokenType.False,
    };

    /// <summary>
    /// Tokenizes the entire source string, ending with a single
    /// <see cref="TokenType.EndOfFile"/> token. Having an explicit EOF
    /// token simplifies the parser - it can always look at "the next
    /// token" without separately checking "are we out of tokens?".
    /// </summary>
    public List<Token> Tokenize()
    {
        var tokens = new List<Token>();

        while (true)
        {
            SkipWhitespaceAndComments();

            if (IsAtEnd)
            {
                tokens.Add(new Token(TokenType.EndOfFile, "", _pos));
                break;
            }

            tokens.Add(ReadNextToken());
        }

        return tokens;
    }

    // ----- Character-level helpers -----

    private bool IsAtEnd => _pos >= _source.Length;

    /// <summary>The character at the current position, without consuming it.</summary>
    private char Current => _source[_pos];

    /// <summary>The character one past the current position, or '\0' if none.</summary>
    private char Peek(int offset = 1) =>
        _pos + offset < _source.Length ? _source[_pos + offset] : '\0';

    /// <summary>Consumes and returns the current character, advancing position by one.</summary>
    private char Advance() => _source[_pos++];

    /// <summary>
    /// If the current character matches <paramref name="expected"/>, consumes
    /// it and returns true. Otherwise leaves the position unchanged and
    /// returns false. Used for two-character operators like "==" and ">=".
    /// </summary>
    private bool Match(char expected)
    {
        if (IsAtEnd || Current != expected) return false;
        _pos++;
        return true;
    }

    private void SkipWhitespaceAndComments()
    {
        while (!IsAtEnd)
        {
            if (char.IsWhiteSpace(Current))
            {
                _pos++;
            }
            else if (Current == '/' && Peek() == '/')
            {
                // Line comment - skip to end of line (or end of input)
                while (!IsAtEnd && Current != '\n') _pos++;
            }
            else
            {
                break;
            }
        }
    }

    // ----- Token readers -----

    private Token ReadNextToken()
    {
        int start = _pos;
        char c = Advance();

        return c switch
        {
            '.' => new Token(TokenType.Dot, ".", start),
            '(' => new Token(TokenType.LParen, "(", start),
            ')' => new Token(TokenType.RParen, ")", start),
            ',' => new Token(TokenType.Comma, ",", start),
            '+' => new Token(TokenType.Plus, "+", start),
            '-' => new Token(TokenType.Minus, "-", start),
            '*' => new Token(TokenType.Star, "*", start),
            '/' => new Token(TokenType.Slash, "/", start),
            '%' => new Token(TokenType.Percent, "%", start),
            '&' => new Token(TokenType.Concat, "&", start),

            '=' => ReadEquals(start),
            '!' => ReadBang(start),
            '>' => Match('=')
                ? new Token(TokenType.GreaterOrEqual, ">=", start)
                : new Token(TokenType.Greater, ">", start),
            '<' => Match('=')
                ? new Token(TokenType.LessOrEqual, "<=", start)
                : new Token(TokenType.Less, "<", start),

            '"' => ReadString(start),
            '[' => ReadName(start),
            ']' => throw new FormulaException(
                "This ']' doesn't close anything. Names go in square brackets, like [Strength].[Score].",
                start),

            _ when char.IsDigit(c) => ReadNumber(start),
            _ when char.IsLetter(c) || c == '_' => ReadIdentifierOrKeyword(start),

            _ => throw new FormulaException(
                $"I don't understand the character '{c}' here. " +
                "Check for typos or stray symbols.",
                start)
        };
    }

    private Token ReadEquals(int start)
    {
        if (Match('='))
        {
            return new Token(TokenType.Equal, "==", start);
        }

        throw new FormulaException(
            "A single '=' isn't valid here - did you mean '==' to compare two values?",
            start);
    }

    private Token ReadBang(int start)
    {
        if (Match('='))
        {
            return new Token(TokenType.NotEqual, "!=", start);
        }

        throw new FormulaException(
            "A '!' on its own isn't valid - did you mean '!=' to check that two values " +
            "are different, or 'not' to flip a true/false value?",
            start);
    }

    /// <summary>
    /// Reads a number literal. Supports plain integers (42) and decimals
    /// (3.14). Does not support scientific notation or negative numbers -
    /// a leading "-" is handled by the parser as a unary minus operator,
    /// not as part of the number itself.
    /// </summary>
    private Token ReadNumber(int start)
    {
        while (!IsAtEnd && char.IsDigit(Current)) Advance();

        // Look for a fractional part, but only if it's a digit after the
        // dot - otherwise "3." could be confused with "3 . SomeAbility"
        // (the dot for attribute access). In practice "3." alone is rare,
        // but this keeps the grammar unambiguous.
        if (!IsAtEnd && Current == '.' && char.IsDigit(Peek()))
        {
            Advance(); // consume '.'
            while (!IsAtEnd && char.IsDigit(Current)) Advance();
        }

        string text = _source[start.._pos];
        double value = double.Parse(text, CultureInfo.InvariantCulture);
        return new Token(TokenType.Number, text, start, NumberValue: value);
    }

    /// <summary>
    /// Reads a double-quoted string literal, e.g. "Hello World".
    /// Supports the escape sequences \" (literal quote) and \\ (literal
    /// backslash). Throws a friendly error if the closing quote is missing.
    /// </summary>
    private Token ReadString(int start)
    {
        var sb = new StringBuilder();

        while (true)
        {
            if (IsAtEnd)
            {
                throw new FormulaException(
                    "This text is missing a closing quote (\"). " +
                    "Every piece of text needs to start and end with \".",
                    start);
            }

            char c = Advance();

            if (c == '"')
            {
                break; // end of string
            }

            if (c == '\\')
            {
                if (IsAtEnd)
                {
                    throw new FormulaException(
                        "This text is missing a closing quote (\"). " +
                        "Every piece of text needs to start and end with \".",
                        start);
                }

                char escaped = Advance();
                sb.Append(escaped switch
                {
                    '"' => '"',
                    '\\' => '\\',
                    _ => throw new FormulaException(
                        $"'\\{escaped}' isn't a recognized way to escape a character. " +
                        "Use \\\" for a quote inside text, or \\\\ for a backslash.",
                        _pos - 2)
                });
            }
            else
            {
                sb.Append(c);
            }
        }

        string raw = _source[start.._pos];
        return new Token(TokenType.String, raw, start, StringValue: sb.ToString());
    }

    /// <summary>
    /// Reads a bracketed ability or attribute name, e.g. [Max HP]. Names can
    /// contain any character; a ']' or '\' inside one is written as \] or \\.
    /// The token's StringValue is the name itself, without brackets or escapes.
    /// </summary>
    private Token ReadName(int start)
    {
        var sb = new StringBuilder();

        while (true)
        {
            if (IsAtEnd)
            {
                throw new FormulaException(
                    "This name is missing its closing bracket (]). Names go in square brackets, like [Strength].",
                    start);
            }

            char c = Advance();

            if (c == ']')
            {
                break;
            }

            if (c == '\\')
            {
                if (IsAtEnd)
                {
                    throw new FormulaException(
                        "This name is missing its closing bracket (]). Names go in square brackets, like [Strength].",
                        start);
                }

                char escaped = Advance();
                sb.Append(escaped switch
                {
                    ']' => ']',
                    '\\' => '\\',
                    _ => throw new FormulaException(
                        $"'\\{escaped}' isn't a recognized way to escape a character in a name. " +
                        "Use \\] for a ] inside a name, or \\\\ for a backslash.",
                        _pos - 2)
                });
            }
            else
            {
                sb.Append(c);
            }
        }

        if (sb.Length == 0)
        {
            throw new FormulaException("A name in brackets can't be empty.", start);
        }

        return new Token(TokenType.Name, _source[start.._pos], start, StringValue: sb.ToString());
    }

    /// <summary>
    /// Reads a run of letters/digits/underscores starting with a letter or
    /// underscore. If the text matches a reserved keyword (if/then/else/
    /// and/or/not/true/false), returns that keyword's token type instead
    /// of a generic Identifier.
    /// </summary>
    private Token ReadIdentifierOrKeyword(int start)
    {
        while (!IsAtEnd && (char.IsLetterOrDigit(Current) || Current == '_'))
        {
            Advance();
        }

        string text = _source[start.._pos];

        if (Keywords.TryGetValue(text, out var keywordType))
        {
            return new Token(keywordType, text, start);
        }

        return new Token(TokenType.Identifier, text, start);
    }
}
