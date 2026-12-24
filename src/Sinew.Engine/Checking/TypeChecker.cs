using System.Collections.Immutable;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Checking;

/// <summary>
/// Checks a program before it runs, so a mistake such as adding kilograms to zloty stops the run before
/// any data is read. It reads only the first lines of CSV files, for their column names.
/// </summary>
/// <remarks>
/// The checker is gradual: what it cannot know before running (the type of a column nobody declared, the
/// result of a pivot) is unknown, and nothing unknown is an error. It reports an error only when the run
/// would certainly fail at that point, with the same message the run would give.
/// </remarks>
public sealed class TypeChecker
{
    private readonly Interpreter _interpreter;
    private readonly UnitScope _units;
    private readonly HashSet<FunctionStatement> _checkedFunctions = [];

    /// <summary>The table whose columns the names in a verb argument refer to, while checking one.</summary>
    private VerbScope? _verb;

    /// <summary>True inside expect and warn, where t.column means one row's value.</summary>
    private bool _rowwise;

    private sealed record VerbScope(TableT? Table, CheckScope Variables);

    public TypeChecker(Interpreter interpreter)
    {
        _interpreter = interpreter;
        _units = interpreter.Units.Clone();
    }

    /// <summary>Problems that do not stop the run, such as a binding that takes a built-in function's name.</summary>
    public List<SinewException> Warnings { get; } = [];

    private readonly Dictionary<(CheckScope Scope, string Name), SymbolInfo> _symbols = [];
    private SourceText? _source;

    /// <summary>Records that <paramref name="name"/> is bound in <paramref name="scope"/> at <paramref name="span"/>, for an editor.</summary>
    private void Bound(CheckScope scope, string name, TextSpan span, SymbolKind kind)
    {
        if (Insight is null || span.Source != _source || span.Length <= 0)
        {
            return;
        }

        // Binding a name again in the same scope is the same name: renaming one place renames them all.
        if (!_symbols.TryGetValue((scope, name), out var symbol))
        {
            symbol = new SymbolInfo(name, kind);
            _symbols[(scope, name)] = symbol;
            Insight.Symbols.Add(symbol);
        }

        if (!symbol.Places.Any(p => p.Start == span.Start))
        {
            symbol.Places.Add((span.Start, span.Length, true));
        }
    }

    /// <summary>Records a use of <paramref name="name"/>, written at <paramref name="span"/>, for an editor.</summary>
    private void Used(CheckScope scope, string name, TextSpan span)
    {
        if (Insight is null || span.Source != _source || scope.Owner(name) is not { } owner || !_symbols.TryGetValue((owner, name), out var symbol))
        {
            return;
        }

        if (!symbol.Places.Any(p => p.Start == span.Start))
        {
            symbol.Places.Add((span.Start, span.Length, false));
        }
    }

    /// <summary>Where to record bindings and verb tables for an editor, or null.</summary>
    public CheckInsight? Insight { get; init; }

    /// <summary>
    /// Checks a whole program against the interpreter's current names. Throws the first error found and
    /// returns the warnings.
    /// </summary>
    public static IReadOnlyList<SinewException> Check(Interpreter interpreter, ProgramSyntax program) => Check(interpreter, program, includeGlobals: true);

    /// <summary>
    /// Checks a program. Without <paramref name="includeGlobals"/> only built-in names are known, as for a
    /// package's files, which cannot see the program that uses them.
    /// </summary>
    public static IReadOnlyList<SinewException> Check(Interpreter interpreter, ProgramSyntax program, bool includeGlobals)
        => Check(interpreter, program, includeGlobals, insight: null);

    /// <summary>Checks a program and records what it learns in <paramref name="insight"/>, for an editor.</summary>
    public static IReadOnlyList<SinewException> Check(Interpreter interpreter, ProgramSyntax program, bool includeGlobals, CheckInsight? insight)
    {
        var root = new CheckScope();
        foreach (string name in interpreter.Root.AllNames())
        {
            if (interpreter.Root.TryGet(name, out var value))
            {
                root.Define(name, CType.Of(value));
                insight?.Builtins.Add((name, CType.Of(value), value is VerbFunction));
            }
        }

        var globals = new CheckScope(root);
        foreach (string name in includeGlobals ? interpreter.Globals.LocalNames : [])
        {
            if (interpreter.Globals.TryGet(name, out var value))
            {
                globals.Define(name, CType.Of(value));
            }
        }

        if (!globals.TryGet("args", out _))
        {
            globals.Define("args", new RecordT(default));
        }

        foreach (string name in globals.LocalNames)
        {
            if (globals.TryGet(name, out var type))
            {
                insight?.Bindings.Add((name, -1, type));
            }
        }

        var checker = new TypeChecker(interpreter) { Insight = insight, _source = program.Source };
        checker.Statements(program.Statements, globals);
        return checker.Warnings;
    }

    // ----- Statements -----

    private CType Statements(IReadOnlyList<Statement> statements, CheckScope scope)
    {
        CType last = SimpleT.Missing;
        var functions = new List<(FunctionStatement, CheckScope)>();
        foreach (var statement in statements)
        {
            last = Statement(statement, scope, functions);
        }

        // Function bodies are checked once every name of their scope is bound, so they may call later functions.
        foreach (var (function, closure) in functions)
        {
            FunctionBody(function, closure);
        }

        return last;
    }

