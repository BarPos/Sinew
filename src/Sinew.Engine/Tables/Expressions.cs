using System.Collections.Immutable;
using System.Text;
using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>
/// An expression inside a table verb with its names resolved against the input schema: each bare
/// name is a column or a captured variable. Binding happens before any data is read, so an unknown
/// column fails at once and lists the columns that exist.
/// </summary>
public abstract record BExpr(TextSpan Span);

public sealed record BColumn(TextSpan Span, string Name) : BExpr(Span);

public sealed record BConst(TextSpan Span, Value Value) : BExpr(Span);

public sealed record BUnary(TextSpan Span, UnaryExpr Syntax, BExpr Operand) : BExpr(Span);

public sealed record BBinary(TextSpan Span, BinaryExpr Syntax, BExpr Left, BExpr Right) : BExpr(Span);

public sealed record BIsMissing(TextSpan Span, BExpr Value, bool Negated) : BExpr(Span);

public sealed record BArg(string? Name, BExpr Value, TextSpan Span);

public sealed record BCall(TextSpan Span, FunctionValue Function, IReadOnlyList<BArg> Arguments) : BExpr(Span);

/// <summary>
/// An aggregate (sum, count, …) or a window function (rank, lag, …) over the current group.
/// <see cref="SkipMissing"/> is set by <c>skip na</c>.
/// </summary>
public sealed record BAggregate(TextSpan Span, string Function, BExpr? Argument, IReadOnlyList<BExpr> Extra, bool Descending, bool IsWindow, bool SkipMissing = false)
    : BExpr(Span)
{
    /// <summary>The second column of corr(x, y) and linfit(x, y).</summary>
    public BExpr? Second { get; init; }
}

/// <summary><c>date within last 31 days</c>, with the days worked out when the verb is built.</summary>
public sealed record BWithin(TextSpan Span, BExpr Value, DateOnly From, DateOnly To) : BExpr(Span);

public sealed record BString(TextSpan Span, IReadOnlyList<object> Parts) : BExpr(Span);

public sealed record BList(TextSpan Span, IReadOnlyList<BExpr> Items) : BExpr(Span);

public sealed record BRecord(TextSpan Span, IReadOnlyList<KeyValuePair<string, BExpr>> Fields) : BExpr(Span);

public sealed record BIf(TextSpan Span, BExpr Condition, BExpr Then, BExpr? Else, string Keyword = "if") : BExpr(Span);

public sealed record BMember(TextSpan Span, MemberExpr Syntax, BExpr Target) : BExpr(Span);

public sealed record BIndex(TextSpan Span, IndexExpr Syntax, BExpr Target, BExpr Index) : BExpr(Span);

public enum BindMode
{
    /// <summary>where, derive, select, sort, top, window: one value per row; aggregates cover the group.</summary>
    Row,

    /// <summary>summarize: one value per group; columns must be group keys or inside an aggregate.</summary>
    Summarize,
}

/// <summary>Resolves the names in a verb's arguments against a schema and the surrounding scope.</summary>
public sealed class Binder
{
    private readonly Interpreter _interpreter;
    private readonly Environment _env;
    private readonly BindMode _mode;
    private readonly IReadOnlyCollection<string> _groupKeys;
    private bool _inAggregate;

    public Binder(Interpreter interpreter, Environment env, Schema schema, BindMode mode = BindMode.Row, IReadOnlyCollection<string>? groupKeys = null)
    {
        _interpreter = interpreter;
        _env = env;
        Schema = schema;
        _mode = mode;
        _groupKeys = groupKeys ?? [];
    }

    public Schema Schema { get; }

    public BExpr Bind(Expr expr)
    {
        var bound = BindNode(expr);
        return bound is not BConst && IsConstant(bound) ? new BConst(bound.Span, Evaluator.EvaluateConstant(_interpreter, bound)) : bound;
    }

    /// <summary>The column a bare name refers to, or null when it is not a column (directly or through a column parameter).</summary>
    public string? ColumnOf(Expr expr) => expr switch
    {
        NameExpr name when Schema.Has(name.Name) => name.Name,
        NameExpr name when _env.TryGet(name.Name, out var v) && v is ColumnRefValue c => c.Column,
        VariableExpr variable when _env.TryGet(variable.Name, out var v) && v is ColumnRefValue c => c.Column,
        _ => null,
    };

