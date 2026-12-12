namespace TTRPGMaker.Formulas;

/// <summary>
/// Turns a list of <see cref="Token"/>s (from the <see cref="Lexer"/>) into
/// an <see cref="AstNode"/> tree.
///
/// This is a "recursive descent" parser: there's one method per precedence
/// level (from loosest to tightest), and each one calls down to the next
/// tighter level for its operands. The precedence order, loosest to
/// tightest, is:
///
///   1. or
///   2. and
///   3. not
///   4. == != &gt; &lt; &gt;= &lt;=   (comparisons)
///   5. + - &amp;                  (addition, subtraction, concatenation)
///   6. * / %                  (multiplication, division, modulo)
///   7. unary minus
///   8. primary (literals, references, function calls, parentheses, if/then/else)
///
/// "Loosest" means it binds last - e.g. in <c>a + b * c</c>, multiplication
/// (tighter) happens first, so the tree is <c>a + (b * c)</c>, not
/// <c>(a + b) * c</c>. Each method only "sees" operators at its own
/// precedence level; anything tighter has already been consumed by the
/// time it gets there.
///
/// Usage: <c>new Parser(tokens).ParseFormula()</c>
/// </summary>
public sealed class Parser
{
    /// <summary>
    /// The most levels of parentheses, "not", minus signs, function calls and
    /// if/then/else that can sit inside one another. Parsing is recursive, so
    /// without a limit a formula like "((((((...1...))))))" with enough
    /// brackets overflows the stack - which kills the whole process, and
    /// can't be caught as an exception. Real formulas nest a handful of
    /// levels; this leaves a very wide margin.
    /// </summary>
    public const int MaxNestingDepth = 64;

    /// <summary>
    /// The deepest the finished tree may be. A long chain like "1 + 1 + 1 + ..."
    /// is parsed in a loop (so it doesn't hit <see cref="MaxNestingDepth"/>)
    /// but still produces a deep tree, which the evaluator and dependency
    /// extractor walk recursively - so it needs its own limit.
    /// </summary>
    public const int MaxTreeDepth = 128;

    private readonly List<Token> _tokens;
    private int _pos;
    private int _nesting;

    public Parser(List<Token> tokens)
    {
        _tokens = tokens;
    }

    /// <summary>
    /// Parses the entire token list as a single formula. Throws if there
    /// are leftover tokens after the expression ends (e.g. an extra
    /// stray ")" at the end).
    /// </summary>
    public AstNode ParseFormula()
    {
        var expr = ParseExpression();

        if (!Check(TokenType.EndOfFile))
        {
            throw new FormulaException(
                $"I wasn't expecting '{Current.Text}' here - the formula seemed to " +
                "already be complete before this point. Check for an extra symbol.",
                Current.Position);
        }

        CheckTreeDepth(expr);
        return expr;
    }

    // ----- Token stream helpers -----

    private Token Current => _tokens[_pos];

    private bool Check(TokenType type) => Current.Type == type;

    private bool CheckAny(params TokenType[] types) => types.Contains(Current.Type);

    private Token Advance() => _tokens[_pos++];

    /// <summary>If the current token matches, consumes it and returns true.</summary>
    private bool Match(TokenType type)
    {
        if (!Check(type)) return false;
        _pos++;
        return true;
    }

    /// <summary>
    /// Consumes the current token if it matches <paramref name="type"/>,
    /// or throws a <see cref="FormulaException"/> with the given message
    /// if it doesn't.
    /// </summary>
    private Token Expect(TokenType type, string errorMessage)
    {
        if (!Check(type))
        {
            throw new FormulaException(errorMessage, Current.Position);
        }

        return Advance();
    }

    // ----- Precedence levels, loosest to tightest -----

    private AstNode ParseExpression()
    {
        EnterNesting();
        var result = ParseOr();
        _nesting--;
        return result;
    }

    /// <summary>
    /// Called each time the parser goes one level deeper (into brackets, a
    /// function argument, an if/then/else branch, or after a "not" / minus
    /// sign). A parser is single-use, so when this throws we don't need to
    /// unwind the counter.
    /// </summary>
    private void EnterNesting()
    {
        if (++_nesting > MaxNestingDepth)
        {
            throw new FormulaException(
                $"This formula is nested too deeply - more than {MaxNestingDepth} levels of brackets, " +
                "'not', minus signs or if/then/else inside each other. " +
                "Try splitting it into smaller steps across more than one attribute.",
                Current.Position);
        }
    }

