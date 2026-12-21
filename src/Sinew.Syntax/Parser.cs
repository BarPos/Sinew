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

    private readonly SourceText _source;
    private readonly IReadOnlyList<Token> _tokens;
    private int _pos;

    /// <summary>True while the source of a watch statement is parsed, where a final <c>as name</c> names the table.</summary>
    private bool _inWatch;

    /// <summary>
    /// True while the value of a show statement is parsed, where <c>as table</c> at the end is how to show it.
    /// There a read takes <c>as Sale</c> only when another <c>as</c> follows.
    /// </summary>
    private bool _inShowValue;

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
        => ParseStatements(() => terminators.Contains(Current.Kind));

    private List<Statement> ParseStatements(Func<bool> atTerminator)
    {
        var statements = new List<Statement>();
        SkipNewlines();
        while (!Check(TokenKind.EndOfFile) && !atTerminator())
        {
            statements.Add(ParseStatement());
            if (Check(TokenKind.Newline))
            {
                SkipNewlines();
            }
            else if (!Check(TokenKind.EndOfFile) && !atTerminator())
            {
                throw Unexpected("the end of the line", "put each statement on its own line");
            }
        }

        return statements;
    }

    private Statement ParseStatement()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Args when Peek(1).Kind == TokenKind.Do:
                return ParseArgsBlock();
            case TokenKind.Fn:
                return ParseFunction();
            case TokenKind.Use:
                return ParseUse();
            case TokenKind.Unit:
                return ParseUnitDeclaration();
            case TokenKind.Expect or TokenKind.Warn:
                return ParseCheck();
            case TokenKind.Show:
            {
                Advance();
                Expr value;
                _inShowValue = true;
                try
                {
                    value = ParseExpression();
                }
                finally
                {
                    _inShowValue = false;
                }

                var representation = ParseShowAs();
                return new ShowStatement(token.Span.To(representation?.Span ?? value.Span), value, representation);
            }

            case TokenKind.Identifier when token.Text == "type" && Peek(1).Kind == TokenKind.Identifier && Peek(2).Kind == TokenKind.Equal:
                return ParseSchema();
            case TokenKind.Identifier when Peek(1).Kind is TokenKind.Equal or TokenKind.Colon:
                return ParseBinding();
            case TokenKind.Live:
            {
                Advance();
                if (!(Check(TokenKind.Identifier) && Peek(1).Kind is TokenKind.Equal or TokenKind.Colon))
                {
                    throw Unexpected("a name and '=' after live", "write: live errors = logs | where level == \"ERROR\"");
                }

                var binding = ParseBinding();
                return binding with { Span = token.Span.To(binding.Span), Live = true };
            }

            case TokenKind.Watch:
                return ParseWatch();
            case TokenKind.Identifier when token.Text == "text" && StartsTextItem(Peek(1).Kind):
            {
                Advance();
                var value = ParseExpression();
                return new TextStatement(token.Span.To(value.Span), value);
            }

            case TokenKind.Identifier when token.Text == "section" && Peek(1).Kind is TokenKind.String or TokenKind.Identifier or TokenKind.Dollar:
            {
                Advance();
                var title = ParseExpression(PipePower + 1);
                if (!Check(TokenKind.Do))
                {
                    throw Unexpected("'do' after the section title", "write: section \"By region\" do … end");
                }

                var body = ParseBlock();
                return new SectionStatement(token.Span.To(body.Span), title, body);
            }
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

    /// <summary>A word that can start the value of <c>text …</c>; <c>text(x)</c> stays a call of text().</summary>
    private static bool StartsTextItem(TokenKind kind) => kind is
        TokenKind.String or TokenKind.Identifier or TokenKind.Dollar or TokenKind.Number or TokenKind.If;

    /// <summary>
    /// <c>watch "logs/*.csv" as logs</c>, <c>watch read csv "a.csv" with { sep: ";" } as a</c>, or
    /// <c>watch sql db "select …" as visits every 5 min</c>.
    /// </summary>
    private Expr ParseWatchSource()
    {
        if (Check(TokenKind.Identifier) && Current.Text == "read" && Peek(1).Kind == TokenKind.Identifier)
        {
            return ParseRead();
        }

        if (Check(TokenKind.Identifier) && Current.Text is "sql" or "csv" or "xlsx" && Peek(1).Kind is not (TokenKind.As or TokenKind.Newline or TokenKind.EndOfFile))
        {
            _pos--; // ParseRead skips the word before the format
            return ParseRead();
        }

        return ParseExpression(PipePower + 1);
    }

    private WatchStatement ParseWatch()
    {
        var watchToken = Advance();
        Expr source;
        _inWatch = true;
        try
        {
            source = ParseWatchSource();
        }
        finally
        {
            _inWatch = false;
        }

        if (!Check(TokenKind.As))
        {
            throw Unexpected("'as' and a name after the source", "write: watch \"logs/*.csv\" as logs");
        }

        Advance();
        var nameToken = Expect(TokenKind.Identifier, "a name for the watched table");
        var end = nameToken.Span;
        Expr? every = null;
        if (Check(TokenKind.Identifier) && Current.Text == "every")
        {
            Advance();
            every = ParseExpression(PipePower + 1);
            end = every.Span;
        }

        return new WatchStatement(watchToken.Span.To(end), source, Name(nameToken), nameToken.Span, every);
    }

    /// <summary>
    /// <c>use charts_extra</c>, <c>use charts_extra as cx</c>, or <c>use charts_extra (waterfall, house_theme as theme)</c>
    /// to bring chosen names in without the package name.
    /// </summary>
    private UseStatement ParseUse()
    {
        var useToken = Advance();
        var nameToken = Expect(TokenKind.Identifier, "a package name after use", "write: use charts_extra (a package charts-extra is used as charts_extra)");
        var end = nameToken.Span;
        string? alias = null;
        if (Check(TokenKind.As))
        {
            Advance();
            var aliasToken = Expect(TokenKind.Identifier, "a short name after as");
            alias = Name(aliasToken);
            end = aliasToken.Span;
        }

        List<UseImport>? imports = null;
        if (Match(TokenKind.LParen))
        {
            imports = [];
            SkipNewlines();
            while (!Check(TokenKind.RParen))
            {
                var import = Expect(TokenKind.Identifier, "a name to bring in");
                string? importAlias = null;
                var importSpan = import.Span;
                if (Check(TokenKind.As))
                {
                    Advance();
                    var aliasToken = Expect(TokenKind.Identifier, "a name after as");
                    importAlias = Name(aliasToken);
                    importSpan = importSpan.To(aliasToken.Span);
                }

                imports.Add(new UseImport(Name(import), importAlias, importSpan));
                SkipNewlines();
                if (!Match(TokenKind.Comma))
                {
                    break;
                }

                SkipNewlines();
            }

            end = Expect(TokenKind.RParen, "')'").Span;
            if (alias is not null)
            {
                throw SinewException.Syntax("use takes either 'as' or a list of names, not both", useToken.Span.To(end),
                    "write two lines: use charts_extra as cx, and use charts_extra (waterfall)");
            }
        }

        return new UseStatement(useToken.Span.To(end), Name(nameToken), nameToken.Span, alias, imports);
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
        SkipNewlines(); // a value may start on the next line: monthly =\n  sales | …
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
                var paramToken = Check(TokenKind.By) ? Advance() : Expect(TokenKind.Identifier, "a parameter name");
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
            SkipNewlines();
            body = ParseExpression();
        }

        return new FunctionStatement(fnToken.Span.To(body.Span), Name(nameToken), nameToken.Span, parameters, body);
    }

    /// <summary>The type names; any other name where a type is expected is a unit, as in <c>zl dec(2)</c>.</summary>
    private static readonly HashSet<string> TypeNames =
        ["any", "number", "decimal", "dec", "float", "int", "path", "column", "text", "bool", "date", "datetime", "duration", "list", "record", "function", "secret"];

    private static readonly HashSet<string> NumberTypeNames = ["number", "decimal", "dec", "int"];

    private TypeExpr ParseType()
    {
        var nameToken = Expect(TokenKind.Identifier, "a type such as number, text, dec(2) or a unit");
        UnitSyntax? unit = null;
        var start = nameToken.Span;
        if (!TypeNames.Contains(Name(nameToken)))
        {
            // zl, zl dec(2), zl/kg: a unit, then optionally the number type
            unit = ParseUnitRest(nameToken);
            if (Check(TokenKind.Identifier) && NumberTypeNames.Contains(Current.Text))
            {
                nameToken = Advance();
            }
            else
            {
                nameToken = new Token(TokenKind.Identifier, unit.Span with { Length = 0 }, "number", "number");
            }
        }

        var arguments = new List<Argument>();
        var span = start.To(nameToken.Span.Length == 0 ? unit!.Span : nameToken.Span);
        if (Check(TokenKind.LParen))
        {
            arguments = ParseParenthesizedArguments(out var close);
            span = span.To(close);
        }

        bool optional = false;
        if (Check(TokenKind.Question))
        {
            span = span.To(Advance().Span);
            optional = true;
        }

        return new TypeExpr(span, Name(nameToken), arguments, optional, unit);
    }

    /// <summary>The rest of a unit after its first name: <c>/kg</c>, <c>*m</c>.</summary>
    private UnitSyntax ParseUnitRest(Token first)
    {
        var factors = new List<UnitFactor> { new(Name(first), 1, first.Span) };
        var span = first.Span;
        while ((Check(TokenKind.Slash) || Check(TokenKind.Star)) && Peek(1).Kind == TokenKind.Identifier)
        {
            int power = Advance().Kind == TokenKind.Slash ? -1 : 1;
            var name = Advance();
            factors.Add(new UnitFactor(Name(name), power, name.Span));
            span = span.To(name.Span);
        }

        return new UnitSyntax(span, factors);
    }

    /// <summary><c>unit kg</c>, <c>unit g = kg / 1000</c>, <c>unit zl = currency "PLN"</c>.</summary>
    private UnitStatement ParseUnitDeclaration()
    {
        var unitToken = Advance();
        var nameToken = Expect(TokenKind.Identifier, "a unit name", "write: unit kg, or unit zl = currency \"PLN\"");
        if (!Match(TokenKind.Equal))
        {
            return new UnitStatement(unitToken.Span.To(nameToken.Span), Name(nameToken), nameToken.Span, null, null);
        }

        if (Check(TokenKind.Identifier) && Current.Text == "currency" && Peek(1).Kind == TokenKind.String)
        {
            Advance();
            var codeToken = Advance();
            var code = ParseStringLiteral(codeToken);
            if (code is not StringExpr { Segments: [TextSegment { Text: var text }] } || text.Length != 3 || !text.All(char.IsAsciiLetterUpper))
            {
                throw SinewException.Syntax("a currency code is three capital letters", codeToken.Span, "for example: currency \"PLN\" or currency \"EUR\"");
            }

            return new UnitStatement(unitToken.Span.To(codeToken.Span), Name(nameToken), nameToken.Span, null, text);
        }

        var definition = ParseExpression(PipePower + 1);
        return new UnitStatement(unitToken.Span.To(definition.Span), Name(nameToken), nameToken.Span, definition, null);
    }

    /// <summary><c>expect condition</c>, <c>warn condition</c>, <c>expect no missing in t.column</c>.</summary>
    private CheckStatement ParseCheck()
    {
        var keyword = Advance();
        Expr condition;
        if (Check(TokenKind.Identifier) && Current.Text == "no" && Peek(1).Kind == TokenKind.Identifier && Peek(1).Text == "missing" && Peek(2).Kind == TokenKind.In)
        {
            var no = Advance();
            Advance(); // missing
            Advance(); // in
            var value = ParseExpression(ComparePower + 1);
            condition = new NoMissingExpr(no.Span.To(value.Span), value);
        }
        else
        {
            condition = ParseExpression();
        }

        return new CheckStatement(keyword.Span.To(condition.Span), keyword.Kind == TokenKind.Warn, condition);
    }

    private ArgsStatement ParseArgsBlock()
    {
        var argsToken = Advance();
        var doToken = Expect(TokenKind.Do, "'do'");
        var declarations = new List<ArgumentDecl>();
        SkipNewlines();
        while (!Check(TokenKind.End) && !Check(TokenKind.EndOfFile))
        {
            var nameToken = Expect(TokenKind.Identifier, "an argument name", "write one argument per line: name: type = default");
            string name = Name(nameToken);
            if (declarations.Any(d => d.Name == name))
            {
                throw SinewException.Syntax($"argument '{name}' is declared twice", nameToken.Span);
            }

            Expect(TokenKind.Colon, "':' and a type after the argument name", $"write: {name}: text");
            var type = ParseType();
            Expr? defaultValue = null;
            Expr? question = null;
            if (Match(TokenKind.Equal))
            {
                defaultValue = ParseExpression();
            }

            if (Check(TokenKind.Identifier) && Current.Text == "ask")
            {
                Advance();
                question = ParseExpression();
            }

            var end = question?.Span ?? defaultValue?.Span ?? type.Span;
            var span = nameToken.Span.To(end);
            declarations.Add(new ArgumentDecl(span, name, nameToken.Span, type, defaultValue, question, CommentAfter(end)));
            if (!Check(TokenKind.End))
            {
                Expect(TokenKind.Newline, "the end of the line", "put each argument on its own line");
                SkipNewlines();
            }
        }

        var endToken = ExpectEnd(doToken, "args block");
        return new ArgsStatement(argsToken.Span.To(endToken.Span), declarations);
    }

    /// <summary>The text of a <c># comment</c> after <paramref name="span"/> on the same line, used as help text.</summary>
    private static string? CommentAfter(TextSpan span)
    {
        string text = span.Source.Text;
        bool inString = false;
        for (int i = span.End; i < text.Length && text[i] != '\n'; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                inString = !inString;
            }
            else if (c == '#' && !inString)
            {
                int end = text.IndexOf('\n', i);
                string comment = (end < 0 ? text[(i + 1)..] : text[(i + 1)..end]).Trim();
                return comment.Length == 0 ? null : comment;
            }
        }

        return null;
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

    /// <summary>The binding power of the expression being parsed, so a lambda's body stops where its context does.</summary>
    private int _minPower;

    public Expr ParseExpression(int minPower = 0)
    {
        int outer = _minPower;
        _minPower = minPower;
        Expr left;
        try
        {
            left = ParsePrefix();
        }
        finally
        {
            _minPower = outer;
        }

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

            if (token.Kind == TokenKind.Is)
            {
                if (ComparePower < minPower)
                {
                    break;
                }

                left = ParseIsMissing(left);
                continue;
            }

            if (token.Kind == TokenKind.Identifier && token.Text == "within" && Peek(1).Kind == TokenKind.Identifier && Peek(1).Text == "last")
            {
                if (ComparePower < minPower)
                {
                    break;
                }

                left = ParseWithin(left);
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

    private Expr ParseIsMissing(Expr left)
    {
        Advance(); // is
        bool negated = Match(TokenKind.Not);
        var word = Current;
        if (!negated && word.Kind == TokenKind.Identifier && word.Text == "unique")
        {
            Advance();
            return new IsUniqueExpr(left.Span.To(word.Span), left);
        }

        if (word.Kind != TokenKind.Identifier || word.Text != "missing")
        {
            throw Unexpected("'missing' after 'is'", "write: x is missing, x is not missing, or x is unique");
        }

        Advance();
        return new IsMissingExpr(left.Span.To(word.Span), left, negated);
    }

    private static readonly Dictionary<string, string> Periods = new(StringComparer.Ordinal)
    {
        ["day"] = "day",
        ["days"] = "day",
        ["week"] = "week",
        ["weeks"] = "week",
        ["month"] = "month",
        ["months"] = "month",
        ["year"] = "year",
        ["years"] = "year",
    };

    /// <summary><c>x within last 31 days</c>; the amount is a number or a $variable.</summary>
    private WithinExpr ParseWithin(Expr left)
    {
        Advance(); // within
        Advance(); // last
        Expr amount;
        if (Check(TokenKind.Number))
        {
            var number = Advance();
            amount = new NumberExpr(number.Span, (decimal)number.Value!);
        }
        else if (Check(TokenKind.Dollar) && Peek(1).Kind == TokenKind.Identifier)
        {
            var dollar = Advance();
            var name = Advance();
            amount = new VariableExpr(dollar.Span.To(name.Span), Name(name));
        }
        else
        {
            throw Unexpected("a number after 'within last'", "write: date within last 31 days");
        }

        if (!Check(TokenKind.Identifier) || !Periods.TryGetValue(Current.Text, out string? period))
        {
            throw Unexpected("days, weeks, months or years", "write: date within last 31 days");
        }

        var end = Advance();
        return new WithinExpr(left.Span.To(end.Span), left, amount, period);
    }

    /// <summary>After explain or why: true when the next token starts the value to explain.</summary>
    private static bool StartsExplainTarget(TokenKind kind) => kind is
        TokenKind.Identifier or TokenKind.Dollar or TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace;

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
            TokenKind.PlusMinus => (BinaryOp.PlusMinus, SumPower),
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
                if (Check(TokenKind.Identifier) && !FollowWords.Contains(Current.Text))
                {
                    // 12.5 zl: a quantity. The unit is one name; zl/kg is written 12 zl / 1 kg.
                    var unitToken = Advance();
                    var unit = new UnitSyntax(unitToken.Span, [new UnitFactor(Name(unitToken), 1, unitToken.Span)]);
                    return new NumberExpr(token.Span.To(unitToken.Span), (decimal)token.Value!, unit);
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
            case TokenKind.Identifier when token.Text == "read" && Peek(1).Kind == TokenKind.Identifier:
                return ParseRead();
            case TokenKind.Identifier when token.Text is "explain" or "why" && StartsExplainTarget(Peek(1).Kind):
            {
                Advance();
                var target = ParseExpression(UnaryPower);
                return new ExplainExpr(token.Span.To(target.Span), token.Text == "why", target);
            }

            case TokenKind.Identifier when token.Text == "ask" && Peek(1).Kind == TokenKind.Identifier && Peek(1).Text == "secret":
            {
                // ask secret("Password"): ask with type: secret, typing hidden
                Advance();
                var secretToken = Advance();
                if (!Check(TokenKind.LParen))
                {
                    throw Unexpected("'(' after ask secret", "write: ask secret(\"Database password\")");
                }

                var arguments = ParseParenthesizedArguments(out var close);
                var secretType = new TypeExpr(secretToken.Span, "secret", []);
                arguments.Add(new Argument(secretToken.Span, "type", new TypeLiteralExpr(secretToken.Span, secretType), ArgumentKind.Named));
                return new CallExpr(token.Span.To(close), new NameExpr(token.Span, "ask"), arguments);
            }

            case TokenKind.Identifier when Peek(1).Kind == TokenKind.Arrow:
                return ParseLambda();
            case TokenKind.LParen when LambdaAhead():
                return ParseLambda();
            case TokenKind.Identifier when token.Text == "case" && IsWhen(NextAfterNewlines(1)):
                return ParseCase();
            case TokenKind.Identifier:
                Advance();
                return new NameExpr(token.Span, Name(token));
            case TokenKind.By or TokenKind.Args:
                // 'by' is a verb word, but it can also name a parameter: fn f(t, by: column) = t | group by by
                Advance();
                return new NameExpr(token.Span, token.Text);
            case TokenKind.Dollar:
            {
                Advance();
                var name = Expect(TokenKind.Identifier, "a variable name after $");
                return new VariableExpr(token.Span.To(name.Span), Name(name));
            }

            case TokenKind.LParen:
            {
                Advance();
                bool inShow = _inShowValue;
                _inShowValue = false; // show (read csv "x.csv" as Sale): inside parentheses 'as' belongs to the read
                try
                {
                    var inner = ParseExpression();
                    Expect(TokenKind.RParen, "')'");
                    return inner;
                }
                finally
                {
                    _inShowValue = inShow;
                }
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
            case TokenKind.Report:
            {
                Advance();
                var title = ParseExpression(PipePower + 1);
                if (!Check(TokenKind.Do))
                {
                    throw Unexpected("'do' after the report title", "write: report \"Revenue, November\" do … end");
                }

                var body = ParseBlock();
                return new ReportExpr(token.Span.To(body.Span), title, body);
            }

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

    private static readonly HashSet<string> JoinKinds = ["left", "anti", "inner"];

    /// <summary>Words that may follow a number without being its unit: top 3 by x, top: int = 3 ask "…", x desc.</summary>
    private static readonly HashSet<string> FollowWords = ["ask", "desc", "asc", "on", "values", "with", "join", "using", "within", "fill", "from", "to"];

    private Expr ParsePipeCall(Expr input)
    {
        // `… | show` shows the value, like a show statement.
        if (Check(TokenKind.Show))
        {
            var showToken = Advance();
            var representation = ParseShowAs();
            return new ShowExpr(input.Span.To(representation?.Span ?? showToken.Span), input, representation);
        }

        // The verb: a name, the keyword 'where', or two words such as 'group by' and 'left join'.
        Token nameToken;
        string name;
        var arguments = new List<Argument>();
        if (Check(TokenKind.Where))
        {
            nameToken = Advance();
            name = "where";
        }
        else
        {
            nameToken = Expect(TokenKind.Identifier, "a function name after '|'");
            name = Name(nameToken);
            if (Check(TokenKind.Dot) && Peek(1).Kind == TokenKind.Identifier)
            {
                // sales | charts_extra.waterfall: a function from a package
                Advance();
                var member = Advance();
                name = name + "." + Name(member);
                nameToken = new Token(TokenKind.Identifier, nameToken.Span.To(member.Span), name, name);
            }
            else if (name == "write" && Check(TokenKind.Identifier) && Current.Text == "sql")
            {
                return ParseWriteSql(input, nameToken);
            }
            else if (name == "group" && Check(TokenKind.By))
            {
                nameToken = new Token(TokenKind.Identifier, nameToken.Span.To(Advance().Span), "group by", "group by");
                name = "group by";
            }
            else if (JoinKinds.Contains(name) && Check(TokenKind.Identifier) && Current.Text == "join")
            {
                var kindToken = nameToken;
                nameToken = new Token(TokenKind.Identifier, kindToken.Span.To(Advance().Span), "join", "join");
                arguments.Add(new Argument(kindToken.Span, "kind", new StringExpr(kindToken.Span, [new TextSegment(name)]), ArgumentKind.Named));
                name = "join";
            }
        }

        var function = new NameExpr(nameToken.Span, name);
        TextSpan end = nameToken.Span;

        if (Check(TokenKind.LParen) && !ParenthesesStartAnExpression())
        {
            arguments.AddRange(ParseParenthesizedArguments(out end));
        }
        else
        {
            // Loose arguments: `x | round 2`, `where amount > 0`, `top 10 by total`, `join regions on region_id`.
            bool first = true;
            while (true)
            {
                if (TryParseClause(name, first, arguments, ref end))
                {
                    first = false;
                    continue;
                }

                if (!first || !CanStartLooseArgument(Current.Kind))
                {
                    break;
                }

                ParseLooseArgumentList(null, arguments, ref end);
                first = false;
            }
        }

        return new PipeExpr(input.Span.To(end), input, function, arguments);
    }

    /// <summary>
    /// <c>… | write sql db "visits"</c> appends the rows to a table; <c>… | write sql db "visits" upsert by id</c>
    /// updates the rows whose key is there and appends the others. Becomes the verb "write sql" with the
    /// database and table as plain arguments, the mode as <c>mode</c> and the keys as <c>by</c>.
    /// </summary>
    private PipeExpr ParseWriteSql(Expr input, Token writeToken)
    {
        var sqlToken = Advance();
        var nameToken = new Token(TokenKind.Identifier, writeToken.Span.To(sqlToken.Span), "write sql", "write sql");
        if (Check(TokenKind.Newline) || Check(TokenKind.EndOfFile) || Check(TokenKind.Pipe))
        {
            throw Unexpected("a database and a table name", "write: sales | write sql db \"sales\"");
        }

        var database = ParseExpression(PipePower + 1);
        if (Check(TokenKind.Newline) || Check(TokenKind.EndOfFile) || Check(TokenKind.Pipe))
        {
            throw Unexpected("the name of the table to write to", "write: sales | write sql db \"sales\"");
        }

        var table = ParseExpression(PipePower + 1);
        var arguments = new List<Argument>
        {
            new(database.Span, null, database),
            new(table.Span, null, table),
        };
        TextSpan end = table.Span;
        if (Check(TokenKind.Identifier) && Current.Text is "append" or "upsert")
        {
            var modeToken = Advance();
            arguments.Add(new Argument(modeToken.Span, "mode", new StringExpr(modeToken.Span, [new TextSegment(modeToken.Text)]), ArgumentKind.Named));
            end = modeToken.Span;
            if (modeToken.Text == "upsert")
            {
                if (!Check(TokenKind.By))
                {
                    throw Unexpected("'by' and the key columns after upsert", "write: sales | write sql db \"sales\" upsert by id");
                }

                Advance();
                ParseLooseArgumentList("by", arguments, ref end);
            }
        }

        return new PipeExpr(input.Span.To(end), input, new NameExpr(nameToken.Span, "write sql"), arguments);
    }

    /// <summary><c>as bars</c> or <c>as chart(x: month, y: total)</c> after show: the representation to use.</summary>
    private Expr? ParseShowAs()
    {
        if (!Match(TokenKind.As))
        {
            return null;
        }

        if (!Check(TokenKind.Identifier))
        {
            throw Unexpected("a representation after 'as'", "for example: show sales.amount as histogram");
        }

        return ParseExpression(PipePower + 1);
    }

    /// <summary>
    /// True when '(' after a verb starts an expression such as <c>where (a or b) and c</c>
    /// rather than an argument list such as <c>round(2)</c>.
    /// </summary>
    private bool ParenthesesStartAnExpression()
    {
        // chart(x: month, …): a named argument means an argument list.
        if (Peek(1).Kind is TokenKind.Identifier or TokenKind.By && Peek(2).Kind == TokenKind.Colon)
        {
            return false;
        }

        int depth = 0;
        int i = _pos;
        for (; i < _tokens.Count; i++)
        {
            var kind = _tokens[i].Kind;
            if (kind is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace)
            {
                depth++;
            }
            else if (kind is TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace)
            {
                depth--;
                if (depth == 0)
                {
                    break;
                }
            }
            else if (kind == TokenKind.EndOfFile)
            {
                return false;
            }
        }

        var after = i + 1 < _tokens.Count ? _tokens[i + 1].Kind : TokenKind.EndOfFile;
        if (after == TokenKind.Arrow)
        {
            return true; // map (a) => a * 2
        }

        return after != TokenKind.Pipe && (TryGetInfix(after, out _, out _) || after is TokenKind.Is or TokenKind.Dot or TokenKind.LBracket);
    }

    /// <summary>Verb words that start a named group of arguments: <c>by</c>, <c>on</c>, <c>values</c>, <c>expect one</c>, <c>save … with</c>.</summary>
    private bool TryParseClause(string verb, bool first, List<Argument> arguments, ref TextSpan end)
    {
        string? word = Current.Kind switch
        {
            TokenKind.By when !(first && verb == "group by") => "by",
            TokenKind.Expect => "expect",
            TokenKind.Identifier when !first && Current.Text is "on" or "values" or "using" => Current.Text,
            TokenKind.Identifier when !first && verb == "complete" && Current.Text is "fill" or "from" or "to" => Current.Text,
            TokenKind.Identifier when !first && verb == "save" && Current.Text == "with" => Current.Text, // save "x.pdf" with { … }
            _ => null,
        };
        if (word is null)
        {
            return false;
        }

        var wordToken = Advance();
        if (word == "expect")
        {
            var what = Current;
            if (what.Kind != TokenKind.Identifier || what.Text != "one")
            {
                throw Unexpected("'one' after 'expect'", "write: join regions on region_id expect one");
            }

            Advance();
            var span = wordToken.Span.To(what.Span);
            arguments.Add(new Argument(span, "expect", new StringExpr(what.Span, [new TextSegment("one")]), ArgumentKind.Named));
            end = span;
            return true;
        }

        if (!CanStartLooseArgument(Current.Kind))
        {
            throw Unexpected($"a value after '{word}'");
        }

        // complete month fill total = 0: the values new rows get, as name = value
        ParseLooseArgumentList(word == "fill" ? null : word, arguments, ref end, assignOnly: word == "fill");
        return true;
    }

    private void ParseLooseArgumentList(string? clause, List<Argument> arguments, ref TextSpan end, bool assignOnly = false)
    {
        do
        {
            var argument = ParseArgument(PipePower + 1);
            if (assignOnly && argument.Kind != ArgumentKind.Assign)
            {
                throw SinewException.Syntax("fill takes a column and its value", argument.Span, "write: fill total = 0");
            }

            if (clause is not null)
            {
                if (argument.Kind == ArgumentKind.Assign)
                {
                    throw SinewException.Syntax($"'{clause}' takes plain values", argument.Span);
                }

                // facet by region, columns: 3: a named argument after the clause keeps its own name.
                if (argument.IsPositional)
                {
                    argument = argument with { Name = clause, Kind = ArgumentKind.Named };
                }
            }

            arguments.Add(argument);
            end = argument.Span;
        }
        while (Match(TokenKind.Comma));
    }

    private static bool CanStartLooseArgument(TokenKind kind) => kind is
        TokenKind.Number or TokenKind.String or TokenKind.Date or TokenKind.DateTime or
        TokenKind.Identifier or TokenKind.True or TokenKind.False or TokenKind.Dollar or
        TokenKind.LBracket or TokenKind.LBrace or TokenKind.Minus or TokenKind.Not or
        TokenKind.LParen or TokenKind.By or TokenKind.If;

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
        // sum(amount, skip na): leave missing values out
        if (Check(TokenKind.Identifier) && Current.Text == "skip" && Peek(1).Kind == TokenKind.Identifier && Peek(1).Text == "na")
        {
            var skip = Advance();
            var na = Advance();
            var span = skip.Span.To(na.Span);
            return new Argument(span, "skip", new BoolExpr(span, true), ArgumentKind.Named);
        }

        bool nameFirst = Check(TokenKind.Identifier) || Check(TokenKind.By);

        // total = sum(amount): a new column
        if (nameFirst && Peek(1).Kind == TokenKind.Equal)
        {
            var nameToken = Advance();
            Advance(); // =
            var value = ParseOrdered(minPower);
            return new Argument(nameToken.Span.To(value.Span), Name(nameToken), value, ArgumentKind.Assign);
        }

        if (nameFirst && Peek(1).Kind == TokenKind.Colon)
        {
            var nameToken = Advance();
            Advance(); // colon

            // pct: dec(1) = share * 100: a new column with a declared type
            if (TypedAssignmentAhead())
            {
                var type = ParseType();
                Expect(TokenKind.Equal, "'='");
                var assigned = ParseOrdered(minPower);
                return new Argument(nameToken.Span.To(assigned.Span), Name(nameToken), assigned, ArgumentKind.Assign, type);
            }

            if (Name(nameToken) == "type" && Check(TokenKind.Identifier))
            {
                var type = ParseType();
                return new Argument(nameToken.Span.To(type.Span), "type", new TypeLiteralExpr(type.Span, type), ArgumentKind.Named);
            }

            var value = ParseOrdered(minPower);
            return new Argument(nameToken.Span.To(value.Span), Name(nameToken), value, ArgumentKind.Named);
        }

        var expr = ParseOrdered(minPower);
        return new Argument(expr.Span, null, expr);
    }

    /// <summary>An expression, optionally followed by <c>desc</c> or <c>asc</c>.</summary>
    private Expr ParseOrdered(int minPower)
    {
        var expr = ParseExpression(minPower);
        if (Check(TokenKind.Identifier) && Current.Text is "desc" or "asc")
        {
            var word = Advance();
            return new OrderExpr(expr.Span.To(word.Span), expr, word.Text == "desc");
        }

        return expr;
    }

    /// <summary>After <c>name:</c>, true when an '=' follows at the same bracket depth, as in <c>pct: dec(1) = …</c>.</summary>
    private bool TypedAssignmentAhead()
    {
        int depth = 0;
        for (int i = _pos; i < _tokens.Count; i++)
        {
            switch (_tokens[i].Kind)
            {
                case TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace:
                    depth++;
                    break;
                case TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace:
                    if (--depth < 0)
                    {
                        return false;
                    }

                    break;
                case TokenKind.Equal when depth == 0:
                    return true;
                case TokenKind.Comma or TokenKind.Newline or TokenKind.Pipe or TokenKind.EndOfFile when depth == 0:
                    return false;
            }
        }

        return false;
    }

    private ReadExpr ParseRead()
    {
        var readToken = Advance();
        var formatToken = Advance();
        string format = Name(formatToken);
        Expr? source = null;
        TextSpan end = formatToken.Span;
        if (Check(TokenKind.Identifier) && Current.Text == "stdin")
        {
            end = Advance().Span;
        }
        else
        {
            source = ParseExpression(PipePower + 1);
            end = source.Span;
        }

        Expr? query = null, sheet = null, range = null;
        if (format == "sql")
        {
            if (source is null || Check(TokenKind.Newline) || Check(TokenKind.EndOfFile))
            {
                throw Unexpected("a database and a query", "write: read sql db \"select * from visits\"");
            }

            query = ParseExpression(PipePower + 1);
            end = query.Span;
        }

        var types = new List<ColumnTypeDecl>();
        Expr? options = null;
        Expr? schema = null;
        Expr? cache = null;
        while (true)
        {
            if (Check(TokenKind.Identifier) && Current.Text == "cache" && format == "sql")
            {
                Advance();
                cache = ParseExpression(PipePower + 1);
                end = cache.Span;
            }
            else if (Check(TokenKind.Identifier) && Current.Text is "sheet" or "range" && format == "xlsx")
            {
                bool isSheet = Advance().Text == "sheet";
                var clause = ParseExpression(PipePower + 1);
                if (isSheet)
                {
                    sheet = clause;
                }
                else
                {
                    range = clause;
                }

                end = clause.Span;
            }
            else if (Check(TokenKind.As) && !WatchNameAhead() && !(Peek(1).Kind == TokenKind.Identifier && ShowAsAhead(1)))
            {
                Advance();
                if (Check(TokenKind.Identifier) && !ShowAsAhead())
                {
                    // as Sale, or as sales_types.Sale: a named schema
                    if (schema is not null)
                    {
                        throw Unexpected("one schema name", "a read takes one named schema; add more columns with as { … }");
                    }

                    var nameToken = Advance();
                    schema = new NameExpr(nameToken.Span, Name(nameToken));
                    if (Check(TokenKind.Dot) && Peek(1).Kind == TokenKind.Identifier)
                    {
                        Advance();
                        var member = Advance();
                        schema = new MemberExpr(nameToken.Span.To(member.Span), schema, Name(member), member.Span);
                    }

                    end = schema.Span;
                    continue;
                }

                Expect(TokenKind.LBrace, "'{' with column types, as in as { amount: dec(2) }, or a schema name");
                end = ParseColumnTypes(types);
            }
            else if (Check(TokenKind.Identifier) && Current.Text == "with")
            {
                Advance();
                options = ParseExpression(PipePower + 1);
                end = options.Span;
            }
            else
            {
                break;
            }
        }

        return new ReadExpr(readToken.Span.To(end), format, formatToken.Span, source, types, options)
        {
            Query = query,
            Sheet = sheet,
            Range = range,
            Schema = schema,
            Cache = cache,
        };
    }

    /// <summary>The <c>name: type, …</c> list of <c>as { … }</c> and of a schema, after its '{'; returns the '}'.</summary>
    private TextSpan ParseColumnTypes(List<ColumnTypeDecl> types)
    {
        SkipNewlines();
        while (!Check(TokenKind.RBrace))
        {
            var nameToken = Expect(TokenKind.Identifier, "a column name");
            Expect(TokenKind.Colon, "':' after the column name");
            var type = ParseType();
            if (types.Any(t => t.Name == Name(nameToken)))
            {
                throw SinewException.Syntax($"column '{Name(nameToken)}' has two types here", nameToken.Span);
            }

            types.Add(new ColumnTypeDecl(nameToken.Span.To(type.Span), Name(nameToken), type));
            SkipNewlines();
            if (!Match(TokenKind.Comma))
            {
                break;
            }

            SkipNewlines();
        }

        return Expect(TokenKind.RBrace, "'}' or ','").Span;
    }

    /// <summary><c>type Sale = { amount: zl dec(2), date: date }</c>.</summary>
    private SchemaStatement ParseSchema()
    {
        var typeToken = Advance();
        var nameToken = Expect(TokenKind.Identifier, "a name for the schema");
        Expect(TokenKind.Equal, "'='");
        Expect(TokenKind.LBrace, "'{' with column types, as in type Sale = { amount: dec(2), date: date }");
        var columns = new List<ColumnTypeDecl>();
        var end = ParseColumnTypes(columns);
        if (columns.Count == 0)
        {
            throw SinewException.Syntax("a schema needs at least one column", typeToken.Span.To(end), "write: type Sale = { amount: dec(2), date: date }");
        }

        return new SchemaStatement(typeToken.Span.To(end), Name(nameToken), nameToken.Span, columns);
    }

    /// <summary>
    /// True when the name at <paramref name="offset"/> is the representation of the show statement being
    /// parsed, as in <c>show read csv "x.csv" as table</c>, rather than a schema.
    /// </summary>
    private bool ShowAsAhead(int offset = 0)
    {
        if (!_inShowValue)
        {
            return false;
        }

        int i = offset + 1;
        if (Peek(i).Kind == TokenKind.Dot && Peek(i + 1).Kind == TokenKind.Identifier)
        {
            i += 2;
        }

        return Peek(i).Kind != TokenKind.As;
    }

    /// <summary><c>as visits</c> at the end of a watch line names the table; <c>as { … }</c> declares column types.</summary>
    private bool WatchNameAhead() =>
        _inWatch && Peek(1).Kind == TokenKind.Identifier &&
        (Peek(2).Kind is TokenKind.Newline or TokenKind.EndOfFile or TokenKind.End || (Peek(2).Kind == TokenKind.Identifier && Peek(2).Text == "every"));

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

    /// <summary>True at <c>(a, b) =></c>: parentheses holding only names, followed by an arrow.</summary>
    private bool LambdaAhead()
    {
        int i = _pos + 1;
        if (_tokens[i].Kind == TokenKind.Identifier)
        {
            i++;
            while (_tokens[i].Kind == TokenKind.Comma && _tokens[i + 1].Kind == TokenKind.Identifier)
            {
                i += 2;
            }
        }

        return _tokens[i].Kind == TokenKind.RParen && i + 1 < _tokens.Count && _tokens[i + 1].Kind == TokenKind.Arrow;
    }

    /// <summary><c>x => x * 2</c> or <c>(a, b) => a + b</c>: a function without a name.</summary>
    private LambdaExpr ParseLambda()
    {
        var start = Current;
        var parameters = new List<Parameter>();
        if (Match(TokenKind.LParen))
        {
            while (!Check(TokenKind.RParen))
            {
                var name = Expect(TokenKind.Identifier, "a parameter name");
                if (parameters.Any(p => p.Name == Name(name)))
                {
                    throw SinewException.Syntax($"parameter '{Name(name)}' appears twice", name.Span);
                }

                parameters.Add(new Parameter(name.Span, Name(name), null, null));
                if (!Match(TokenKind.Comma))
                {
                    break;
                }
            }

            Expect(TokenKind.RParen, "')'");
        }
        else
        {
            var name = Advance();
            parameters.Add(new Parameter(name.Span, Name(name), null, null));
        }

        Expect(TokenKind.Arrow, "'=>'");
        var body = ParseExpression(_minPower);
        return new LambdaExpr(start.Span.To(body.Span), parameters, body);
    }

    private static bool IsWhen(Token token) => token.Kind == TokenKind.Identifier && token.Text == "when";

    /// <summary>The token <paramref name="offset"/> places ahead, skipping line breaks.</summary>
    private Token NextAfterNewlines(int offset)
    {
        int i = _pos + offset;
        while (i < _tokens.Count - 1 && _tokens[i].Kind == TokenKind.Newline)
        {
            i++;
        }

        return _tokens[Math.Min(i, _tokens.Count - 1)];
    }

    /// <summary>
    /// <c>case when a > 1 do "big" when a > 0 do "small" else "none" end</c>: the first branch whose condition
    /// holds. It is built as a chain of ifs, marked so errors name 'when'.
    /// </summary>
    private IfExpr ParseCase()
    {
        var caseToken = Advance();
        SkipNewlines();
        var branches = new List<(Token When, Expr Condition, BlockExpr Body)>();
        bool AtBranchEnd() => IsWhen(Current) || Check(TokenKind.Else) || Check(TokenKind.End);
        while (IsWhen(Current))
        {
            var whenToken = Advance();
            var condition = ParseExpression();
            var doToken = Expect(TokenKind.Do, "'do' after the condition", "write: case when x > 0 do \"positive\" else \"other\" end");
            var statements = ParseStatements(AtBranchEnd);
            if (statements.Count == 0)
            {
                throw Unexpected("a value after 'do'");
            }

            branches.Add((whenToken, condition, new BlockExpr(doToken.Span.To(statements[^1].Span), statements)));
        }

        BlockExpr? elseBlock = null;
        if (Check(TokenKind.Else))
        {
            var elseToken = Advance();
            var statements = ParseStatements(TokenKind.End);
            elseBlock = new BlockExpr(elseToken.Span.To(statements.Count > 0 ? statements[^1].Span : elseToken.Span), statements);
        }

        var endToken = ExpectEnd(caseToken, "case", "'when', 'else' or 'end'");
        Expr? next = elseBlock;
        for (int i = branches.Count - 1; i >= 0; i--)
        {
            var (when, condition, body) = branches[i];
            var start = i == 0 ? caseToken.Span : when.Span;
            next = new IfExpr(start.To(endToken.Span), condition, body, next) { Keyword = "when" };
        }

        return (IfExpr)next!;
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