    private CType Statement(Statement statement, CheckScope scope, List<(FunctionStatement, CheckScope)> functions)
    {
        switch (statement)
        {
            case BindingStatement binding:
            {
                var type = Expression(binding.Value, scope);
                if (binding.Type is not null)
                {
                    type = Declared(type, Resolve(binding.Type), binding.Value.Span, $"'{binding.Name}'");
                }

                RefuseMixedMoney(type, binding.NameSpan);
                if (_interpreter.Root.TryGet(binding.Name, out var builtin) && builtin is VerbFunction || Binder.IsAggregateName(binding.Name))
                {
                    Warnings.Add(new SinewException(
                        ErrorKind.Type,
                        $"'{binding.Name}' is also a built-in function",
                        binding.NameSpan,
                        $"after | and inside table verbs {binding.Name} still means the built-in; a different name avoids confusion, such as {binding.Name}_value"));
                }

                scope.Define(binding.Name, type);
                Bound(scope, binding.Name, binding.NameSpan, SymbolKind.Variable);
                Insight?.Bindings.Add((binding.Name, binding.Span.Start, type));
                return SimpleT.Missing;
            }

            case WatchStatement watch:
            {
                CType table = watch.Source switch
                {
                    ReadExpr read => Read(read, scope),
                    StringExpr { Segments: [TextSegment path] } literal when path.Text.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && path.Text.IndexOfAny(['*', '?']) < 0
                        => Read(new ReadExpr(literal.Span, "csv", literal.Span, literal, [], null), scope),
                    var other => Ignore(Expression(other, scope)),
                };
                if (watch.Every is not null)
                {
                    Live.Watching.Interval(watch.Every);
                }

                scope.Define(watch.Name, table);
                Bound(scope, watch.Name, watch.NameSpan, SymbolKind.Variable);
                Insight?.Bindings.Add((watch.Name, watch.Span.Start, table));
                return SimpleT.Missing;
            }

            case TextStatement text:
                RefuseMixedMoney(Expression(text.Value, scope), text.Value.Span);
                return SimpleT.Missing;

            case SectionStatement section:
                Expression(section.Title, scope);
                Statements(section.Body.Statements, new CheckScope(scope));
                return SimpleT.Missing;

            case FunctionStatement function:
                foreach (var parameter in function.Parameters.Where(p => p.Type is not null))
                {
                    Resolve(parameter.Type!);
                }

                scope.Define(function.Name, new FunctionT(null, function));
                Bound(scope, function.Name, function.NameSpan, SymbolKind.Function);
                Insight?.Bindings.Add((function.Name, function.Span.Start, new FunctionT(null, function)));
                functions.Add((function, scope));
                return SimpleT.Missing;

            case ShowStatement show:
            {
                if (show.As is CallExpr { Callee: NameExpr callee } call)
                {
                    Pipe(new PipeExpr(show.Value.Span.To(call.Span), show.Value, callee, call.Arguments), scope);
                }
                else
                {
                    RefuseMixedMoney(Expression(show.Value, scope), show.Value.Span);
                }

                return SimpleT.Missing;
            }

            case UnitStatement unit:
                UnitArithmetic.Declare(_units, unit, _interpreter.AllowRebinding);
                return SimpleT.Missing;

            case SchemaStatement schema:
                foreach (var column in schema.Columns)
                {
                    Resolve(column.Type);
                }

                scope.Define(schema.Name, new SchemaT(new SchemaValue(schema.Name, schema.Columns)));
                return SimpleT.Missing;

            case CheckStatement check:
            {
                bool saved = _rowwise;
                _rowwise = true;
                try
                {
                    Expression(check.Condition, scope);
                }
                finally
                {
                    _rowwise = saved;
                }

                return SimpleT.Missing;
            }

            case ArgsStatement args:
                foreach (var argument in args.Arguments)
                {
                    if (argument.Default is not null)
                    {
                        Expression(argument.Default, scope);
                    }

                    var type = CType.Of(Resolve(argument.Type), out _);
                    scope.Define(argument.Name, type);
                    Bound(scope, argument.Name, argument.NameSpan, SymbolKind.Argument);
                }

                return SimpleT.Missing;

            case ExpressionStatement expression:
                return Expression(expression.Expr, scope);

            case UseStatement use:
            {
                // loading the package here lets its names, types and units be checked before anything runs
                var module = _interpreter.LoadModule(use.Module, use.ModuleSpan);
                foreach (string unit in _interpreter.Units.Names)
                {
                    if (!_units.Contains(unit) && _interpreter.Units.TryGet(unit, out var definition))
                    {
                        _units.Define(definition);
                    }
                }

                if (use.Imports is null)
                {
                    scope.Define(use.Alias ?? use.Module, new ModuleT(module));
                    Insight?.Bindings.Add((use.Alias ?? use.Module, use.Span.Start, new ModuleT(module)));
                }
                else
                {
                    foreach (var import in use.Imports)
                    {
                        var type = CType.Of(ModuleMembers.Get(module, import.Name, import.Span));
                        scope.Define(import.BoundName, type);
                        Insight?.Bindings.Add((import.BoundName, import.Span.Start, type));
                    }
                }

                return SimpleT.Missing;
            }

            default:
                return UnknownT.Instance;
        }
    }