    /// <summary>
    /// Rejects trees deeper than <see cref="MaxTreeDepth"/>. Measured with an
    /// explicit stack rather than recursion, so checking a pathological
    /// formula can't itself overflow the call stack.
    /// </summary>
    private static void CheckTreeDepth(AstNode root)
    {
        var pending = new Stack<(AstNode Node, int Depth)>();
        pending.Push((root, 1));

        while (pending.Count > 0)
        {
            var (node, depth) = pending.Pop();

            if (depth > MaxTreeDepth)
            {
                throw new FormulaException(
                    $"This formula chains or nests more than {MaxTreeDepth} operations deep, which is too many to " +
                    "evaluate safely. Try splitting it into smaller steps across more than one attribute.",
                    node.Position);
            }

            switch (node)
            {
                case BinaryOp binary:
                    pending.Push((binary.Left, depth + 1));
                    pending.Push((binary.Right, depth + 1));
                    break;
                case UnaryOp unary:
                    pending.Push((unary.Operand, depth + 1));
                    break;
                case FunctionCall call:
                    foreach (var argument in call.Arguments)
                    {
                        pending.Push((argument, depth + 1));
                    }
                    break;
                case IfExpression conditional:
                    pending.Push((conditional.Condition, depth + 1));
                    pending.Push((conditional.Then, depth + 1));
                    pending.Push((conditional.Else, depth + 1));
                    break;
            }
        }
    }

    /// <summary>Level 1: <c>a or b or c</c> - left-associative.</summary>
    private AstNode ParseOr()
    {
        var left = ParseAnd();

        while (Check(TokenType.Or))
        {
            var opToken = Advance();
            var right = ParseAnd();
            left = new BinaryOp(opToken.Type, left, right) { Position = opToken.Position };
        }

        return left;
    }

    /// <summary>Level 2: <c>a and b and c</c> - left-associative.</summary>
    private AstNode ParseAnd()
    {
        var left = ParseNot();

        while (Check(TokenType.And))
        {
            var opToken = Advance();
            var right = ParseNot();
            left = new BinaryOp(opToken.Type, left, right) { Position = opToken.Position };
        }

        return left;
    }

    /// <summary>
    /// Level 3: <c>not a</c>. Unlike the binary operators, "not" is
    /// right-associative and unary - "not not a" means "not (not a)".
    /// We allow that by having "not" call back into itself.
    /// </summary>
    private AstNode ParseNot()
    {
        if (Check(TokenType.Not))
        {
            var opToken = Advance();
            EnterNesting();
            var operand = ParseNot();
            _nesting--;
            return new UnaryOp(opToken.Type, operand) { Position = opToken.Position };
        }

        return ParseComparison();
    }

    /// <summary>
    /// Level 4: <c>a == b</c>, <c>a &gt; b</c>, etc.
    ///
    /// These don't really make sense chained (<c>a == b == c</c> is
    /// ambiguous in plain English), but we parse them left-associatively
    /// like the others for simplicity - if someone writes that, it'll
    /// produce <c>(a == b) == c</c>, which will then fail type-checking
    /// at evaluation time with a clear error, rather than failing here.
    /// </summary>
    private AstNode ParseComparison()
    {
        var left = ParseAdditive();

        while (CheckAny(TokenType.Equal, TokenType.NotEqual, TokenType.Greater,
                   TokenType.Less, TokenType.GreaterOrEqual, TokenType.LessOrEqual))
        {
            var opToken = Advance();
            var right = ParseAdditive();
            left = new BinaryOp(opToken.Type, left, right) { Position = opToken.Position };
        }

        return left;
    }

    /// <summary>Level 5: <c>a + b</c>, <c>a - b</c>, <c>a &amp; b</c> - left-associative.</summary>
    private AstNode ParseAdditive()
    {
        var left = ParseMultiplicative();

        while (CheckAny(TokenType.Plus, TokenType.Minus, TokenType.Concat))
        {
            var opToken = Advance();
            var right = ParseMultiplicative();
            left = new BinaryOp(opToken.Type, left, right) { Position = opToken.Position };
        }

        return left;
    }

