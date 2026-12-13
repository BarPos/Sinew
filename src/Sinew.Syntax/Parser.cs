namespace Sinew.Syntax;

/// <summary>
/// A hand-written Pratt parser. Precedence, lowest first:
/// <c>|</c>, <c>or</c>, <c>and</c>, <c>not</c>, comparisons and <c>in</c>, <c>+ -</c>, <c>* / %</c>, unary <c>-</c>, member access and calls.
/// </summary>
public sealed class Parser
{
    private const int PipePower = 10;
    private const int OrPower = 20;
    private const int AndPower = 30;
    private const int NotPower = 35;
    private const int ComparePower = 40;
    private const int SumPower = 50;
    private const int ProductPower = 60;
    private const int UnaryPower = 70;
    private const int PostfixPower = 80;

    private static readonly Dictionary<TokenKind, (string Feature, int Milestone)> PlannedKeywords = new()
    {
        [TokenKind.Unit] = ("units", 4),
        [TokenKind.Expect] = ("data checks with expect", 4),
        [TokenKind.Warn] = ("data checks with warn", 4),
        [TokenKind.Use] = ("packages with use", 5),
        [TokenKind.Live] = ("live bindings", 6),
        [TokenKind.Watch] = ("watch", 6),
        [TokenKind.Report] = ("reports", 6),
    };

    private readonly SourceText _source;
    private readonly IReadOnlyList<Token> _tokens;
    private int _pos;

    private Parser(SourceText source, IReadOnlyList<Token> tokens)
    {
        _source = source;
        _tokens = tokens;
    }

    public static ProgramSyntax ParseProgram(SourceText source)
    {
        var parser = new Parser(source, Lexer.Tokenize(source));
        var statements = parser.ParseStatements();
        parser.Expect(TokenKind.EndOfFile, "end of input");
        return new ProgramSyntax(source, statements);
    }

    public static ProgramSyntax ParseProgram(string text, string name = "<input>") => ParseProgram(new SourceText(text, name));

    private Token Current => _tokens[_pos];

    private Token Peek(int offset) => _tokens[Math.Min(_pos + offset, _tokens.Count - 1)];

    private bool AtInputEnd => Current.Kind == TokenKind.EndOfFile ||
                               (Current.Kind == TokenKind.Newline && Peek(1).Kind == TokenKind.EndOfFile);

    private Token Advance()
    {
        var token = Current;
        if (_pos < _tokens.Count - 1)
        {
            _pos++;
        }

        return token;
    }

    private bool Check(TokenKind kind) => Current.Kind == kind;

    private bool Match(TokenKind kind)
    {
        if (!Check(kind))
        {
            return false;
        }

        Advance();
        return true;
    }

    private Token Expect(TokenKind kind, string what, string? hint = null)
    {
        if (Check(kind))
        {
            return Advance();
        }

        throw Unexpected(what, hint);
    }

    private SinewException Unexpected(string expected, string? hint = null)
    {
        bool incomplete = AtInputEnd;
        return SinewException.Syntax($"expected {expected} but found {Current.Describe()}", Current.Span, hint, incomplete);
    }

    private void SkipNewlines()
    {
        while (Check(TokenKind.Newline))
        {
            Advance();
        }
    }

    // ----- Statements -----

    private List<Statement> ParseStatements(params TokenKind[] terminators)
    {
        var statements = new List<Statement>();
        SkipNewlines();
        while (!Check(TokenKind.EndOfFile) && !terminators.Contains(Current.Kind))
        {
            statements.Add(ParseStatement());
            if (Check(TokenKind.Newline))
            {
                SkipNewlines();
            }
            else if (!Check(TokenKind.EndOfFile) && !terminators.Contains(Current.Kind))
            {
                throw Unexpected("the end of the line", "put each statement on its own line");
            }
        }

        return statements;
    }

    private Statement ParseStatement()
    {
        var token = Current;
        if (PlannedKeywords.TryGetValue(token.Kind, out var planned))
        {
            throw SinewException.Syntax(
                $"{planned.Feature} are not available yet",
                token.Span,
                $"'{token.Text}' arrives in milestone {planned.Milestone}");
        }

        switch (token.Kind)
        {
            case TokenKind.Fn:
                return ParseFunction();
            case TokenKind.Show:
            {
                Advance();
                var value = ParseExpression();
                return new ShowStatement(token.Span.To(value.Span), value);
            }

            case TokenKind.Identifier when Peek(1).Kind is TokenKind.Equal or TokenKind.Colon:
                return ParseBinding();
            default:
            {
                var expr = ParseExpression();
                if (Check(TokenKind.Equal))
                {
                    throw SinewException.Syntax(
                        "only a name can be bound with =",
                        Current.Span,
                        "use == to compare values");
                }

                return new ExpressionStatement(expr.Span, expr);
            }
        }
    }