    private void FunctionBody(FunctionStatement function, CheckScope closure)
    {
        if (!_checkedFunctions.Add(function))
        {
            return;
        }

        var scope = new CheckScope(closure);
        foreach (var parameter in function.Parameters)
        {
            var type = parameter.Type is null ? UnknownT.Instance : CType.Of(Resolve(parameter.Type), out _);
            if (parameter.Default is not null)
            {
                Expression(parameter.Default, scope);
            }

            scope.Define(parameter.Name, type);
            Bound(scope, parameter.Name, new TextSpan(parameter.Span.Source, parameter.Span.Start, Math.Min(parameter.Name.Length, parameter.Span.Length)), SymbolKind.Parameter);
        }

        var saved = _verb;
        _verb = null;
        try
        {
            Expression(function.Body, scope);
        }
        finally
        {
            _verb = saved;
        }
    }

    private SinewType Resolve(TypeExpr type) => TypeResolver.Resolve(type, _units);

    /// <summary>What a value of type <paramref name="type"/> becomes when declared <paramref name="declared"/>; errors as the run would.</summary>
    private static CType Declared(CType type, SinewType declared, TextSpan span, string what)
    {
        var inner = declared is OptionalType optional ? optional.Inner : declared;
        if (type is NumberT { Certain: true } n)
        {
            switch (inner)
            {
                case QuantityType quantity when n.Unit is null:
                    throw SinewException.Runtime($"{what} is {quantity.Name} but this is a plain number", span, $"write the unit, as in 5 {quantity.Unit.Name}");
                case QuantityType quantity when !n.Unit!.SameDimension(quantity.Unit):
                    throw SinewException.Runtime(
                        $"{what} is {quantity.Name} but this is an amount in {n.Unit.Name}",
                        span,
                        n.Unit.Currency is not null && quantity.Unit.Currency is not null
                            ? $"convert it with exchange rates: x | to {quantity.Unit.Name} using rates"
                            : null);
                case DecimalType or IntType or FloatType when n.Unit is { } unit:
                    throw SinewException.Runtime(
                        $"{what} is {inner.Name} but this is an amount in {unit.Name}",
                        span,
                        $"declare it as {unit.Name}{(inner is DecimalType { Places: not null } ? " " + inner.Name : "")}, or divide by 1 {unit.Name} for a plain number");
            }
        }

        var result = CType.Of(declared, out _);
        return result is UnknownT ? type : result;
    }

    private static void RefuseMixedMoney(CType type, TextSpan span)
    {
        // The run names the amounts in its message, which only the values show: it reports this itself.
        _ = type;
        _ = span;
    }

    // ----- Expressions -----

    private CType Expression(Expr expr, CheckScope scope)
    {
        switch (expr)
        {
            case NumberExpr number when Durations.FromLiteral(number, _units) is not null:
                return SimpleT.Duration;
            case NumberExpr number:
                return new NumberT(number.Unit is null ? null : TypeResolver.ResolveUnit(number.Unit, _units, inType: false));
            case BoolExpr:
                return SimpleT.Bool;
            case StringExpr text:
                foreach (var segment in text.Segments.OfType<ExprSegment>())
                {
                    Expression(segment.Expr, scope);
                }

                return SimpleT.Text;
            case DateExpr:
                return SimpleT.Date;
            case DateTimeExpr:
                return SimpleT.DateTime;
            case NameExpr name:
            {
                var type = Name(name.Name, name.Span, scope, variable: false, out bool column);
                if (!column)
                {
                    Used(scope, name.Name, name.Span);
                }

                return type;
            }

            case VariableExpr variable:
            {
                var type = Name(variable.Name, variable.Span, scope, variable: true, out _);
                // $name: the name starts after the $.
                Used(scope, variable.Name, new TextSpan(variable.Span.Source, variable.Span.End - variable.Name.Length, variable.Name.Length));
                return type;
            }
            case ListExpr list:
                return new ListT(CType.Join(list.Items.Select(item => Expression(item, scope)).ToList()));
            case RecordExpr record:
                return new RecordT([.. record.Fields.Select(f => (f.Name, Expression(f.Value, scope)))]);
            case UnaryExpr unary:
            {
                var operand = Expression(unary.Operand, scope);
                return unary.Op == UnaryOp.Not ? SimpleT.Bool : operand is NumberT ? operand : UnknownT.Instance;
            }

            case BinaryExpr binary:
                return Binary(binary, scope);
            case MemberExpr member:
                return Member(member, scope);
            case IndexExpr index:
                return Index(index, scope);
            case CallExpr call:
                return Call(call, scope);
            case PipeExpr pipe:
                return Pipe(pipe, scope);
            case ReadExpr read:
                return Read(read, scope);
            case ShowExpr show:
                if (show.As is CallExpr { Callee: NameExpr callee } representation)
                {
                    Pipe(new PipeExpr(show.Value.Span.To(representation.Span), show.Value, callee, representation.Arguments), scope);
                }
                else
                {
                    Expression(show.Value, scope);
                }

                return UnknownT.Instance;
            case IsMissingExpr missing:
                Expression(missing.Value, scope);
                return SimpleT.Bool;
            case IsUniqueExpr unique:
                Expression(unique.Value, scope);
                return SimpleT.Bool;
            case NoMissingExpr noMissing:
                Expression(noMissing.Value, scope);
                return SimpleT.Bool;
            case WithinExpr within:
                Expression(within.Value, scope);
                Expression(within.Amount, scope);
                return SimpleT.Bool;
            case ExplainExpr explain:
                Expression(explain.Target, scope);
                return UnknownT.Instance;
            case TypeLiteralExpr type:
                Resolve(type.Type);
                return UnknownT.Instance;
            case OrderExpr order:
                return Expression(order.Value, scope);
            case IfExpr ifExpr:
            {
                Expression(ifExpr.Condition, scope);
                var then = Expression(ifExpr.Then, scope);
                return ifExpr.Else is null ? UnknownT.Instance : CType.Join(then, Expression(ifExpr.Else, scope));
            }

            case BlockExpr block:
                return Statements(block.Statements, new CheckScope(scope));
            case LambdaExpr lambda:
                FunctionBody(lambda.Declaration, scope);
                return new FunctionT(null, lambda.Declaration);
            case ReportExpr report:
                Expression(report.Title, scope);
                Statements(report.Body.Statements, new CheckScope(scope));
                return UnknownT.Instance;
            default:
                return UnknownT.Instance;
        }
    }