    /// <summary>The name a new column gets when none is written: the column, or the function called.</summary>
    public string? NameOf(Expr expr) => expr switch
    {
        OrderExpr order => NameOf(order.Value),
        NameExpr or VariableExpr when ColumnOf(expr) is { } column => column,
        NameExpr name => name.Name,
        CallExpr { Callee: NameExpr callee } => callee.Name,
        PipeExpr pipe => pipe.Function.Name,
        MemberExpr member => member.Name,
        _ => null,
    };

    /// <summary>Checks that a name is a column of the schema, with a "did you mean" hint when it is not.</summary>
    public string RequireColumn(Expr expr, string what = "a column name")
    {
        if (ColumnOf(expr) is { } column)
        {
            if (!Schema.Has(column))
            {
                throw UnknownColumn(column, expr.Span);
            }

            return column;
        }

        if (expr is NameExpr name)
        {
            throw UnknownColumn(name.Name, expr.Span);
        }

        throw SinewException.Runtime($"expected {what} here", expr.Span);
    }

    public SinewException UnknownColumn(string name, TextSpan span)
    {
        string? hint = Suggestions.DidYouMean(name, Schema.Names);
        string columns = "columns: " + Schema.Describe();
        return new SinewException(ErrorKind.Type, $"unknown column '{name}'", span, hint is null ? columns : $"{hint} ({columns})");
    }

    private BExpr BindNode(Expr expr)
    {
        switch (expr)
        {
            case NumberExpr or BoolExpr or DateExpr or DateTimeExpr or TypeLiteralExpr or ReadExpr:
                return new BConst(expr.Span, _interpreter.Evaluate(expr, _env));
            case NameExpr name:
                return BindName(name.Name, name.Span, columnFirst: true);
            case VariableExpr variable:
                return BindName(variable.Name, variable.Span, columnFirst: false);
            case StringExpr text:
                return new BString(text.Span, [.. text.Segments.Select(s => s switch
                {
                    TextSegment t => (object)t.Text,
                    ExprSegment e => Bind(e.Expr),
                    _ => throw new InvalidOperationException(),
                })]);
            case ListExpr list:
                return new BList(list.Span, [.. list.Items.Select(Bind)]);
            case RecordExpr record:
                return new BRecord(record.Span, [.. record.Fields.Select(f => new KeyValuePair<string, BExpr>(f.Name, Bind(f.Value)))]);
            case UnaryExpr unary:
                return new BUnary(unary.Span, unary, Bind(unary.Operand));
            case BinaryExpr binary:
                return new BBinary(binary.Span, binary, Bind(binary.Left), Bind(binary.Right));
            case IsMissingExpr missing:
                return new BIsMissing(missing.Span, Bind(missing.Value), missing.Negated);
            case WithinExpr within:
            {
                var (from, to) = Checks.Range(_interpreter, _interpreter.Evaluate(within.Amount, _env), within);
                return new BWithin(within.Span, Bind(within.Value), from, to);
            }

            case MemberExpr member:
                return new BMember(member.Span, member, Bind(member.Target));
            case IndexExpr index:
                return new BIndex(index.Span, index, Bind(index.Target), Bind(index.Index));
            case IfExpr ifExpr:
                return new BIf(ifExpr.Span, Bind(ifExpr.Condition), Bind(ifExpr.Then), ifExpr.Else is null ? null : Bind(ifExpr.Else), ifExpr.Keyword);
            case LambdaExpr lambda:
                // a lambda inside a verb sees variables, not columns: map(tags, t => upper(t))
                return new BConst(lambda.Span, _interpreter.Evaluate(lambda, _env));
            case BlockExpr block when block.Statements is [ExpressionStatement only]:
                return Bind(only.Expr);
            case CallExpr call:
                return BindCall(call.Callee, call.Arguments, call.Span, input: null);
            case PipeExpr pipe:
                return BindCall(pipe.Function, pipe.Arguments, pipe.Span, input: pipe.Input);
            case OrderExpr order:
                throw SinewException.Syntax("desc and asc only work in sort, top and rank", order.Span);
            default:
                throw SinewException.Runtime("this kind of expression cannot be used inside a table verb", expr.Span,
                    "compute it outside the pipeline and use it with $name");
        }
    }