    private BindingStatement ParseBinding()
    {
        var nameToken = Advance();
        TypeExpr? type = null;
        if (Match(TokenKind.Colon))
        {
            type = ParseType();
        }

        Expect(TokenKind.Equal, "'='");
        var value = ParseExpression();
        return new BindingStatement(nameToken.Span.To(value.Span), Name(nameToken), nameToken.Span, type, value);
    }

    private FunctionStatement ParseFunction()
    {
        var fnToken = Advance();
        var nameToken = Expect(TokenKind.Identifier, "a function name");
        Expect(TokenKind.LParen, "'(' after the function name");
        var parameters = new List<Parameter>();
        if (!Check(TokenKind.RParen))
        {
            do
            {
                var paramToken = Expect(TokenKind.Identifier, "a parameter name");
                TypeExpr? type = null;
                Expr? defaultValue = null;
                if (Match(TokenKind.Colon))
                {
                    type = ParseType();
                }

                if (Match(TokenKind.Equal))
                {
                    defaultValue = ParseExpression();
                }

                if (parameters.Any(p => p.Name == Name(paramToken)))
                {
                    throw SinewException.Syntax($"parameter '{Name(paramToken)}' appears twice", paramToken.Span);
                }

                var end = defaultValue?.Span ?? type?.Span ?? paramToken.Span;
                parameters.Add(new Parameter(paramToken.Span.To(end), Name(paramToken), type, defaultValue));
            }
            while (Match(TokenKind.Comma));
        }

        Expect(TokenKind.RParen, "')' or ','");

        Expr body;
        if (Check(TokenKind.Do))
        {
            body = ParseBlock();
        }
        else
        {
            Expect(TokenKind.Equal, "'=' or 'do' before the function body");
            body = ParseExpression();
        }

        return new FunctionStatement(fnToken.Span.To(body.Span), Name(nameToken), nameToken.Span, parameters, body);
    }

    private TypeExpr ParseType()
    {
        var nameToken = Expect(TokenKind.Identifier, "a type such as number, text or dec(2)");
        var arguments = new List<Argument>();
        var span = nameToken.Span;
        if (Check(TokenKind.LParen))
        {
            arguments = ParseParenthesizedArguments(out var close);
            span = span.To(close);
        }

        return new TypeExpr(span, Name(nameToken), arguments);
    }

    private BlockExpr ParseBlock()
    {
        var doToken = Expect(TokenKind.Do, "'do'");
        var statements = ParseStatements(TokenKind.End);
        var endToken = ExpectEnd(doToken, "block");
        return new BlockExpr(doToken.Span.To(endToken.Span), statements);
    }

    /// <summary>Expects 'end'. At the end of input the error points at the keyword that opened the block.</summary>
    private Token ExpectEnd(Token opener, string what, string expected = "'end'")
    {
        if (Check(TokenKind.End))
        {
            return Advance();
        }

        if (AtInputEnd)
        {
            throw SinewException.Syntax(
                $"this {what} has no matching 'end'",
                opener.Span,
                "close it with 'end'",
                incomplete: true);
        }

        throw Unexpected($"{expected} to close the {what} that starts at line {opener.Span.Source.GetPosition(opener.Span.Start).Line}");
    }

    // ----- Expressions -----

    public Expr ParseExpression(int minPower = 0)
    {
        var left = ParsePrefix();
        while (true)
        {
            var token = Current;

            if (token.Kind is TokenKind.Dot or TokenKind.LBracket or TokenKind.LParen)
            {
                if (PostfixPower < minPower)
                {
                    break;
                }

                left = ParsePostfix(left);
                continue;
            }

            if (!TryGetInfix(token.Kind, out var op, out int power))
            {
                break;
            }

            if (power < minPower)
            {
                break;
            }

            Advance();
            if (token.Kind == TokenKind.Pipe)
            {
                left = ParsePipeCall(left);
                continue;
            }

            var right = ParseExpression(power + 1);
            if (power == ComparePower && TryGetInfix(Current.Kind, out _, out int nextPower) && nextPower == ComparePower)
            {
                throw SinewException.Syntax(
                    "comparisons cannot be chained",
                    Current.Span,
                    "join them with 'and': a < b and b < c");
            }

            left = new BinaryExpr(left.Span.To(right.Span), op, left, right, token.Span);
        }

        return left;
    }