    /// <summary>A name: a variable, or inside a table verb a column first.</summary>
    private CType Name(string name, TextSpan span, CheckScope scope, bool variable, out bool isColumn)
    {
        isColumn = false;
        if (_verb is { } verb)
        {
            if (!variable && verb.Table?.Column(name) is { } column)
            {
                isColumn = true;
                return column.Type;
            }

            if (scope.TryGet(name, out var value))
            {
                return value is ColumnRefT { Column: { } referenced } && verb.Table?.Column(referenced) is { } target ? target.Type : value;
            }

            if (variable)
            {
                throw SinewException.Runtime($"unknown variable '${name}'", span, Suggestions.DidYouMean(name, scope.AllNames()));
            }

            if (verb.Table is not { } table)
            {
                isColumn = true;
                return UnknownT.Instance; // a column of a table whose columns only the data shows
            }

            string? hint = Suggestions.DidYouMean(name, table.Names) ?? Suggestions.DidYouMean(name, UserNames(scope));
            string columns = "columns: " + string.Join(", ", table.Names);
            throw table.Columns.Length == 0
                ? SinewException.Runtime($"unknown name '{name}'", span, hint)
                : new SinewException(ErrorKind.Type, $"unknown column '{name}'", span, hint is null ? columns : $"{hint} ({columns})");
        }

        if (scope.TryGet(name, out var type))
        {
            return type;
        }

        throw SinewException.Runtime($"unknown name '{name}'", span, Suggestions.DidYouMean(name, scope.AllNames()));
    }

    /// <summary>The names the program bound itself, without the built-ins.</summary>
    private static IEnumerable<string> UserNames(CheckScope scope)
    {
        for (var s = scope; s?.Parent is not null; s = s.Parent)
        {
            foreach (string name in s.LocalNames)
            {
                yield return name;
            }
        }
    }

    private static SinewException UnknownColumn(TableT table, string name, TextSpan span)
    {
        string? hint = Suggestions.DidYouMean(name, table.Names);
        string columns = "columns: " + string.Join(", ", table.Names);
        return new SinewException(ErrorKind.Type, $"unknown column '{name}'", span, hint is null ? columns : $"{hint} ({columns})");
    }

    private CType Member(MemberExpr member, CheckScope scope)
    {
        var target = Expression(member.Target, scope);
        switch (target)
        {
            case TableT table:
                var column = table.Column(member.Name) ?? throw UnknownColumn(table, member.Name, member.NameSpan);
                return _rowwise ? column.Type : new ListT(column.Type);
            case RecordT record:
                return record.Field(member.Name) ?? UnknownT.Instance;
            case ModuleT module:
                return CType.Of(ModuleMembers.Get(module.Module, member.Name, member.NameSpan));
            default:
                return UnknownT.Instance;
        }
    }

    private CType Index(IndexExpr index, CheckScope scope)
    {
        var target = Expression(index.Target, scope);
        var key = Expression(index.Index, scope);
        return (target, key) switch
        {
            (TableT table, NumberT) => new RecordT([.. table.Columns.Select(c => (c.Name, c.Type))]),
            (ListT list, NumberT) => list.Item,
            _ => UnknownT.Instance,
        };
    }

    // ----- Operators -----