    /// <summary>Level 6: <c>a * b</c>, <c>a / b</c>, <c>a % b</c> - left-associative.</summary>
    private AstNode ParseMultiplicative()
    {
        var left = ParseUnary();

        while (CheckAny(TokenType.Star, TokenType.Slash, TokenType.Percent))
        {
            var opToken = Advance();
            var right = ParseUnary();
            left = new BinaryOp(opToken.Type, left, right) { Position = opToken.Position };
        }

        return left;
    }

    /// <summary>
    /// Level 7: unary minus, e.g. <c>-Speed.Penalty</c>. Right-associative
    /// and can stack (<c>--5</c> means <c>-(-5)</c>), though that's an
    /// unusual thing to write.
    /// </summary>
    private AstNode ParseUnary()
    {
        if (Check(TokenType.Minus))
        {
            var opToken = Advance();
            EnterNesting();
            var operand = ParseUnary();
            _nesting--;
            return new UnaryOp(opToken.Type, operand) { Position = opToken.Position };
        }

        return ParsePrimary();
    }

    /// <summary>
    /// Level 8: the "atoms" of a formula - things that don't contain
    /// operators at this level. This is also where <c>if/then/else</c>,
    /// parenthesized groups, function calls, and attribute references
    /// are recognized.
    /// </summary>
    private AstNode ParsePrimary()
    {
        var token = Current;

        switch (token.Type)
        {
            case TokenType.Number:
                Advance();
                return new NumberLiteral(token.NumberValue!.Value) { Position = token.Position };

            case TokenType.String:
                Advance();
                return new StringLiteral(token.StringValue!) { Position = token.Position };

            case TokenType.True:
                Advance();
                return new BooleanLiteral(true) { Position = token.Position };

            case TokenType.False:
                Advance();
                return new BooleanLiteral(false) { Position = token.Position };

            case TokenType.LParen:
                return ParseParenthesized();

            case TokenType.If:
                return ParseIfExpression();

            case TokenType.Name:
                return ParseNamedReference();

            case TokenType.Identifier:
                return ParseIdentifierExpression();

            // Common mistake: starting a then/else branch with another
            // keyword that isn't valid here, etc. Give a slightly more
            // helpful message for the most likely culprits.
            case TokenType.Then or TokenType.Else:
                throw new FormulaException(
                    $"I found '{token.Text}' here, but there's nothing before it for it " +
                    "to go with. Check that every 'if' is followed by a condition, " +
                    "then 'then', then a value, then 'else', then another value.",
                    token.Position);

            case TokenType.EndOfFile:
                throw new FormulaException(
                    "This formula ends unexpectedly - it looks like something is " +
                    "missing at the end.",
                    token.Position);

            default:
                throw new FormulaException(
                    $"I wasn't expecting '{token.Text}' here. Expected a number, some " +
                    "text in quotes, true/false, an attribute reference like " +
                    "[AbilityName].[AttributeName], or 'if'.",
                    token.Position);
        }
    }

    /// <summary>Parses <c>( expression )</c>.</summary>
    private AstNode ParseParenthesized()
    {
        Advance(); // consume '('
        var expr = ParseExpression();
        Expect(TokenType.RParen,
            "This is missing a closing parenthesis ')'.");
        return expr;
    }

    /// <summary>
    /// Parses <c>if &lt;expr&gt; then &lt;expr&gt; else &lt;expr&gt;</c>.
    ///
    /// Because <c>Then</c> and <c>Else</c> are parsed by calling
    /// <see cref="ParseExpression"/> (the loosest level, which can itself
    /// recurse into another <see cref="ParseIfExpression"/> via
    /// <see cref="ParsePrimary"/>), nested ifs and "else if" chains both
    /// just fall out of this naturally - no special-casing needed.
    ///
    /// This also means "else" always binds to the nearest preceding "if"
    /// (the classic dangling-else rule), because each call to this method
    /// consumes its own "then" and "else" before returning.
    /// </summary>
    private AstNode ParseIfExpression()
    {
        var ifToken = Advance(); // consume 'if'

        var condition = ParseExpression();

        Expect(TokenType.Then,
            "This 'if' is missing a 'then'. Every 'if' needs the form: " +
            "if <condition> then <value> else <value>.");
        var thenBranch = ParseExpression();

        Expect(TokenType.Else,
            "This 'if' is missing an 'else'. Every 'if' needs the form: " +
            "if <condition> then <value> else <value>.");
        var elseBranch = ParseExpression();

        return new IfExpression(condition, thenBranch, elseBranch) { Position = ifToken.Position };
    }