    private BExpr BindName(string name, TextSpan span, bool columnFirst)
    {
        if (columnFirst && Schema.Has(name))
        {
            return Column(name, span);
        }

        if (_env.TryGet(name, out var value))
        {
            if (value is ColumnRefValue reference)
            {
                if (!Schema.Has(reference.Column))
                {
                    throw UnknownColumn(reference.Column, span);
                }

                return Column(reference.Column, span);
            }

            return new BConst(span, value);
        }

        if (!columnFirst)
        {
            throw SinewException.Runtime($"unknown variable '${name}'", span, Suggestions.DidYouMean(name, _env.AllNames()));
        }

        string? hint = Suggestions.DidYouMean(name, Schema.Names) ?? Suggestions.DidYouMean(name, _env.LocalNames.Concat(_interpreter.Globals.LocalNames));
        string columns = "columns: " + Schema.Describe();
        return Schema.Count == 0
            ? throw SinewException.Runtime($"unknown name '{name}'", span, hint)
            : throw new SinewException(ErrorKind.Type, $"unknown column '{name}'", span, hint is null ? columns : $"{hint} ({columns})");
    }

    private BColumn Column(string name, TextSpan span)
    {
        if (_mode == BindMode.Summarize && !_inAggregate && !_groupKeys.Contains(name))
        {
            throw SinewException.Runtime(
                $"'{name}' has many values in each group",
                span,
                $"inside summarize use an aggregate such as sum({name}), or group by {name}");
        }

        return new BColumn(span, name);
    }

    private BExpr BindCall(Expr callee, IReadOnlyList<Argument> arguments, TextSpan span, Expr? input)
    {
        if (callee is not NameExpr { Name: var name } calleeName)
        {
            throw SinewException.Runtime("inside a table verb, call functions by name", callee.Span);
        }

        if (Schema.Has(name) && !_env.TryGet(name, out _))
        {
            throw SinewException.Runtime($"'{name}' is a column, not a function", callee.Span);
        }

        if (!_env.TryGet(name, out var value))
        {
            throw SinewException.Runtime($"unknown function '{name}'", callee.Span, Suggestions.DidYouMean(name, _env.AllNames()));
        }

        if (_interpreter.Root.TryGet(name, out var builtinValue) && builtinValue is FunctionValue &&
            (value is not FunctionValue || IsAggregateName(name)))
        {
            // Inside a verb, sum() and count() are always the aggregates, and a binding such as
            // count = 3 never hides a built-in function.
            value = builtinValue;
        }

        if (value is VerbFunction { Fallback: { } scalar })
        {
            value = scalar; // fill is a verb on tables and a function on values
        }

        if (value is VerbFunction)
        {
            throw SinewException.Runtime($"'{name}' is a table verb; use it after | in a pipeline, not inside another verb", callee.Span);
        }

        if (value is not FunctionValue function)
        {
            throw SinewException.Runtime($"'{name}' is a {value.TypeName}, not a function", callee.Span);
        }

        if (value is Charts.SyntaxFunction { Name: "to" })
        {
            // amount | to zl using rates: the unit and rates are fixed, the amount changes per row
            var convert = UnitArithmetic.BindTo(_interpreter, _env, arguments, input is not null, span);
            var valueExpr = input ?? arguments.FirstOrDefault(a => a.IsPositional)?.Value
                ?? throw SinewException.Runtime("to needs a value and a unit", span, $"usage: {UnitArithmetic.ToUsage}");
            return new BCall(span, convert, [new BArg(null, Bind(valueExpr), valueExpr.Span)]);
        }

        bool isBuiltin = _interpreter.Root.TryGet(name, out var root) &&
            (ReferenceEquals(root, value) || root is VerbFunction { Fallback: var rootScalar } && ReferenceEquals(rootScalar, value));
        if (isBuiltin && (Aggregates.Names.Contains(name) || Aggregates.WindowNames.Contains(name) ||
                          Stats.PairNames.Contains(name) || Stats.RowNames.Contains(name)))
        {
            return BindAggregate(name, calleeName.Span, arguments, span, input);
        }

        var bound = new List<BArg>();
        if (input is not null)
        {
            bound.Add(new BArg(null, Bind(input), input.Span));
        }

        foreach (var argument in arguments)
        {
            if (argument.Kind == ArgumentKind.Assign)
            {
                throw SinewException.Runtime($"'{argument.Name} = …' names a new column; only table verbs take that", argument.Span);
            }

            bound.Add(new BArg(argument.Name, Bind(argument.Value), argument.Span));
        }

        return new BCall(span, function, bound);
    }