    private CType Binary(BinaryExpr binary, CheckScope scope)
    {
        var left = Expression(binary.Left, scope);
        var right = Expression(binary.Right, scope);
        switch (binary.Op)
        {
            case BinaryOp.And or BinaryOp.Or or BinaryOp.In:
                return SimpleT.Bool;
            case BinaryOp.PlusMinus:
                return UnknownT.Instance;
            case BinaryOp.Equal or BinaryOp.NotEqual or BinaryOp.Less or BinaryOp.LessEqual or BinaryOp.Greater or BinaryOp.GreaterEqual:
                if ((left as MixedT ?? right as MixedT) is { } mixedCompared)
                {
                    throw Operators.MixedComparison(binary, mixedCompared.First);
                }

                if (left is NumberT x && right is NumberT y)
                {
                    SameUnit(binary, x, y, "compare");
                }

                return SimpleT.Bool;
        }

        if (left is SimpleT { Name: "date" } && right is NumberT { UnitKnown: true, Unit: { } days } && binary.Op is BinaryOp.Add or BinaryOp.Subtract)
        {
            throw SinewException.Runtime($"dates move by a plain number of days, not by {days.Name}", binary.OperatorSpan);
        }

        if (left is not NumberT a || right is not NumberT b)
        {
            return (left as MixedT ?? right as MixedT) is { } mixed && binary.Op is BinaryOp.Add or BinaryOp.Subtract ? mixed : UnknownT.Instance;
        }

        if (a.Kind != b.Kind && a.Kind != NumberKind.Unknown && b.Kind != NumberKind.Unknown)
        {
            throw SinewException.Runtime(
                "cannot mix float and number in one operation",
                binary.OperatorSpan,
                "convert one side explicitly: float(x) or decimal(x)");
        }

        if (a.Kind == NumberKind.Float && b.Kind == NumberKind.Float)
        {
            return NumberT.Float;
        }

        switch (binary.Op)
        {
            case BinaryOp.Add or BinaryOp.Subtract:
                if (a.Certain && b.Certain && a.Unit is { Currency: not null } && b.Unit is { Currency: not null } && !a.Unit.SameDimension(b.Unit))
                {
                    return new MixedT(a.Unit);
                }

                return SameUnit(binary, a, b, binary.Op == BinaryOp.Add ? "add" : "subtract");
            case BinaryOp.Modulo:
                return SameUnit(binary, a, b, "take the remainder of");
            default:
                if (!a.UnitKnown || !b.UnitKnown)
                {
                    return NumberT.Any;
                }

                var (unit, _) = Unit.Multiply(a.Unit, b.Unit, binary.Op == BinaryOp.Divide ? -1 : 1);
                return new NumberT(unit, a.Kind == NumberKind.Unknown || b.Kind == NumberKind.Unknown ? NumberKind.Unknown : NumberKind.Decimal);
        }
    }

    /// <summary>Two numbers brought to one unit, as <see cref="Operators"/> does; errors when they measure different things.</summary>
    private static NumberT SameUnit(BinaryExpr expr, NumberT x, NumberT y, string verb)
    {
        if (!x.UnitKnown || !y.UnitKnown)
        {
            return NumberT.Any;
        }

        if (x.Unit == y.Unit)
        {
            return x.Kind == y.Kind ? x : x with { Kind = NumberKind.Unknown };
        }

        if (!x.Certain || !y.Certain)
        {
            return NumberT.Any;
        }

        if (x.Unit is null || y.Unit is null)
        {
            var unit = (x.Unit ?? y.Unit)!;
            throw SinewException.Runtime(
                $"cannot {verb} {x.Name} and {y.Name}",
                expr.OperatorSpan,
                $"give the plain number a unit, as in 5 {unit.Name}");
        }

        if (!x.Unit.SameDimension(y.Unit))
        {
            throw Operators.UnitMismatch(expr, x.Unit, y.Unit, verb);
        }

        return new NumberT(Unit.Larger(x.Unit, y.Unit));
    }

    // ----- Calls -----

    private CType Call(CallExpr call, CheckScope scope)
    {
        if (call.Callee is not NameExpr { Name: var name } callee)
        {
            if (Expression(call.Callee, scope) is FunctionT { Builtin: SyntaxFunction })
            {
                return UnknownT.Instance; // a plugin's chart mark reads its arguments as columns
            }

            Arguments(call.Arguments, scope, null);
            return UnknownT.Instance;
        }

        CType function;
        if (_verb is not null)
        {
            if (!scope.TryGet(name, out function))
            {
                throw SinewException.Runtime($"unknown function '{name}'", callee.Span, Suggestions.DidYouMean(name, scope.AllNames()));
            }
        }
        else
        {
            function = Name(name, callee.Span, scope, variable: false, out _);
        }

        if (function is FunctionT { Builtin: null })
        {
            Used(scope, name, callee.Span);
        }

        if (_interpreter.Root.TryGet(name, out var builtin) && builtin is FunctionValue builtinFunction &&
            (function is not FunctionT || (_verb is not null && Binder.IsAggregateName(name))))
        {
            // count = 3 does not hide count(), and inside a verb sum() is always the aggregate
            function = new FunctionT(builtinFunction, null);
        }

        if (function is FunctionT { Builtin: VerbFunction { Fallback: BuiltinFunction scalar } })
        {
            function = new FunctionT(scalar, null); // count(x) called directly is the aggregate
        }

        return Invoke(function, name, null, call.Arguments, scope);
    }

    private CType Pipe(PipeExpr pipe, CheckScope scope)
    {
        var input = Expression(pipe.Input, scope);
        string name = pipe.Function.Name;
        CType function;
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot > 0)
        {
            var target = Name(name[..dot], pipe.Function.Span with { Length = dot }, scope, variable: false, out _);
            function = target is ModuleT module
                ? CType.Of(ModuleMembers.Get(module.Module, name[(dot + 1)..], pipe.Function.Span))
                : UnknownT.Instance;
        }
        else if (_verb is not null)
        {
            function = scope.TryGet(name, out var found) ? found : UnknownT.Instance;
        }
        else
        {
            function = Name(name, pipe.Function.Span, scope, variable: false, out _);
        }