    private static bool TryGetInfix(TokenKind kind, out BinaryOp op, out int power)
    {
        (op, power) = kind switch
        {
            TokenKind.Pipe => (BinaryOp.Add, PipePower),
            TokenKind.Or => (BinaryOp.Or, OrPower),
            TokenKind.And => (BinaryOp.And, AndPower),
            TokenKind.EqualEqual => (BinaryOp.Equal, ComparePower),
            TokenKind.BangEqual => (BinaryOp.NotEqual, ComparePower),
            TokenKind.Less => (BinaryOp.Less, ComparePower),
            TokenKind.LessEqual => (BinaryOp.LessEqual, ComparePower),
            TokenKind.Greater => (BinaryOp.Greater, ComparePower),
            TokenKind.GreaterEqual => (BinaryOp.GreaterEqual, ComparePower),
            TokenKind.In => (BinaryOp.In, ComparePower),
            TokenKind.Plus => (BinaryOp.Add, SumPower),
            TokenKind.Minus => (BinaryOp.Subtract, SumPower),
            TokenKind.Star => (BinaryOp.Multiply, ProductPower),
            TokenKind.Slash => (BinaryOp.Divide, ProductPower),
            TokenKind.Percent => (BinaryOp.Modulo, ProductPower),
            _ => (BinaryOp.Add, -1),
        };
        return power >= 0;
    }

    private Expr ParsePrefix()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Number:
            {
                Advance();
                if (Check(TokenKind.Identifier))
                {
                    throw SinewException.Syntax(
                        $"units such as '{Current.Text}' are not available yet",
                        Current.Span,
                        "units arrive in milestone 4");
                }

                return new NumberExpr(token.Span, (decimal)token.Value!);
            }

            case TokenKind.True or TokenKind.False:
                Advance();
                return new BoolExpr(token.Span, token.Kind == TokenKind.True);
            case TokenKind.String:
                Advance();
                return ParseStringLiteral(token);
            case TokenKind.Date:
                Advance();
                return new DateExpr(token.Span, (DateOnly)token.Value!);
            case TokenKind.DateTime:
                Advance();
                return new DateTimeExpr(token.Span, (DateTime)token.Value!);
            case TokenKind.Identifier:
                Advance();
                return new NameExpr(token.Span, Name(token));
            case TokenKind.Dollar:
            {
                Advance();
                var name = Expect(TokenKind.Identifier, "a variable name after $");
                return new VariableExpr(token.Span.To(name.Span), Name(name));
            }

            case TokenKind.LParen:
            {
                Advance();
                var inner = ParseExpression();
                Expect(TokenKind.RParen, "')'");
                return inner;
            }

            case TokenKind.LBracket:
                return ParseList();
            case TokenKind.LBrace:
                return ParseRecord();
            case TokenKind.Minus:
            {
                Advance();
                var operand = ParseExpression(UnaryPower);
                return new UnaryExpr(token.Span.To(operand.Span), UnaryOp.Negate, operand);
            }

            case TokenKind.Not:
            {
                Advance();
                var operand = ParseExpression(NotPower);
                return new UnaryExpr(token.Span.To(operand.Span), UnaryOp.Not, operand);
            }