    /// <summary>Names that inside a table verb always mean the built-in aggregate or window function.</summary>
    public static bool IsAggregateName(string name)
        => Aggregates.Names.Contains(name) || Aggregates.WindowNames.Contains(name) || Stats.PairNames.Contains(name) || Stats.RowNames.Contains(name);

    private BAggregate BindAggregate(string name, TextSpan nameSpan, IReadOnlyList<Argument> arguments, TextSpan span, Expr? input)
    {
        bool isWindow = Aggregates.WindowNames.Contains(name) || Stats.RowNames.Contains(name);
        bool isPair = Stats.PairNames.Contains(name);
        if (_inAggregate)
        {
            throw SinewException.Runtime($"{name}() cannot be used inside another aggregate", nameSpan);
        }

        if (isWindow && _mode == BindMode.Summarize)
        {
            throw SinewException.Runtime($"{name}() gives a value per row, so it belongs in window, not summarize", nameSpan);
        }

        var all = new List<Argument>();
        if (input is not null)
        {
            all.Add(new Argument(input.Span, null, input));
        }

        all.AddRange(arguments);
        bool skipMissing = all.RemoveAll(a => a.Kind == ArgumentKind.Named && a.Name == "skip") > 0;
        Argument? width = null;
        if (name == "bins")
        {
            // bins(amount, width: 100 zl): bins of a fixed size
            width = all.FirstOrDefault(a => a.Kind == ArgumentKind.Named && a.Name == "width");
            all.RemoveAll(a => a.Kind == ArgumentKind.Named && a.Name is "width");
        }

        if (skipMissing && isWindow)
        {
            throw SinewException.Runtime($"{name}() does not take skip na", nameSpan);
        }

        if (all.Any(a => a.Kind != ArgumentKind.Positional))
        {
            throw SinewException.Runtime($"{name}() takes plain arguments", all.First(a => a.Kind != ArgumentKind.Positional).Span);
        }

        bool takesNoColumn = name is "row_number" || (name == "count" && all.Count == 0);
        if (name == "row_number" && all.Count > 0)
        {
            throw SinewException.Runtime("row_number() takes no arguments", all[0].Span);
        }

        if (!takesNoColumn && all.Count == 0)
        {
            throw SinewException.Runtime($"{name}() needs a column, as in {name}(amount)", span);
        }

        int maxArguments = name is "quantile" or "lag" or "lead" or "outliers" or "bins" || isPair ? 2 : 1;
        if (isPair && all.Count < 2)
        {
            throw SinewException.Runtime($"{name}() needs two columns, as in {name}(x, y)", span);
        }
        if (all.Count > maxArguments)
        {
            if (name is "min" or "max")
            {
                throw SinewException.Runtime($"{name}() inside a table verb takes one column", all[1].Span,
                    "to compare two values per row write: if a > b do a else b end");
            }

            throw SinewException.Runtime($"{name}() takes {maxArguments} argument{(maxArguments == 1 ? "" : "s")}", all[maxArguments].Span);
        }

        BExpr? argument = null;
        bool descending = false;
        if (!takesNoColumn)
        {
            var first = all[0].Value;
            if (first is OrderExpr order)
            {
                if (name is not ("rank" or "dense_rank"))
                {
                    throw SinewException.Syntax("desc and asc only work in sort, top and rank", order.Span);
                }

                descending = order.Descending;
                first = order.Value;
            }

            _inAggregate = true;
            try
            {
                argument = Bind(first);
            }
            finally
            {
                _inAggregate = false;
            }
        }

        var extra = isPair ? [] : all.Skip(1).Select(a => Bind(a.Value)).ToList();
        if (name == "bins")
        {
            if (extra.Count == 0)
            {
                extra.Add(new BConst(span, MissingValue.Instance));
            }

            extra.Add(width is null ? new BConst(span, MissingValue.Instance) : Bind(width.Value));
        }

        BExpr? second = null;
        if (isPair)
        {
            // corr(x, y): the second column is read per row like the first
            _inAggregate = true;
            try
            {
                second = Bind(all[1].Value);
            }
            finally
            {
                _inAggregate = false;
            }
        }

        foreach (var e in extra)
        {
            if (!IsConstant(e))
            {
                throw SinewException.Runtime($"this argument of {name}() must be the same for every row", e.Span);
            }
        }

        return new BAggregate(span, name, argument, extra, descending, isWindow, skipMissing) { Second = second };
    }