    /// <summary>
    /// Parses <c>[AbilityName].[AttributeName]</c>, starting at the first name.
    /// </summary>
    private AstNode ParseNamedReference()
    {
        var abilityToken = Advance();

        if (!Match(TokenType.Dot))
        {
            throw new FormulaException(
                $"{abilityToken.Text} needs an attribute after it, like {abilityToken.Text}.[SomeAttribute].",
                abilityToken.Position);
        }

        var attributeToken = ExpectAttributeName(abilityToken.Text);

        return new AttributeReference(abilityToken.StringValue!, attributeToken.StringValue!)
        {
            Position = abilityToken.Position
        };
    }

    /// <summary>
    /// Parses something that starts with a bare word. This is either:
    ///   - a function call:        <c>floor(...)</c>
    ///   - a self reference:       <c>this.[AttributeName]</c>
    ///
    /// Ability and attribute names must be in brackets, so any other bare
    /// word is an error - with a hint if it looks like an unbracketed name.
    /// </summary>
    private AstNode ParseIdentifierExpression()
    {
        var nameToken = Advance();

        if (Check(TokenType.LParen))
        {
            return ParseFunctionCall(nameToken);
        }

        if (nameToken.Text == "this")
        {
            if (!Match(TokenType.Dot))
            {
                throw new FormulaException(
                    "'this' needs an attribute after it, like this.[SomeAttribute].",
                    nameToken.Position);
            }

            var attributeToken = ExpectAttributeName("this");
            return new AttributeReference(null, attributeToken.StringValue!) { Position = nameToken.Position };
        }

        if (Check(TokenType.Dot))
        {
            var attributeHint = _tokens.Count > _pos + 1 && _tokens[_pos + 1].Type == TokenType.Identifier
                ? _tokens[_pos + 1].Text
                : "SomeAttribute";
            throw new FormulaException(
                $"Names in formulas go in square brackets. Did you mean [{nameToken.Text}].[{attributeHint}]?",
                nameToken.Position);
        }

        throw new FormulaException(
            $"'{nameToken.Text}' by itself isn't something I can use. If it's an ability, put its name " +
            $"in square brackets and add an attribute, like [{nameToken.Text}].[SomeAttribute].",
            nameToken.Position);
    }

    /// <summary>Expects the bracketed attribute name after "X.", with a hint if it isn't bracketed.</summary>
    private Token ExpectAttributeName(string before)
    {
        if (Check(TokenType.Name))
        {
            return Advance();
        }

        var hint = Current.Type == TokenType.Identifier ? Current.Text : "SomeAttribute";
        throw new FormulaException(
            $"I expected an attribute name in square brackets after '{before}.', like {before}.[{hint}].",
            Current.Position);
    }

    /// <summary>
    /// Parses the argument list of a function call: <c>( expr, expr, ... )</c>.
    /// Supports zero or more comma-separated arguments. Whether the
    /// function name is actually a *known* function, and whether the
    /// argument count is correct, is checked later by the
    /// <see cref="Evaluator"/> - the parser just records what was written.
    /// </summary>
    private AstNode ParseFunctionCall(Token nameToken)
    {
        Advance(); // consume '('

        var args = new List<AstNode>();

        if (!Check(TokenType.RParen))
        {
            args.Add(ParseExpression());

            while (Match(TokenType.Comma))
            {
                args.Add(ParseExpression());
            }
        }

        Expect(TokenType.RParen,
            $"This call to '{nameToken.Text}(...)' is missing a closing parenthesis ')'.");

        return new FunctionCall(nameToken.Text, args) { Position = nameToken.Position };
    }
}
