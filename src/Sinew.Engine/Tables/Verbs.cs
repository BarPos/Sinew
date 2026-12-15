using System.Collections.Immutable;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Tables;

/// <summary>
/// A table verb such as where or summarize. Verbs are functions, so they can be shadowed and passed
/// around, but they receive their arguments unevaluated: bare names inside them are columns.
/// </summary>
public sealed record VerbFunction(string VerbName, string Usage, Func<VerbCall, Value> Body, FunctionValue? Fallback = null) : FunctionValue(VerbName)
{
    public override IReadOnlyList<string> ParameterNames => ["table", "..."];
}

/// <summary>Everything a verb needs: its input table, its arguments as written, and the scope it was called in.</summary>
public sealed class VerbCall
{
    public VerbCall(Interpreter interpreter, Environment env, VerbFunction verb, TableValue input, IReadOnlyList<Argument> arguments, TextSpan span, TextSpan nameSpan)
    {
        Interpreter = interpreter;
        Env = env;
        Verb = verb;
        Input = input;
        Arguments = arguments;
        Span = span;
        NameSpan = nameSpan;
    }

    public Interpreter Interpreter { get; }

    public Environment Env { get; }

    public VerbFunction Verb { get; }

    public TableValue Input { get; }

    public IReadOnlyList<Argument> Arguments { get; }

    public TextSpan Span { get; }

    public TextSpan NameSpan { get; }

    public PlanNode Plan => Input.Plan;

    public Binder Binder(BindMode mode = BindMode.Row, Schema? schema = null)
        => new(Interpreter, Env, schema ?? Input.Schema, mode, Input.GroupKeys.IsDefault ? [] : Input.GroupKeys);

    public TableValue Result(PlanNode plan, ImmutableArray<string> groupKeys = default)
    {
        string text = Label();
        if (!groupKeys.IsDefaultOrEmpty)
        {
            // group by makes no step of its own; the verb after it shows it
            return new(plan, Input.Engine, groupKeys) { GroupedBy = text, GroupedFrom = Input.Plan };
        }

        if (!ReferenceEquals(plan, Input.Plan) && plan.Label is null)
        {
            plan.Label = text;
            plan.VerbInput = Input.GroupedFrom ?? Input.Plan;
            plan.GroupLabel = Input.GroupedBy;
        }

        return new(plan, Input.Engine, []);
    }