            case TokenKind.If:
                return ParseIf();
            case TokenKind.Do:
                return ParseBlock();
            default:
                throw Unexpected("a value or expression");
        }
    }

    private Expr ParsePostfix(Expr left)
    {
        var token = Advance();
        switch (token.Kind)
        {
            case TokenKind.Dot:
            {
                var name = Expect(TokenKind.Identifier, "a name after '.'");
                return new MemberExpr(left.Span.To(name.Span), left, Name(name), name.Span);
            }

            case TokenKind.LBracket:
            {
                var index = ParseExpression();
                var close = Expect(TokenKind.RBracket, "']'");
                return new IndexExpr(left.Span.To(close.Span), left, index);
            }

            default:
            {
                _pos--; // back to '(' so the shared argument parser sees it
                var arguments = ParseParenthesizedArguments(out var close);
                return new CallExpr(left.Span.To(close), left, arguments);
            }
        }
    }

    private Expr ParsePipeCall(Expr input)
    {
        var nameToken = Expect(TokenKind.Identifier, "a function name after '|'");
        var function = new NameExpr(nameToken.Span, Name(nameToken));
        List<Argument> arguments;
        TextSpan end = nameToken.Span;

        if (Check(TokenKind.LParen))
        {
            arguments = ParseParenthesizedArguments(out end);
        }
        else if (CanStartLooseArgument(Current.Kind))
        {
            // Loose arguments: `x | round 2` or `chart | title "Revenue"`.
            arguments = [];
            do
            {
                var argument = ParseArgument(PipePower + 1);
                arguments.Add(argument);
                end = argument.Span;
            }
            while (Match(TokenKind.Comma));
        }
        else
        {
            arguments = [];
        }

        return new PipeExpr(input.Span.To(end), input, function, arguments);
    }

    private static bool CanStartLooseArgument(TokenKind kind) => kind is
        TokenKind.Number or TokenKind.String or TokenKind.Date or TokenKind.DateTime or
        TokenKind.Identifier or TokenKind.True or TokenKind.False or TokenKind.Dollar or
        TokenKind.LBracket or TokenKind.LBrace or TokenKind.Minus;

    private List<Argument> ParseParenthesizedArguments(out TextSpan close)
    {
        Expect(TokenKind.LParen, "'('");
        var arguments = new List<Argument>();
        if (!Check(TokenKind.RParen))
        {
            do
            {
                if (Check(TokenKind.RParen))
                {
                    break; // trailing comma
                }

                arguments.Add(ParseArgument(0));
            }
            while (Match(TokenKind.Comma));
        }

        close = Expect(TokenKind.RParen, "')' or ','").Span;
        return arguments;
    }

    private Argument ParseArgument(int minPower)
    {
        if (Check(TokenKind.Identifier) && Peek(1).Kind == TokenKind.Colon)
        {
            var nameToken = Advance();
            Advance(); // colon
            var value = ParseExpression(minPower);
            return new Argument(nameToken.Span.To(value.Span), Name(nameToken), value);
        }

        var expr = ParseExpression(minPower);
        return new Argument(expr.Span, null, expr);
    }

    private ListExpr ParseList()
    {
        var open = Advance();
        var items = new List<Expr>();
        while (!Check(TokenKind.RBracket))
        {
            items.Add(ParseExpression());
            if (!Match(TokenKind.Comma))
            {
                break;
            }
        }

        var close = Expect(TokenKind.RBracket, "']' or ','");
        return new ListExpr(open.Span.To(close.Span), items);
    }

    private RecordExpr ParseRecord()
    {
        var open = Advance();
        var fields = new List<RecordField>();
        while (!Check(TokenKind.RBrace))
        {
            var nameToken = Expect(TokenKind.Identifier, "a field name");
            Expect(TokenKind.Colon, "':' after the field name");
            var value = ParseExpression();
            if (fields.Any(f => f.Name == Name(nameToken)))
            {
                throw SinewException.Syntax($"field '{Name(nameToken)}' appears twice", nameToken.Span);
            }

            fields.Add(new RecordField(Name(nameToken), nameToken.Span, value));
            if (!Match(TokenKind.Comma))
            {
                break;
            }
        }

        var close = Expect(TokenKind.RBrace, "'}' or ','");
        return new RecordExpr(open.Span.To(close.Span), fields);
    }

    private IfExpr ParseIf()
    {
        var ifToken = Advance();
        var condition = ParseExpression();
        var doToken = Expect(TokenKind.Do, "'do' after the condition", "write: if x > 0 do … else … end");
        var thenStatements = ParseStatements(TokenKind.Else, TokenKind.End);
        Expr? elseBranch = null;
        TextSpan end;

        if (Match(TokenKind.Else))
        {
            if (Check(TokenKind.If))
            {
                elseBranch = ParseIf();
                end = elseBranch.Span;
            }
            else
            {
                var elseStart = _tokens[_pos - 1].Span;
                var elseStatements = ParseStatements(TokenKind.End);
                var endToken = ExpectEnd(ifToken, "if");
                elseBranch = new BlockExpr(elseStart.To(endToken.Span), elseStatements);
                end = endToken.Span;
            }

            var thenBlock = new BlockExpr(doToken.Span, thenStatements);
            return new IfExpr(ifToken.Span.To(end), condition, thenBlock, elseBranch);
        }

        var close = ExpectEnd(ifToken, "if", "'else' or 'end'");
        return new IfExpr(ifToken.Span.To(close.Span), condition, new BlockExpr(doToken.Span.To(close.Span), thenStatements), null);
    }

    private Expr ParseStringLiteral(Token token)
    {
        var parts = (List<StringPart>)token.Value!;
        var segments = new List<StringSegment>(parts.Count);
        foreach (var part in parts)
        {
            switch (part)
            {
                case LiteralStringPart literal:
                    segments.Add(new TextSegment(literal.Text));
                    break;
                case InterpolationStringPart interpolation:
                {
                    var tokens = Lexer.Tokenize(_source, interpolation.Start, interpolation.End);
                    var inner = new Parser(_source, tokens);
                    inner.SkipNewlines();
                    var expr = inner.ParseExpression();
                    inner.SkipNewlines();
                    if (!inner.Check(TokenKind.EndOfFile))
                    {
                        throw inner.Unexpected("'}' to end the interpolation");
                    }

                    segments.Add(new ExprSegment(expr));
                    break;
                }
            }
        }

        return new StringExpr(token.Span, segments);
    }

    private static string Name(Token token) => (string)(token.Value ?? token.Text);
}