    public static bool IsConstant(BExpr expr) => expr switch
    {
        BConst => true,
        BColumn or BAggregate => false,
        BUnary u => IsConstant(u.Operand),
        BBinary b => IsConstant(b.Left) && IsConstant(b.Right),
        BIsMissing m => IsConstant(m.Value),
        BWithin w => IsConstant(w.Value),
        BCall c => c.Arguments.All(a => IsConstant(a.Value)),
        BString s => s.Parts.All(p => p is string || IsConstant((BExpr)p)),
        BList l => l.Items.All(IsConstant),
        BRecord r => r.Fields.All(f => IsConstant(f.Value)),
        BIf i => IsConstant(i.Condition) && IsConstant(i.Then) && (i.Else is null || IsConstant(i.Else)),
        BMember m => IsConstant(m.Target),
        BIndex x => IsConstant(x.Target) && IsConstant(x.Index),
        _ => false,
    };

    /// <summary>The columns an expression reads, for pushing column selection down to readers.</summary>
    public static void CollectColumns(BExpr expr, ISet<string> into)
    {
        switch (expr)
        {
            case BColumn c:
                into.Add(c.Name);
                break;
            case BUnary u:
                CollectColumns(u.Operand, into);
                break;
            case BBinary b:
                CollectColumns(b.Left, into);
                CollectColumns(b.Right, into);
                break;
            case BIsMissing m:
                CollectColumns(m.Value, into);
                break;
            case BWithin w:
                CollectColumns(w.Value, into);
                break;
            case BCall call:
                foreach (var a in call.Arguments)
                {
                    CollectColumns(a.Value, into);
                }

                break;
            case BAggregate agg:
                if (agg.Argument is not null)
                {
                    CollectColumns(agg.Argument, into);
                }

                if (agg.Second is not null)
                {
                    CollectColumns(agg.Second, into);
                }

                break;
            case BString s:
                foreach (var p in s.Parts.OfType<BExpr>())
                {
                    CollectColumns(p, into);
                }

                break;
            case BList l:
                foreach (var i in l.Items)
                {
                    CollectColumns(i, into);
                }

                break;
            case BRecord r:
                foreach (var f in r.Fields)
                {
                    CollectColumns(f.Value, into);
                }

                break;
            case BIf i:
                CollectColumns(i.Condition, into);
                CollectColumns(i.Then, into);
                if (i.Else is not null)
                {
                    CollectColumns(i.Else, into);
                }

                break;
            case BMember m:
                CollectColumns(m.Target, into);
                break;
            case BIndex x:
                CollectColumns(x.Target, into);
                CollectColumns(x.Index, into);
                break;
        }
    }
}

/// <summary>
/// The rows an expression is evaluated over: a whole table, or one group of it. Aggregates and
/// window functions are computed once per frame and remembered.
/// </summary>
public sealed class Frame
{
    private readonly Dictionary<BExpr, object> _memo = new(ReferenceEqualityComparer.Instance);

    public Frame(TableData data, int[] rows, Frame? whole = null)
    {
        Data = data;
        Rows = rows;
        Whole = whole;
    }

    public static Frame All(TableData data) => new(data, [.. Enumerable.Range(0, data.RowCount)]);

    public TableData Data { get; }

    /// <summary>Row numbers in <see cref="Data"/>, in the frame's order.</summary>
    public int[] Rows { get; }

    /// <summary>In summarize, the whole input, so share() can compare a group with all rows.</summary>
    public Frame? Whole { get; }

    public int Count => Rows.Length;