    /// <summary>The verb as written, on one line: from its name to the end of its arguments.</summary>
    private string Label()
    {
        int start = NameSpan.Start;
        int end = Span.End;
        string text = Span.Source.Text[start..Math.Max(start, end)];
        return string.Join(' ', text.Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    public SinewException Error(string message, TextSpan? span = null, string? hint = null)
        => SinewException.Runtime(message, span ?? Span, hint ?? $"usage: {Verb.Usage}");

    /// <summary>Checks the argument kinds and clause words this verb accepts.</summary>
    public void Allow(bool positional, bool assign, params string[] named)
    {
        foreach (var argument in Arguments)
        {
            bool ok = argument.Kind switch
            {
                ArgumentKind.Positional => positional,
                ArgumentKind.Assign => assign,
                _ => named.Contains(argument.Name),
            };
            if (!ok)
            {
                string what = argument.Kind switch
                {
                    ArgumentKind.Assign => $"'{argument.Name} = …'",
                    ArgumentKind.Named => $"'{argument.Name}'",
                    _ => "a plain value",
                };
                throw Error($"{Verb.VerbName} does not take {what} here", argument.Span);
            }
        }
    }

    public List<Argument> Named(string name) => [.. Arguments.Where(a => a.Kind == ArgumentKind.Named && a.Name == name)];

    public List<Argument> Positional() => [.. Arguments.Where(a => a.Kind == ArgumentKind.Positional)];

    public void RequireUngrouped()
    {
        if (Input.IsGrouped)
        {
            throw SinewException.Runtime(
                $"{Verb.VerbName} cannot follow group by",
                NameSpan,
                "after group by use summarize, window or top");
        }
    }

    /// <summary>The new column's name: the one written with =, or one taken from the expression.</summary>
    public string NameFor(Argument argument, Binder binder)
    {
        if (argument.Kind == ArgumentKind.Assign)
        {
            return argument.Name!;
        }

        return binder.NameOf(argument.Value) ??
            throw Error("give this column a name", argument.Span, $"write: name = {argument.Value.Span.Text}");
    }

    public Value Constant(Expr expr) => Interpreter.Evaluate(expr, Env);
}

/// <summary>The core table verbs and the table helpers of the standard library.</summary>
public static class Verbs
{
    public static void Register(Environment env)
    {
        // A verb can share its name with a scalar function (join for lists); the input decides which runs.
        void Verb(string name, string usage, Func<VerbCall, Value> body)
            => env.Define(name, new VerbFunction(name, usage, body, env.TryGet(name, out var existing) ? existing as FunctionValue : null));

        Verb("where", "where amount > 0", Where);
        Verb("select", "select date, total = amount", Select);
        Verb("derive", "derive net = amount * 0.77", Derive);
        Verb("group by", "group by region, month(date)", GroupBy);
        Verb("summarize", "summarize total = sum(amount), orders = count()", Summarize);
        Verb("sort", "sort month, total desc", Sort);
        Verb("top", "top 10 by total", Top);
        Verb("join", "join regions on region_id, or left join regions on id == region_id expect one", Join);
        Verb("union", "union archive", Union);
        Verb("pivot", "pivot region by month values total", Pivot);
        Verb("unpivot", "unpivot region by month values total", Unpivot);
        Verb("distinct", "distinct customer_id", Distinct);
        Verb("window", "window rank = rank(total desc)", Window);
        Verb("fill", "fill amount = 0 zl, region = \"unknown\"", Fill);
        Verb("complete", "complete month(date) fill total = 0", Complete);
        Verb("rename", "rename total = amount, day = date", Rename);
        Verb("sample", "sample 100, or sample 0.1, seed: 42", Sample);
        Verb("unnest", "unnest address, tags", Unnest);
        Verb("write sql", SqlWriter.Usage, SqlWriter.Run);
        Verb("compare", Compare.Usage, Compare.Run);
        Verb("head", "head 5", ctx => HeadTail(ctx, head: true));
        Verb("tail", "tail 5", ctx => HeadTail(ctx, head: false));

        env.Define("columns", new BuiltinFunction("columns", ["table"], ctx => ctx[0] is TableValue t
            ? new ListValue([.. t.Schema.Names.Select(n => (Value)new TextValue(n))])
            : throw ctx.Error($"columns() needs a table, got a {ctx[0]!.TypeName}", 0)));

        foreach (string name in Aggregates.Names)
        {
            string[] parameters = name switch
            {
                "count" => ["values?"],
                "quantile" => ["values", "p", "skip?"],
                _ => ["values", "skip?"],
            };
            env.Define(name, new BuiltinFunction(name, parameters, ctx => AggregateOutsideVerb(name, ctx)));
        }

        // count is an aggregate on lists and columns, and on a table `t | count by region` counts the rows of each group.
        Verb("count", "count by region, month(date)", Count);

        foreach (string name in Aggregates.WindowNames)
        {
            env.Define(name, new BuiltinFunction(name, ["...values"], ctx => throw ctx.Error(
                $"{name}() gives a value per row, so it only works inside a table verb",
                hint: $"write: t | window r = {name}(…)")));
        }
    }

    private static Value AggregateOutsideVerb(string name, CallContext ctx)
    {
        var input = ctx[0];
        if (input is null)
        {
            throw ctx.Error($"{name}() without a column only works inside summarize or window");
        }

        if (input is TableValue table)
        {
            if (name == "count")
            {
                return new NumberValue(table.Data.RowCount);
            }

            throw ctx.Error($"{name}() needs a column, such as t.amount, not a whole table", 0);
        }

        if (input is not ListValue list)
        {
            throw ctx.Error($"{name}() needs a list or a column such as t.amount, got a {input.TypeName}", 0);
        }

        var extra = name == "quantile" && ctx[1] is { } p ? new List<Value> { p } : [];
        bool skip = name != "count" && ctx.Arguments[^1] is BoolValue { Value: true };
        try
        {
            return Aggregates.ComputeOnList(name, skip ? list with { Items = [.. list.Items.Where(v => v is not MissingValue)] } : list, extra);
        }
        catch (SinewException ex) when (ex.Span is null)
        {
            throw ctx.Error(ex.Message, 0, ex.Hint);
        }
    }

    /// <summary>
    /// <c>t | count by region</c>: the same as <c>t | group by region | summarize n = count()</c>.
    /// Without by it is the number of rows, or the rows of each group after group by.
    /// </summary>
    private static Value Count(VerbCall call)
    {
        call.Allow(positional: false, assign: false, "by");
        var by = call.Named("by");
        var count = new Argument(call.NameSpan, "n", new CallExpr(call.NameSpan, new NameExpr(call.NameSpan, "count"), []), ArgumentKind.Assign);
        if (by.Count == 0)
        {
            return call.Input.IsGrouped
                ? Summarize(new VerbCall(call.Interpreter, call.Env, call.Verb, call.Input, [count], call.Span, call.NameSpan))
                : new NumberValue(call.Input.Data.RowCount);
        }

        call.RequireUngrouped();
        var keys = by.Select(a => a with { Name = null, Kind = ArgumentKind.Positional }).ToList();
        var grouped = (TableValue)GroupBy(new VerbCall(call.Interpreter, call.Env, call.Verb, call.Input, keys, call.Span, call.NameSpan));
        if (grouped.GroupKeys.Contains("n"))
        {
            throw call.Error("count by names its count column n, which is already a group key here", by[0].Span,
                "write: group by … | summarize count = count()");
        }

        return Summarize(new VerbCall(call.Interpreter, call.Env, call.Verb, grouped, [count], call.Span, call.NameSpan));
    }

    private static Value Where(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false);
        var conditions = call.Positional();
        if (conditions.Count == 0)
        {
            throw call.Error("where needs a condition");
        }

        var binder = call.Binder();
        PlanNode plan = call.Plan;
        foreach (var condition in conditions)
        {
            plan = new FilterNode(condition.Span, plan, binder.Bind(condition.Value));
        }

        return call.Result(plan);
    }

    private static Value Select(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: true);
        if (call.Arguments.Count == 0)
        {
            throw call.Error("select needs at least one column");
        }

        var binder = call.Binder();
        var outputs = new List<OutputColumn>();
        foreach (var argument in call.Arguments)
        {
            string name = call.NameFor(argument, binder);
            if (outputs.Any(o => o.Name == name))
            {
                throw call.Error($"'{name}' is selected twice", argument.Span, null);
            }

            outputs.Add(new OutputColumn(name, binder.Bind(argument.Value), ResolveType(call, argument)));
        }

        return call.Result(new ComputeNode(call.Span, call.Plan, outputs));
    }