        if (function is FunctionT { Builtin: null } && dot < 0)
        {
            Used(scope, name, pipe.Function.Span);
        }

        if (function is not FunctionT && _interpreter.Root.TryGet(name, out var builtin) && builtin is FunctionValue builtinFunction)
        {
            function = new FunctionT(builtinFunction, null); // an argument named top does not hide the verb
        }

        if (function is FunctionT { Builtin: VerbFunction verb })
        {
            if (input is TableT table)
            {
                Insight?.Verbs.Add((pipe.Function.Span.Start, pipe.Span.Start + pipe.Span.Length, table));
                return Verb(verb.VerbName, table, pipe.Arguments, scope);
            }

            if (input is UnknownT && verb.Fallback is null)
            {
                Verb(verb.VerbName, null, pipe.Arguments, scope);
                return UnknownT.Instance;
            }

            if (verb.Fallback is not null && input is not UnknownT)
            {
                function = new FunctionT(verb.Fallback, null);
            }
            else
            {
                return UnknownT.Instance;
            }
        }

        return Invoke(function, name, input, pipe.Arguments, scope);
    }

    private CType Invoke(CType function, string name, CType? input, IReadOnlyList<Argument> arguments, CheckScope scope)
    {
        switch (function)
        {
            case FunctionT { Builtin: SyntaxFunction { FunctionName: "to" } }:
                return To(input, arguments, scope);
            case FunctionT { Builtin: SyntaxFunction }:
                return UnknownT.Instance; // chart and the marks read their arguments as columns
            case FunctionT { Builtin: VerbFunction }:
                return UnknownT.Instance; // the run explains how to use a verb
            case FunctionT { Declaration: { } declaration }:
                Arguments(arguments, scope, declaration, input);
                return UnknownT.Instance;
            case FunctionT { Builtin: BuiltinFunction builtin }:
            {
                var types = Arguments(arguments, scope, null);
                if (input is not null)
                {
                    types.Insert(0, input);
                }

                return Builtin(builtin.FunctionName, types, arguments);
            }

            default:
                Arguments(arguments, scope, null);
                return UnknownT.Instance;
        }
    }

    /// <summary>Checks call arguments; returns the types of the positional ones.</summary>
    private List<CType> Arguments(IReadOnlyList<Argument> arguments, CheckScope scope, FunctionStatement? user, CType? input = null)
    {
        var positional = new List<CType>();
        int position = input is null ? 0 : 1;
        var table = input;
        foreach (var argument in arguments)
        {
            Parameter? parameter = user is null ? null
                : argument.Name is null ? user.Parameters.ElementAtOrDefault(position)
                : user.Parameters.FirstOrDefault(p => p.Name == argument.Name);
            if (argument.Name is null)
            {
                position++;
            }

            if (parameter?.Type is { Name: "column" } && argument.Value is NameExpr or VariableExpr)
            {
                // a column parameter takes the column's name as written, checked against the table passed first
                if (table is TableT known && argument.Value is NameExpr name && ColumnOf(name, known, scope) is null &&
                    !(scope.TryGet(name.Name, out var bound) && bound is ColumnRefT))
                {
                    throw UnknownColumn(known, name.Name, name.Span);
                }

                continue;
            }

            var type = argument.Name == "skip" && argument.Value is BoolExpr ? SimpleT.Bool : Expression(argument.Value, scope);
            if (argument.Name is null)
            {
                positional.Add(type);
                table ??= type;
            }
        }

        return positional;
    }

    /// <summary>The result of a built-in function; unknown for the ones the checker does not follow.</summary>
    private CType Builtin(string name, List<CType> arguments, IReadOnlyList<Argument> written)
    {
        var first = arguments.Count > 0 ? arguments[0] : UnknownT.Instance;
        var item = first is ListT list ? list.Item : first;
        switch (name)
        {
            case "round" or "floor" or "ceil" or "abs" or "clamp":
                return first is NumberT ? first : UnknownT.Instance;
            case "sum" or "mean" or "median" or "min" or "max" or "quantile" or "first" or "last" or "running_sum" or "lag" or "lead":
                return item is NumberT ? item : UnknownT.Instance;
            case "count" or "len" or "rank" or "dense_rank" or "row_number":
                return NumberT.Plain;
            case "float" or "sqrt" or "log" or "exp" or "sin" or "cos" or "tan":
                return NumberT.Float;
            case "text" or "lower" or "upper" or "trim" or "replace" or "type_of" or "project_dir" or "solution_dir":
                return SimpleT.Text;
            case "today":
                return SimpleT.Date;
            case "now":
                return SimpleT.DateTime;
            case "confirm":
                return SimpleT.Bool;
            case "ask":
            {
                var type = written.FirstOrDefault(a => a.Name == "type")?.Value ?? (written.Count > 1 && written[1].IsPositional ? written[1].Value : null);
                return type is TypeLiteralExpr literal ? CType.Of(Resolve(literal.Type), out _) : UnknownT.Instance;
            }

            default:
                return UnknownT.Instance;
        }
    }

    /// <summary><c>x | to kg</c> or <c>to(x, kg)</c>: the unit is checked, the result is in it.</summary>
    private CType To(CType? input, IReadOnlyList<Argument> arguments, CheckScope scope)
    {
        var positional = arguments.Where(a => a.IsPositional).ToList();
        int unitAt = input is null ? 1 : 0;
        if (positional.Count != unitAt + 1)
        {
            return UnknownT.Instance;
        }

        input ??= Expression(positional[0].Value, scope);
        foreach (var named in arguments.Where(a => a.Name == "using"))
        {
            Expression(named.Value, scope);
        }

        var target = UnitArithmetic.TargetUnit(_units, positional[unitAt].Value);
        return input switch
        {
            ListT => new ListT(new NumberT(target)),
            NumberT or MixedT or UnknownT => new NumberT(target),
            _ => UnknownT.Instance,
        };
    }

    // ----- Tables -----

    private static CType Ignore(CType _) => UnknownT.Instance;

    private CType Read(ReadExpr read, CheckScope scope)
    {
        // read sql db "…": db may name a database in sinew.toml rather than a variable
        bool databaseName = read.Format == "sql" && read.Source is NameExpr name && !scope.TryGet(name.Name, out _);
        if (read.Source is not null && !databaseName)
        {
            Expression(read.Source, scope);
        }

        foreach (var clause in new[] { read.Query, read.Sheet, read.Range, read.Cache })
        {
            if (clause is not null)
            {
                Expression(clause, scope);
            }
        }

        if (read.Options is not null)
        {
            Expression(read.Options, scope);
        }

        var columnTypes = read.Types;
        if (read.Schema is not null)
        {
            var schema = Expression(read.Schema, scope);
            if (schema is SchemaT named)
            {
                columnTypes = Interpreter.SchemaTypes(read, named.Schema);
            }
            else if (schema is not UnknownT)
            {
                throw SinewException.Runtime(
                    $"'{read.Schema.Span.Text}' is a {schema.Name}, not a schema",
                    read.Schema.Span,
                    "declare one with: type Sale = { amount: dec(2), date: date }");
            }
        }

        var declared = new List<(string Name, CType Type, bool Nullable)>();
        foreach (var column in columnTypes)
        {
            var type = CType.Of(Resolve(column.Type), out bool nullable);
            declared.Add((column.Name, type, nullable));
        }

        if (read.Format != "csv" || read.Source is not StringExpr { Segments: [TextSegment path] })
        {
            return UnknownT.Instance;
        }

        string full = Path.GetFullPath(Path.Combine(_interpreter.Tables.BaseDirectory, path.Text));
        if (!File.Exists(full) || HeaderOptions(read) is not { } options || CsvSource.ReadHeader(full, options) is not { } names)
        {
            return UnknownT.Instance;
        }

        var columns = names.Select(n =>
        {
            var found = declared.FirstOrDefault(d => d.Name == n);
            return found.Name is null ? new ColumnT(n, UnknownT.Instance) : new ColumnT(n, found.Type, found.Nullable);
        });
        return new TableT([.. columns], []);
    }

    /// <summary>The CSV options, when they are written as plain values; null when only the run can tell.</summary>
    private CsvOptions? HeaderOptions(ReadExpr read)
    {
        if (read.Options is null)
        {
            return Interpreter.CsvOptionsFrom(null, read.Span);
        }

        if (read.Options is not RecordExpr record || !record.Fields.All(f => f.Value is StringExpr { Segments: [] or [TextSegment] } or BoolExpr or NumberExpr))
        {
            return null;
        }

        try
        {
            return Interpreter.CsvOptionsFrom(_interpreter.Evaluate(read.Options, new Environment()), read.Options.Span);
        }
        catch (SinewException)
        {
            return null; // the run reports a bad option where it reads the file
        }
    }

    /// <summary>
    /// A table verb. With <paramref name="table"/> null (columns unknown) the arguments are still checked,
    /// but any name may be a column. Returns the result table, or unknown when the checker cannot follow it.
    /// </summary>
    private CType Verb(string verb, TableT? table, IReadOnlyList<Argument> arguments, CheckScope scope)
    {
        if (verb is "join" or "pivot" or "unpivot")
        {
            return UnknownT.Instance; // their arguments mix the columns of two tables, or name new ones
        }

        if (table is { IsGrouped: true } && verb is "where" or "select" or "derive" or "fill" or "group by")
        {
            return UnknownT.Instance; // the run explains that the table is grouped
        }

        var saved = _verb;
        try
        {
            switch (verb)
            {
                case "where" or "sort" or "top" or "head" or "tail":
                    In(table);
                    foreach (var argument in arguments)
                    {
                        Expression(argument.Value, scope);
                    }

                    return (CType?)table ?? UnknownT.Instance;

                case "union":
                    _verb = null;
                    foreach (var argument in arguments)
                    {
                        Expression(argument.Value, scope);
                    }

                    return (CType?)table ?? UnknownT.Instance;

                case "derive" or "window" or "fill":
                {
                    var current = table;
                    foreach (var argument in arguments)
                    {
                        In(current);
                        var type = Expression(argument.Value, scope);
                        if (verb == "fill")
                        {
                            continue;
                        }

                        string? name = argument.Kind == ArgumentKind.Assign ? argument.Name : NameOf(argument.Value, current, scope);
                        if (name is null || current is null)
                        {
                            current = null;
                            continue;
                        }

                        current = current.With(name, Typed(type, argument));
                    }

                    return (CType?)current ?? UnknownT.Instance;
                }

                case "select" or "summarize":
                {
                    In(table);
                    var keys = verb == "summarize" && table is { IsGrouped: true } ? table.GroupKeys : [];
                    var outputs = ImmutableArray.CreateBuilder<ColumnT>();
                    if (table is not null)
                    {
                        outputs.AddRange(keys.Select(k => table.Column(k) ?? new ColumnT(k, UnknownT.Instance)));
                    }

                    bool known = table is not null;
                    foreach (var argument in arguments)
                    {
                        var type = Expression(argument.Value, scope);
                        string? name = argument.Kind == ArgumentKind.Assign ? argument.Name : NameOf(argument.Value, table, scope);
                        if (name is null)
                        {
                            known = false;
                            continue;
                        }

                        outputs.Add(new ColumnT(name, Typed(type, argument)));
                    }

                    return known ? new TableT(outputs.ToImmutable(), []) : UnknownT.Instance;
                }

                case "group by":
                {
                    var current = table;
                    var keys = ImmutableArray.CreateBuilder<string>();
                    foreach (var argument in arguments)
                    {
                        In(current);
                        var type = Expression(argument.Value, scope);
                        string? name = argument.Kind == ArgumentKind.Assign ? argument.Name : NameOf(argument.Value, current, scope);
                        if (name is null || current is null)
                        {
                            current = null;
                            continue;
                        }

                        if (!current.Has(name) || argument.Kind == ArgumentKind.Assign || ColumnOf(argument.Value, current, scope) is null)
                        {
                            current = current.With(name, Typed(type, argument));
                        }

                        keys.Add(name);
                    }

                    return current is null ? UnknownT.Instance : current with { GroupKeys = keys.ToImmutable() };
                }

                case "count":
                {
                    var by = arguments.Where(a => a.Kind == ArgumentKind.Named && a.Name == "by")
                        .Select(a => a with { Name = null, Kind = ArgumentKind.Positional }).ToList();
                    if (by.Count == 0)
                    {
                        return table is { IsGrouped: true }
                            ? new TableT([.. table.GroupKeys.Select(k => table.Column(k) ?? new ColumnT(k, UnknownT.Instance)), new ColumnT("n", NumberT.Plain)], [])
                            : NumberT.Plain;
                    }

                    if (Verb("group by", table, by, scope) is not TableT grouped)
                    {
                        return UnknownT.Instance;
                    }

                    return new TableT([.. grouped.GroupKeys.Select(k => grouped.Column(k) ?? new ColumnT(k, UnknownT.Instance)), new ColumnT("n", NumberT.Plain)], []);
                }

                case "complete":
                    In(table);
                    foreach (var argument in arguments.Where(a => a.IsPositional))
                    {
                        Expression(argument.Value, scope);
                    }

                    return table is null ? UnknownT.Instance : table with { GroupKeys = [] };

                case "write sql":
                    In(table);
                    foreach (var argument in arguments.Where(a => a.Name == "by"))
                    {
                        Expression(argument.Value, scope);
                    }

                    return SimpleT.Missing;

                case "compare":
                    _verb = null;
                    foreach (var argument in arguments.Where(a => a.IsPositional))
                    {
                        Expression(argument.Value, scope);
                    }

                    In(table);
                    foreach (var argument in arguments.Where(a => a.Name == "by"))
                    {
                        Expression(argument.Value, scope);
                    }

                    return UnknownT.Instance;

                case "distinct":
                    In(table);
                    foreach (var argument in arguments)
                    {
                        Expression(argument.Value, scope);
                    }

                    return arguments.Count == 0 && table is not null ? table : UnknownT.Instance;

                default:
                    return UnknownT.Instance;
            }
        }
        finally
        {
            _verb = saved;
        }

        void In(TableT? t) => _verb = new VerbScope(t, scope);
    }

    private CType Typed(CType type, Argument argument)
    {
        if (type is MixedT mixed && argument.Name is { } column)
        {
            throw Operators.MixedColumn(column, mixed.First, argument.Span);
        }

        if (argument.Type is null)
        {
            return type;
        }

        return Declared(type, Resolve(argument.Type), argument.Value.Span, $"'{argument.Name}'");
    }

    private static string? ColumnOf(Expr expr, TableT? table, CheckScope scope) => expr switch
    {
        NameExpr name when table?.Has(name.Name) == true => name.Name,
        NameExpr name when scope.TryGet(name.Name, out var v) && v is ColumnRefT { Column: { } c } => c,
        VariableExpr variable when scope.TryGet(variable.Name, out var v) && v is ColumnRefT { Column: { } c } => c,
        _ => null,
    };

    /// <summary>The name a new column gets when none is written, as the run gives it.</summary>
    private static string? NameOf(Expr expr, TableT? table, CheckScope scope) => expr switch
    {
        OrderExpr order => NameOf(order.Value, table, scope),
        NameExpr or VariableExpr when ColumnOf(expr, table, scope) is { } column => column,
        NameExpr name when scope.TryGet(name.Name, out var v) && v is ColumnRefT => null,
        VariableExpr variable when scope.TryGet(variable.Name, out var v) && v is ColumnRefT => null,
        NameExpr name => name.Name,
        CallExpr { Callee: NameExpr callee } => callee.Name,
        PipeExpr pipe => pipe.Function.Name,
        MemberExpr member => member.Name,
        _ => null,
    };
}