    internal bool TryRemember(BExpr expr, out object value) => _memo.TryGetValue(expr, out value!);

    internal void Remember(BExpr expr, object value) => _memo[expr] = value;
}

/// <summary>Evaluates bound expressions for one row of a frame at a time.</summary>
public static class Evaluator
{
    /// <summary>Evaluates an expression that reads no columns.</summary>
    public static Value EvaluateConstant(Interpreter interpreter, BExpr expr)
    {
        var empty = TableData.FromColumns([], [], []);
        return Evaluate(interpreter, expr, new Frame(empty, []), -1);
    }

    /// <summary>One value per row of the frame.</summary>
    public static Value[] EvaluateRows(Interpreter interpreter, BExpr expr, Frame frame)
    {
        var result = new Value[frame.Count];
        for (int i = 0; i < result.Length; i++)
        {
            result[i] = Evaluate(interpreter, expr, frame, i);
        }

        return result;
    }

    /// <summary>
    /// The value of <paramref name="expr"/> at position <paramref name="row"/> of the frame. Position -1
    /// means "the group as a whole", used by summarize; columns there read the group's first row.
    /// </summary>
    public static Value Evaluate(Interpreter interpreter, BExpr expr, Frame frame, int row)
    {
        try
        {
            return EvaluateCore(interpreter, expr, frame, row);
        }
        catch (SinewException ex) when (ex.Span is null)
        {
            throw new SinewException(ex.Kind, ex.Message, expr.Span, ex.Hint);
        }
    }

    private static Value EvaluateCore(Interpreter interpreter, BExpr expr, Frame frame, int row)
    {
        switch (expr)
        {
            case BConst c:
                return c.Value;
            case BColumn column:
            {
                int at = row >= 0 ? row : 0;
                return at < frame.Count ? frame.Data.Column(column.Name)[frame.Rows[at]] : MissingValue.Instance;
            }

            case BUnary unary:
            {
                var operand = Evaluate(interpreter, unary.Operand, frame, row);
                return operand is MissingValue ? operand : Interpreter.ApplyUnary(unary.Syntax, operand);
            }

            case BBinary binary when binary.Syntax.Op is BinaryOp.And or BinaryOp.Or:
            {
                bool left = Interpreter.RequireBool(Evaluate(interpreter, binary.Left, frame, row), binary.Left.Span, binary.Syntax.Op);
                if (binary.Syntax.Op == BinaryOp.And ? !left : left)
                {
                    return BoolValue.Of(left);
                }

                return BoolValue.Of(Interpreter.RequireBool(Evaluate(interpreter, binary.Right, frame, row), binary.Right.Span, binary.Syntax.Op));
            }

            case BBinary binary:
                return Operators.Apply(binary.Syntax, Evaluate(interpreter, binary.Left, frame, row), Evaluate(interpreter, binary.Right, frame, row));
            case BIsMissing missing:
                return BoolValue.Of((Evaluate(interpreter, missing.Value, frame, row) is MissingValue) != missing.Negated);
            case BWithin within:
                return Checks.InRange(Evaluate(interpreter, within.Value, frame, row), (within.From, within.To), within.Value.Span);
            case BCall call:
            {
                var arguments = new List<ArgumentValue>(call.Arguments.Count);
                foreach (var argument in call.Arguments)
                {
                    var value = Evaluate(interpreter, argument.Value, frame, row);
                    if (value is MissingValue && call.Function is BuiltinFunction { AcceptsMissing: false })
                    {
                        return MissingValue.Instance;
                    }

                    arguments.Add(new ArgumentValue(argument.Name, value, argument.Span));
                }

                return interpreter.Invoke(call.Function, arguments, call.Span);
            }

            case BAggregate aggregate:
                return EvaluateAggregate(interpreter, aggregate, frame, row);
            case BString text:
            {
                var sb = new StringBuilder();
                foreach (var part in text.Parts)
                {
                    sb.Append(part is string s ? s : ValueText.ToText(Evaluate(interpreter, (BExpr)part, frame, row)));
                }

                return new TextValue(sb.ToString());
            }

            case BList list:
                return new ListValue([.. list.Items.Select(i => Evaluate(interpreter, i, frame, row))]);
            case BRecord record:
                return new RecordValue([.. record.Fields.Select(f => new KeyValuePair<string, Value>(f.Key, Evaluate(interpreter, f.Value, frame, row)))]);
            case BIf ifExpr:
            {
                var condition = Evaluate(interpreter, ifExpr.Condition, frame, row);
                if (condition is not BoolValue and not MissingValue)
                {
                    throw SinewException.Runtime($"'{ifExpr.Keyword}' needs a bool condition, got a {condition.TypeName}", ifExpr.Condition.Span);
                }

                if (condition is BoolValue { Value: true })
                {
                    return Evaluate(interpreter, ifExpr.Then, frame, row);
                }

                return ifExpr.Else is null ? MissingValue.Instance : Evaluate(interpreter, ifExpr.Else, frame, row);
            }

            case BMember member:
            {
                var target = Evaluate(interpreter, member.Target, frame, row);
                return target is MissingValue ? target : Interpreter.GetMember(target, member.Syntax);
            }

            case BIndex index:
            {
                var target = Evaluate(interpreter, index.Target, frame, row);
                return target is MissingValue ? target : Interpreter.GetIndex(target, Evaluate(interpreter, index.Index, frame, row), index.Syntax);
            }

            default:
                throw new InvalidOperationException($"unknown bound expression {expr.GetType().Name}");
        }
    }