    private static SinewType? ResolveType(VerbCall call, Argument argument)
        => argument.Type is null ? null : call.Interpreter.ResolveType(argument.Type);

    /// <summary>
    /// <c>t | fill amount = 0 zl</c> fills the missing cells of one column, so it is never missing;
    /// <c>t | fill 0 zl</c> fills every column the value fits (here: every column in zl).
    /// </summary>
    private static Value Fill(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: true);
        if (call.Arguments.Count == 0)
        {
            throw call.Error("fill needs the value for missing cells: fill 0, or fill amount = 0");
        }

        PlanNode plan = call.Plan;
        foreach (var argument in call.Arguments)
        {
            var binder = call.Binder(schema: plan.Schema);
            List<string> columns;
            if (argument.Kind == ArgumentKind.Assign)
            {
                columns = [binder.RequireColumn(new NameExpr(argument.Span with { Length = argument.Name!.Length }, argument.Name!))];
            }
            else
            {
                var value = call.Constant(argument.Value);
                var type = ColumnType.Of(value);
                columns = [.. plan.Schema.Columns.Where(c => c.Type.Kind == type.Kind && (c.Type.Unit is null ? type.Unit is null : c.Type.Unit.SameDimension(type.Unit))).Select(c => c.Name)];
                if (columns.Count == 0)
                {
                    throw call.Error($"no column holds {(type.Unit?.Name ?? value.TypeName)} values like {ValueText.Repr(value)}", argument.Span,
                        "name the column: fill amount = 0");
                }
            }

            foreach (string column in columns)
            {
                var fillWith = new PipeExpr(argument.Span, new NameExpr(argument.Span, column), new NameExpr(argument.Span, "fill"), [new Argument(argument.Value.Span, null, argument.Value)]);
                plan = DeriveOne(call, plan, column, fillWith, argument.Kind == ArgumentKind.Assign ? ResolveType(call, argument) : null, argument.Span);
            }
        }

        return call.Result(plan);
    }

    private static Value Derive(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: false, assign: true);
        if (call.Arguments.Count == 0)
        {
            throw call.Error("derive needs at least one new column");
        }

        PlanNode plan = call.Plan;
        foreach (var argument in call.Arguments)
        {
            plan = DeriveOne(call, plan, argument.Name!, argument.Value, ResolveType(call, argument), argument.Span);
        }

        return call.Result(plan);
    }

    /// <summary>Adds or replaces one column, keeping the others in place.</summary>
    private static ComputeNode DeriveOne(VerbCall call, PlanNode plan, string name, Expr value, SinewType? type, TextSpan span)
    {
        var binder = call.Binder(schema: plan.Schema);
        var bound = binder.Bind(value);
        var outputs = plan.Schema.Columns
            .Select(c => c.Name == name ? new OutputColumn(name, bound, type) : new OutputColumn(c.Name, new BColumn(span, c.Name)))
            .ToList();
        if (!plan.Schema.Has(name))
        {
            outputs.Add(new OutputColumn(name, bound, type));
        }

        return new ComputeNode(span, plan, outputs);
    }

    private static Value GroupBy(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: true);
        if (call.Arguments.Count == 0)
        {
            throw call.Error("group by needs at least one column");
        }

        PlanNode plan = call.Plan;
        var keys = new List<string>();
        foreach (var argument in call.Arguments)
        {
            var binder = call.Binder(schema: plan.Schema);
            string? column = argument.Kind == ArgumentKind.Positional ? binder.ColumnOf(argument.Value) : null;
            if (column is not null)
            {
                binder.RequireColumn(argument.Value);
            }
            else
            {
                // group by month(date): the key becomes a column named month
                column = call.NameFor(argument, binder);
                plan = DeriveOne(call, plan, column, argument.Value, ResolveType(call, argument), argument.Span);
            }

            if (keys.Contains(column))
            {
                throw call.Error($"'{column}' is a group key twice", argument.Span, null);
            }

            keys.Add(column);
        }

        return call.Result(plan, [.. keys]);
    }

    private static Value Summarize(VerbCall call)
    {
        call.Allow(positional: true, assign: true);
        if (call.Arguments.Count == 0)
        {
            throw call.Error("summarize needs at least one aggregate");
        }

        var keys = call.Input.IsGrouped ? call.Input.GroupKeys : [];
        var binder = call.Binder(BindMode.Summarize);
        var outputs = new List<OutputColumn>();
        foreach (var argument in call.Arguments)
        {
            string name = call.NameFor(argument, binder);
            if (keys.Contains(name) || outputs.Any(o => o.Name == name))
            {
                throw call.Error($"the result already has a column named '{name}'", argument.Span, "pick another name with name = …");
            }

            outputs.Add(new OutputColumn(name, binder.Bind(argument.Value), ResolveType(call, argument)));
        }

        return call.Result(new AggregateNode(call.Span, call.Plan, keys, outputs));
    }

    private static Value Window(VerbCall call)
    {
        call.Allow(positional: true, assign: true);
        if (call.Arguments.Count == 0)
        {
            throw call.Error("window needs at least one new column");
        }

        var keys = call.Input.IsGrouped ? call.Input.GroupKeys : [];
        PlanNode plan = call.Plan;
        foreach (var argument in call.Arguments)
        {
            var binder = call.Binder(schema: plan.Schema);
            string name = call.NameFor(argument, binder);
            plan = new WindowNode(argument.Span, plan, keys, new OutputColumn(name, binder.Bind(argument.Value), ResolveType(call, argument)));
        }

        return call.Result(plan);
    }

    private static List<SortKey> SortKeys(VerbCall call, IEnumerable<Argument> arguments, bool defaultDescending)
    {
        var binder = call.Binder();
        var keys = new List<SortKey>();
        foreach (var argument in arguments)
        {
            var (expr, descending) = argument.Value is OrderExpr order ? (order.Value, order.Descending) : (argument.Value, defaultDescending);
            keys.Add(new SortKey(binder.Bind(expr), descending));
        }

        return keys;
    }

    private static Value Sort(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false);
        var arguments = call.Positional();
        if (arguments.Count == 0)
        {
            throw call.Error("sort needs at least one column");
        }

        return call.Result(new SortNode(call.Span, call.Plan, SortKeys(call, arguments, defaultDescending: false)));
    }

    private static int Count(VerbCall call, Argument argument)
    {
        var value = call.Binder().Bind(argument.Value);
        if (value is not BConst { Value: NumberValue { Value: var n } } || n < 0 || n != decimal.Truncate(n) || n > int.MaxValue)
        {
            throw call.Error("the number of rows must be a whole number, 0 or more", argument.Span);
        }

        return (int)n;
    }

    private static Value Top(VerbCall call)
    {
        call.Allow(positional: true, assign: false, "by");
        var positional = call.Positional();
        if (positional.Count != 1)
        {
            throw call.Error("top needs the number of rows", positional.Count > 1 ? positional[1].Span : null);
        }

        int count = Count(call, positional[0]);
        var keys = SortKeys(call, call.Named("by"), defaultDescending: true);
        var groups = call.Input.IsGrouped ? call.Input.GroupKeys : [];
        return call.Result(new TopNode(call.Span, call.Plan, count, keys, groups));
    }

    /// <summary><c>t | rename total = amount</c>: new name = old name; the other columns stay as they are.</summary>
    private static Value Rename(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: false, assign: true);
        if (call.Arguments.Count == 0)
        {
            throw call.Error("rename needs a new name and a column: rename total = amount");
        }

        var binder = call.Binder();
        var renames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var argument in call.Arguments)
        {
            string old = binder.RequireColumn(argument.Value, "the column to rename");
            if (!renames.TryAdd(old, argument.Name!))
            {
                throw call.Error($"'{old}' is renamed twice", argument.Span, null);
            }
        }

        var outputs = call.Input.Schema.Columns
            .Select(c => new OutputColumn(renames.GetValueOrDefault(c.Name, c.Name), new BColumn(call.Span, c.Name)))
            .ToList();
        var clash = outputs.GroupBy(o => o.Name).FirstOrDefault(g => g.Count() > 1);
        if (clash is not null)
        {
            throw call.Error($"the result would have two columns named '{clash.Key}'", null, "rename the other one too, or drop it with select");
        }

        return call.Result(new ComputeNode(call.Span, call.Plan, outputs));
    }

    /// <summary>
    /// <c>t | sample 100</c> keeps 100 rows picked at random, <c>sample 0.1</c> a tenth of them, in their
    /// order. <c>seed: 42</c> picks the same rows every run.
    /// </summary>
    private static Value Sample(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false, "seed");
        var positional = call.Positional();
        if (positional.Count != 1)
        {
            throw call.Error("sample needs how many rows to keep: a count such as 100, or a share such as 0.1",
                positional.Count > 1 ? positional[1].Span : null);
        }

        var amount = call.Constant(positional[0].Value);
        if (amount is not NumberValue { Unit: null, Value: var n } || n <= 0 || (n >= 1 && n != decimal.Truncate(n)) || n > int.MaxValue)
        {
            throw call.Error("sample takes a whole number of rows (1 or more) or a share between 0 and 1", positional[0].Span);
        }

        int? seed = null;
        if (call.Named("seed") is [var seedArgument])
        {
            seed = call.Constant(seedArgument.Value) is NumberValue { Unit: null, Value: var s } && s == decimal.Truncate(s) && Math.Abs(s) <= int.MaxValue
                ? (int)s
                : throw call.Error("seed must be a whole number", seedArgument.Span);
        }

        var plan = new RowMapNode(call.Span, call.Plan, call.Input.Engine, data =>
        {
            int count = n < 1 ? (int)Math.Round(data.RowCount * n, MidpointRounding.AwayFromZero) : (int)Math.Min(n, data.RowCount);
            var random = seed is int value ? new Random(value) : Random.Shared;
            int[] all = [.. Enumerable.Range(0, data.RowCount)];
            for (int i = 0; i < count; i++)
            {
                int j = random.Next(i, all.Length);
                (all[i], all[j]) = (all[j], all[i]);
            }

            int[] rows = [.. all.Take(count).Order()];
            return (data.Take(rows), rows);
        }, schema => schema);
        return call.Result(plan);
    }

    /// <summary>
    /// <c>t | unnest address</c> turns the fields of a record column into columns (address_city, …);
    /// <c>unnest tags</c> gives each item of a list column a row of its own. Without columns it unnests every
    /// record column.
    /// </summary>
    private static Value Unnest(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false);
        var binder = call.Binder();
        var columns = call.Positional().Select(a => (Name: binder.RequireColumn(a.Value), a.Span)).ToList();
        foreach (var (name, span) in columns)
        {
            var kind = call.Input.Schema[name].Type.Kind;
            if (kind is not (ColumnKind.Record or ColumnKind.List or ColumnKind.Unknown))
            {
                throw call.Error($"unnest takes record and list columns, but '{name}' is {call.Input.Schema[name].Type.Name}", span,
                    "records become columns and lists become rows; JSON objects and arrays read as these");
            }
        }

        bool all = columns.Count == 0;
        var names = columns.Select(c => c.Name).ToList();
        var plan = new RowMapNode(call.Span, call.Plan, call.Input.Engine, data =>
        {
            var targets = all
                ? [.. data.Schema.Columns.Where(c => c.Type.Kind == ColumnKind.Record).Select(c => c.Name)]
                : names;
            int[] origins = [.. Enumerable.Range(0, data.RowCount)];
            foreach (string target in targets)
            {
                if (!data.Schema.Has(target))
                {
                    throw SinewException.Runtime($"unknown column '{target}' after unnesting", call.Span);
                }

                (data, var step) = data.Schema[target].Type.Kind == ColumnKind.List
                    ? UnnestList(data, target)
                    : UnnestRecord(data, target);
                origins = [.. step.Select(r => origins[r])];
            }

            return (data, origins);
        }, null);
        return call.Result(plan);
    }

    private static (TableData Data, int[] Origins) UnnestRecord(TableData data, string column)
    {
        var values = data.Column(column);
        if (values.Any(v => v is not (RecordValue or MissingValue)))
        {
            throw SinewException.Runtime($"unnest needs records or lists in '{column}', but it holds {values.First(v => v is not (RecordValue or MissingValue)).TypeName} values", null);
        }

        var fields = new List<string>();
        foreach (var value in values)
        {
            if (value is RecordValue record)
            {
                foreach (var field in record.Fields)
                {
                    if (!fields.Contains(field.Key))
                    {
                        fields.Add(field.Key);
                    }
                }
            }
        }

        var names = new List<string>();
        var columns = new List<Value[]>();
        for (int c = 0; c < data.Schema.Count; c++)
        {
            string name = data.Schema.Columns[c].Name;
            if (name != column)
            {
                names.Add(name);
                columns.Add(data.Column(c));
                continue;
            }

            foreach (string field in fields)
            {
                names.Add(column + "_" + field);
                columns.Add([.. values.Select(v => v is RecordValue r && r.TryGet(field, out var f) ? f : MissingValue.Instance)]);
            }
        }

        return (TableData.FromColumns(names, columns, data.Sources, rowCount: data.RowCount), [.. Enumerable.Range(0, data.RowCount)]);
    }

    private static (TableData Data, int[] Origins) UnnestList(TableData data, string column)
    {
        var values = data.Column(column);
        var origins = new List<int>();
        var items = new List<Value>();
        for (int r = 0; r < values.Length; r++)
        {
            if (values[r] is ListValue { Items.Length: > 0 } list)
            {
                foreach (var item in list.Items)
                {
                    origins.Add(r);
                    items.Add(item);
                }
            }
            else
            {
                // an empty list or a missing value keeps its row, with a missing item
                origins.Add(r);
                items.Add(MissingValue.Instance);
            }
        }

        int[] rows = [.. origins];
        var taken = new List<Value[]>();
        for (int c = 0; c < data.Schema.Count; c++)
        {
            taken.Add(data.Schema.Columns[c].Name == column ? [.. items] : [.. rows.Select(r => data.Column(c)[r])]);
        }

        var types = data.Schema.Columns.Select(c => c.Name == column ? null : (ColumnType?)c.Type).ToList();
        return (TableData.FromColumns([.. data.Schema.Names], taken, data.Sources, types, rows.Length), rows);
    }

    private static Value HeadTail(VerbCall call, bool head)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false);
        var positional = call.Positional();
        if (positional.Count > 1)
        {
            throw call.Error($"{call.Verb.VerbName} takes the number of rows", positional[1].Span);
        }

        int count = positional.Count == 0 ? 10 : Count(call, positional[0]);
        if (head)
        {
            return call.Result(new TopNode(call.Span, call.Plan, count, [], []));
        }

        // tail: the last n rows, kept in their order
        var rowNumber = new BAggregate(call.Span, "row_number", null, [], false, IsWindow: true);
        var total = new BAggregate(call.Span, "count", null, [], false, IsWindow: false);
        var syntax = new BinaryExpr(call.Span, BinaryOp.Greater, new NumberExpr(call.Span, 0), new NumberExpr(call.Span, 0), call.Span);
        var minus = new BinaryExpr(call.Span, BinaryOp.Subtract, new NumberExpr(call.Span, 0), new NumberExpr(call.Span, 0), call.Span);
        var condition = new BBinary(call.Span, syntax, rowNumber, new BBinary(call.Span, minus, total, new BConst(call.Span, new NumberValue(count))));
        return call.Result(new FilterNode(call.Span, call.Plan, condition));
    }

    private static Value Join(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false, "on", "kind", "expect");
        var positional = call.Positional();
        if (positional.Count != 1)
        {
            throw call.Error("join needs the table to join with", positional.Count > 1 ? positional[1].Span : null);
        }

        var rightValue = call.Constant(positional[0].Value);
        if (rightValue is not TableValue right)
        {
            throw call.Error($"join needs a table to join with, got a {rightValue.TypeName}", positional[0].Span);
        }

        if (right.IsGrouped)
        {
            throw call.Error("the table to join with is grouped; summarize it first", positional[0].Span);
        }

        var on = call.Named("on");
        if (on.Count == 0)
        {
            throw call.Error("join needs the key columns: on region_id, or on id == region_id");
        }

        var leftBinder = call.Binder();
        var rightBinder = new Binder(call.Interpreter, call.Env, right.Schema);
        var leftKeys = new List<string>();
        var rightKeys = new List<string>();
        foreach (var key in on)
        {
            if (key.Value is BinaryExpr { Op: BinaryOp.Equal } pair)
            {
                leftKeys.Add(leftBinder.RequireColumn(pair.Left));
                rightKeys.Add(rightBinder.RequireColumn(pair.Right));
            }
            else
            {
                string column = leftBinder.RequireColumn(key.Value);
                if (!right.Schema.Has(column))
                {
                    throw rightBinder.UnknownColumn(column, key.Span);
                }

                leftKeys.Add(column);
                rightKeys.Add(column);
            }
        }

        var kind = call.Named("kind") is [var k] && k.Value is StringExpr { Segments: [TextSegment { Text: var word }] }
            ? word switch
            {
                "left" => JoinKind.Left,
                "anti" => JoinKind.Anti,
                _ => JoinKind.Inner,
            }
            : JoinKind.Inner;
        TextSpan? expectOne = call.Named("expect") is [var e] ? e.Span : null;
        var node = new JoinNode(call.Span, call.Plan, right.Plan, kind, leftKeys, rightKeys, expectOne);
        _ = node.Schema; // report name clashes now, before any data is read
        return call.Result(node);
    }

    private static Value Union(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false);
        var positional = call.Positional();
        if (positional.Count == 0)
        {
            throw call.Error("union needs the table to add");
        }

        var inputs = new List<PlanNode> { call.Plan };
        foreach (var argument in positional)
        {
            var value = call.Constant(argument.Value);
            if (value is not TableValue { IsGrouped: false } table)
            {
                throw call.Error($"union needs tables, got a {value.TypeName}", argument.Span);
            }

            inputs.Add(table.Plan);
        }

        var node = new UnionNode(call.Span, inputs);
        _ = node.Schema;
        return call.Result(node);
    }

    private static (List<string> Ids, Argument By, Argument Values) PivotArguments(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false, "by", "values");
        var by = call.Named("by");
        var values = call.Named("values");
        if (by.Count != 1 || values.Count != 1)
        {
            throw call.Error($"{call.Verb.VerbName} needs one 'by' column and one 'values' column");
        }

        var binder = call.Binder();
        var ids = call.Positional().Select(a => binder.RequireColumn(a.Value)).ToList();
        if (ids.Count == 0)
        {
            throw call.Error($"{call.Verb.VerbName} needs the id columns that identify a row");
        }

        return (ids, by[0], values[0]);
    }

    private static Value Pivot(VerbCall call)
    {
        var (ids, by, values) = PivotArguments(call);
        var binder = call.Binder();
        return call.Result(new PivotNode(call.Span, call.Plan, ids, binder.RequireColumn(by.Value), binder.RequireColumn(values.Value), call.Input.Engine));
    }

    private static Value Unpivot(VerbCall call)
    {
        var (ids, by, values) = PivotArguments(call);
        string NewName(Argument argument) => argument.Value is NameExpr name
            ? name.Name
            : throw call.Error("write a name for the new column here", argument.Span);
        string byName = NewName(by);
        string valuesName = NewName(values);
        if (byName == valuesName || ids.Contains(byName) || ids.Contains(valuesName))
        {
            throw call.Error("the new columns need names that differ from each other and from the ids", by.Span);
        }

        var node = new UnpivotNode(call.Span, call.Plan, ids, byName, valuesName);
        _ = node.Schema;
        return call.Result(node);
    }

    /// <summary>
    /// <c>t | complete month fill total = 0</c>: a row for every missing step between the first and last key
    /// (or <c>from … to …</c>), so gaps show up in charts and lag(). After group by, each group is completed.
    /// </summary>
    private static Value Complete(VerbCall call)
    {
        call.Allow(positional: true, assign: true, "from", "to");
        var keys = call.Positional();
        if (keys.Count != 1)
        {
            throw call.Error(keys.Count == 0 ? "complete needs the column to step through" : "complete steps through one column", keys.Count > 1 ? keys[1].Span : null);
        }

        var binder = call.Binder();
        var key = keys[0].Value;
        PeriodKind? period = null;
        string column;
        if (key is CallExpr { Callee: NameExpr callee, Arguments: [{ IsPositional: true } inner] } &&
            Enum.GetValues<PeriodKind>().Where(k => k.ToString().ToLowerInvariant() == callee.Name).ToList() is [var kind] &&
            binder.ColumnOf(callee) is null)
        {
            period = kind;
            column = binder.RequireColumn(inner.Value);
        }
        else
        {
            column = binder.RequireColumn(key, "a column name, or a period of one such as month(date)");
        }

        var groupKeys = call.Input.IsGrouped ? call.Input.GroupKeys : [];
        if (groupKeys.Contains(column))
        {
            throw call.Error($"'{column}' is a group key; complete the column inside each group instead", keys[0].Span);
        }

        var fills = new List<KeyValuePair<string, Value>>();
        foreach (var argument in call.Arguments.Where(a => a.Kind == ArgumentKind.Assign))
        {
            string name = binder.RequireColumn(new NameExpr(argument.Span with { Length = argument.Name!.Length }, argument.Name!));
            if (name == column || groupKeys.Contains(name))
            {
                throw call.Error($"'{name}' is filled by complete itself", argument.Span);
            }

            fills.Add(new(name, call.Constant(argument.Value)));
        }

        Value? Bound(string word) => call.Named(word) switch
        {
            [] => null,
            [var one] => call.Constant(one.Value),
            [_, var second, ..] => throw call.Error($"'{word}' is given twice", second.Span),
        };

        return call.Result(new CompleteNode(call.Span, call.Plan, column, period, groupKeys, fills, Bound("from"), Bound("to")));
    }

    private static Value Distinct(VerbCall call)
    {
        call.RequireUngrouped();
        call.Allow(positional: true, assign: false);
        var binder = call.Binder();
        var columns = call.Positional().Select(a => binder.RequireColumn(a.Value)).ToList();
        return call.Result(new DistinctNode(call.Span, call.Plan, columns.Count == 0 ? null : columns));
    }
}