    private static Value EvaluateAggregate(Interpreter interpreter, BAggregate aggregate, Frame frame, int row)
    {
        if (!frame.TryRemember(aggregate, out object computed))
        {
            computed = ComputeAggregate(interpreter, aggregate, frame);
            frame.Remember(aggregate, computed);
        }

        if (computed is Value[] perRow)
        {
            return row >= 0 && row < perRow.Length ? perRow[row] : MissingValue.Instance;
        }

        return (Value)computed;
    }

    private static object ComputeAggregate(Interpreter interpreter, BAggregate aggregate, Frame frame)
    {
        Value[]? values = aggregate.Argument is null ? null : EvaluateRows(interpreter, aggregate.Argument, frame);
        Value[]? Present(Value[]? all) => aggregate.SkipMissing && all is not null ? [.. all.Where(v => v is not MissingValue)] : all;

        var extra = aggregate.Extra.Select(e => Evaluate(interpreter, e, frame, -1)).ToList();
        string what = aggregate.Argument is BColumn column ? $"column '{column.Name}'" : $"the values of {aggregate.Function}()";

        if (aggregate.Second is { } secondExpr)
        {
            var second = EvaluateRows(interpreter, secondExpr, frame);
            return aggregate.Function == "corr"
                ? Stats.Corr(values!, second, aggregate.SkipMissing, "the columns")
                : Stats.LinFit(values!, second, aggregate.SkipMissing, "the columns");
        }

        if (aggregate.IsWindow)
        {
            return Aggregates.Window(aggregate.Function, values, extra, aggregate.Descending, frame.Count, what);
        }

        if (aggregate.Function == "share")
        {
            var groupTotal = Aggregates.Compute("sum", Present(values), extra, frame.Count, what);
            if (frame.Whole is { } whole)
            {
                // summarize: this group's share of all rows
                var all = Present(EvaluateRows(interpreter, aggregate.Argument!, whole));
                return Percent(groupTotal, Aggregates.Compute("sum", all, extra, whole.Count, what), aggregate.Span);
            }

            // window and other row verbs: each row's share of its group
            return values!.Select(v => Percent(v, groupTotal, aggregate.Span)).ToArray();
        }

        return Aggregates.Compute(aggregate.Function, Present(values), extra, frame.Count, what);
    }

    private static Value Percent(Value part, Value total, TextSpan span) => (part, total) switch
    {
        (NumberValue p, NumberValue t) when t.Value == 0 => throw SinewException.Runtime("share() of a total of zero", span),
        (NumberValue p, NumberValue t) => new NumberValue(p.Value / (p.Unit == t.Unit || t.Unit is null || p.Unit is null ? t.Value : t.Unit.ConvertTo(t.Value, p.Unit)) * 100),
        (FloatValue p, FloatValue t) => new FloatValue(p.Value / t.Value * 100),
        _ => MissingValue.Instance,
    };
}
