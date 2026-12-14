using System.Collections.Immutable;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Tables;

/// <summary>A new column computed by a verb: <c>name = expr</c>, or <c>name: dec(2) = expr</c> with a declared type.</summary>
public sealed record OutputColumn(string Name, BExpr Expr, SinewType? Type = null);

public sealed record SortKey(BExpr Expr, bool Descending);

public enum JoinKind
{
    Inner,
    Left,
    Anti,
}

/// <summary>
/// One step of a lazy plan. Table verbs build plans; nothing is read or computed until a value is
/// needed (shown, indexed, counted). Each node knows its output schema without running.
/// </summary>
public abstract class PlanNode
{
    private Schema? _schema;

    protected PlanNode(TextSpan span, IReadOnlyList<PlanNode> inputs)
    {
        Span = span;
        Inputs = inputs;
    }

    /// <summary>The verb in the source, so errors found while running point at it.</summary>
    public TextSpan Span { get; }

    public IReadOnlyList<PlanNode> Inputs { get; }

    public Schema Schema => _schema ??= ComputeSchema();

    /// <summary>Set once the node has run, so a table shown twice is computed once.</summary>
    public TableData? Result { get; set; }

    /// <summary>The verb as written (<c>where status == "paid"</c>), for explain. Null for inner steps of a verb.</summary>
    public string? Label { get; set; }

    /// <summary>The node the verb started from, when one verb made several steps.</summary>
    public PlanNode? VerbInput { get; set; }

    /// <summary>For summarize, window and top after group by: the group by as written.</summary>
    public string? GroupLabel { get; set; }

    protected abstract Schema ComputeSchema();

    /// <summary>The same step over new inputs, used by the optimizer.</summary>
    public abstract PlanNode WithInputs(IReadOnlyList<PlanNode> inputs);

    /// <summary>
    /// Which columns each input must provide when this node's output needs <paramref name="required"/>
    /// (null means every column).
    /// </summary>
    public abstract IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required);

    /// <summary>The same step producing only the columns in <paramref name="required"/>, when it can drop the rest.</summary>
    public virtual PlanNode Narrow(HashSet<string>? required) => this;

    protected static HashSet<string> ColumnsOf(IEnumerable<BExpr> exprs, IEnumerable<string>? plus = null)
    {
        var set = new HashSet<string>(plus ?? [], StringComparer.Ordinal);
        foreach (var e in exprs)
        {
            Binder.CollectColumns(e, set);
        }

        return set;
    }
}

public sealed class ScanNode : PlanNode
{
    public ScanNode(TextSpan span, CsvSource source, IReadOnlyList<string>? columns = null, IReadOnlyList<BExpr>? filters = null)
        : base(span, [])
    {
        Source = source;
        Columns = columns;
        Filters = filters ?? [];
    }

    public CsvSource Source { get; }

    /// <summary>The columns to read, or null for all of them. Set by the optimizer.</summary>
    public IReadOnlyList<string>? Columns { get; }

    /// <summary>Row filters applied while reading. Set by the optimizer.</summary>
    public IReadOnlyList<BExpr> Filters { get; }

    protected override Schema ComputeSchema()
        => Columns is null ? Source.Schema : new Schema(Columns.Select(c => Source.Schema[c]));

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => this;

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required) => [];
}

/// <summary>A table that is already in memory, such as one read from stdin.</summary>
public sealed class DataNode : PlanNode
{
    public DataNode(TextSpan span, TableData data)
        : base(span, [])
    {
        Result = data;
    }

    /// <summary>The reader the rows came from, such as stdin, when there is one.</summary>
    public CsvSource? Source { get; init; }

    /// <summary>The files or queries the rows came from (an Excel sheet, a database query, several watched files).</summary>
    public IReadOnlyList<SourceInfo> Origins { get; init; } = [];

    protected override Schema ComputeSchema() => Result!.Schema;

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => this;

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required) => [];
}

public sealed class FilterNode(TextSpan span, PlanNode input, BExpr condition) : PlanNode(span, [input])
{
    public BExpr Condition { get; } = condition;

    protected override Schema ComputeSchema() => Inputs[0].Schema;

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new FilterNode(Span, inputs[0], Condition);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
        => [required is null ? null : ColumnsOf([Condition], required)];
}

/// <summary>select and derive: the output is exactly these columns, each computed from the input row.</summary>
public sealed class ComputeNode(TextSpan span, PlanNode input, IReadOnlyList<OutputColumn> outputs) : PlanNode(span, [input])
{
    public IReadOnlyList<OutputColumn> Outputs { get; } = outputs;

    protected override Schema ComputeSchema()
        => new(Outputs.Select(o => new ColumnInfo(
            o.Name,
            TypeOf(Inputs[0].Schema, o),
            o.Type is null && o.Expr is BColumn c && Inputs[0].Schema.Has(c.Name) && Inputs[0].Schema[c.Name].Nullable)));

    internal static ColumnType TypeOf(Schema input, OutputColumn output)
    {
        if (output.Type is not null && ColumnType.FromSinewType(output.Type) is { } declared)
        {
            return declared;
        }

        return output.Expr is BColumn c && input.Has(c.Name) ? input[c.Name].Type : ColumnType.Unknown;
    }

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new ComputeNode(Span, inputs[0], Outputs);

    public override PlanNode Narrow(HashSet<string>? required)
        => required is null || Outputs.All(o => required.Contains(o.Name))
            ? this
            : new ComputeNode(Span, Inputs[0], [.. Outputs.Where(o => required.Contains(o.Name))]);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
        => [ColumnsOf(Outputs.Where(o => required is null || required.Contains(o.Name)).Select(o => o.Expr))];
}

/// <summary>window: adds one column computed per row, with aggregates and ranks within each group.</summary>
public sealed class WindowNode(TextSpan span, PlanNode input, ImmutableArray<string> groupKeys, OutputColumn output) : PlanNode(span, [input])
{
    public ImmutableArray<string> GroupKeys { get; } = groupKeys;

    public OutputColumn Output { get; } = output;

    protected override Schema ComputeSchema()
    {
        var input = Inputs[0].Schema;
        var info = new ColumnInfo(Output.Name, ComputeNode.TypeOf(input, Output));
        var columns = input.Columns.Select(c => c.Name == Output.Name ? info : c).ToList();
        if (!input.Has(Output.Name))
        {
            columns.Add(info);
        }

        return new Schema(columns);
    }

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new WindowNode(Span, inputs[0], GroupKeys, Output);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
    {
        if (required is null)
        {
            return [null];
        }

        var needed = new HashSet<string>(required, StringComparer.Ordinal);
        needed.Remove(Output.Name);
        return [ColumnsOf([Output.Expr], needed.Concat(GroupKeys))];
    }
}

/// <summary>summarize: one row per group, with the group keys first.</summary>
public sealed class AggregateNode(TextSpan span, PlanNode input, ImmutableArray<string> keys, IReadOnlyList<OutputColumn> outputs) : PlanNode(span, [input])
{
    public ImmutableArray<string> Keys { get; } = keys;

    public IReadOnlyList<OutputColumn> Outputs { get; } = outputs;

    protected override Schema ComputeSchema()
    {
        var input = Inputs[0].Schema;
        return new Schema(Keys.Select(k => input[k] with { Nullable = false })
            .Concat(Outputs.Select(o => new ColumnInfo(o.Name, o.Expr is BAggregate { Function: "count" } ? ColumnType.Number : ComputeNode.TypeOf(input, o)))));
    }

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new AggregateNode(Span, inputs[0], Keys, Outputs);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
        => [ColumnsOf(Outputs.Select(o => o.Expr), Keys)];
}

public sealed class SortNode(TextSpan span, PlanNode input, IReadOnlyList<SortKey> keys) : PlanNode(span, [input])
{
    public IReadOnlyList<SortKey> Keys { get; } = keys;

    protected override Schema ComputeSchema() => Inputs[0].Schema;

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new SortNode(Span, inputs[0], Keys);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
        => [required is null ? null : ColumnsOf(Keys.Select(k => k.Expr), required)];
}

/// <summary>top: the first n rows, ranked by the keys when given, per group when grouped.</summary>
public sealed class TopNode(TextSpan span, PlanNode input, int count, IReadOnlyList<SortKey> keys, ImmutableArray<string> groupKeys)
    : PlanNode(span, [input])
{
    public int Count { get; } = count;

    public IReadOnlyList<SortKey> Keys { get; } = keys;

    public ImmutableArray<string> GroupKeys { get; } = groupKeys;

    protected override Schema ComputeSchema() => Inputs[0].Schema;

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new TopNode(Span, inputs[0], Count, Keys, GroupKeys);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
        => [required is null ? null : ColumnsOf(Keys.Select(k => k.Expr), required.Concat(GroupKeys))];
}

public sealed class JoinNode : PlanNode
{
    public JoinNode(TextSpan span, PlanNode left, PlanNode right, JoinKind kind, IReadOnlyList<string> leftKeys, IReadOnlyList<string> rightKeys, TextSpan? expectOne)
        : base(span, [left, right])
    {
        Kind = kind;
        LeftKeys = leftKeys;
        RightKeys = rightKeys;
        ExpectOne = expectOne;
    }

    public JoinKind Kind { get; }

    public IReadOnlyList<string> LeftKeys { get; }

    public IReadOnlyList<string> RightKeys { get; }

    /// <summary>Where <c>expect one</c> was written, when it was.</summary>
    public TextSpan? ExpectOne { get; }

    /// <summary>The right table's columns that appear in the result: all but its key columns.</summary>
    public IEnumerable<ColumnInfo> RightColumns => Kind == JoinKind.Anti
        ? []
        : Inputs[1].Schema.Columns.Where(c => !RightKeys.Contains(c.Name));

    protected override Schema ComputeSchema()
    {
        var left = Inputs[0].Schema;
        foreach (var column in RightColumns)
        {
            if (left.Has(column.Name))
            {
                throw SinewException.Runtime(
                    $"both tables have a column named '{column.Name}'",
                    Span,
                    "rename one of them first, for example with select");
            }
        }

        return new Schema(left.Columns.Concat(RightColumns.Select(c => Kind == JoinKind.Left ? c with { Nullable = true } : c)));
    }

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new JoinNode(Span, inputs[0], inputs[1], Kind, LeftKeys, RightKeys, ExpectOne);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
    {
        if (required is null)
        {
            return [null, null];
        }

        var left = new HashSet<string>(required.Where(Inputs[0].Schema.Has).Concat(LeftKeys), StringComparer.Ordinal);
        var right = new HashSet<string>(required.Where(Inputs[1].Schema.Has).Concat(RightKeys), StringComparer.Ordinal);
        return [left, right];
    }
}

public sealed class UnionNode(TextSpan span, IReadOnlyList<PlanNode> inputs) : PlanNode(span, inputs)
{
    protected override Schema ComputeSchema()
    {
        var first = Inputs[0].Schema;
        foreach (var other in Inputs.Skip(1))
        {
            var missing = first.Names.Where(n => !other.Schema.Has(n)).ToList();
            var extra = other.Schema.Names.Where(n => !first.Has(n)).ToList();
            if (missing.Count > 0 || extra.Count > 0)
            {
                string detail = string.Join("; ", new[]
                {
                    missing.Count > 0 ? "missing " + string.Join(", ", missing) : null,
                    extra.Count > 0 ? "extra " + string.Join(", ", extra) : null,
                }.Where(s => s is not null));
                throw SinewException.Runtime($"union needs tables with the same columns ({detail})", Span);
            }
        }

        return new Schema(first.Columns.Select(c => c with { Nullable = Inputs.Any(i => i.Schema[c.Name].Nullable) }));
    }

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new UnionNode(Span, inputs);

    // Every input keeps all its columns: an input already read in full (by an earlier pipeline)
    // and one pruned to fewer columns would no longer match.
    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required) => [.. Inputs.Select(_ => (HashSet<string>?)null)];
}

/// <summary>pivot: one row per id, one column per value of the 'by' column, filled from the 'values' column.</summary>
public sealed class PivotNode : PlanNode
{
    private readonly TableEngine _engine;

    public PivotNode(TextSpan span, PlanNode input, IReadOnlyList<string> ids, string by, string values, TableEngine engine)
        : base(span, [input])
    {
        Ids = ids;
        By = by;
        Values = values;
        _engine = engine;
    }

    public IReadOnlyList<string> Ids { get; }

    public string By { get; }

    public string Values { get; }

    /// <summary>The new columns depend on the data, so the schema runs the input.</summary>
    protected override Schema ComputeSchema() => _engine.Execute(this).Schema;

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new PivotNode(Span, inputs[0], Ids, By, Values, _engine);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
        => [new HashSet<string>(Ids.Append(By).Append(Values), StringComparer.Ordinal)];
}

/// <summary>unpivot: the inverse of pivot; every column except the ids becomes rows of (by, values).</summary>
public sealed class UnpivotNode(TextSpan span, PlanNode input, IReadOnlyList<string> ids, string by, string values) : PlanNode(span, [input])
{
    public IReadOnlyList<string> Ids { get; } = ids;

    public string By { get; } = by;

    public string Values { get; } = values;

    public IEnumerable<ColumnInfo> Melted => Inputs[0].Schema.Columns.Where(c => !Ids.Contains(c.Name));

    protected override Schema ComputeSchema()
    {
        var input = Inputs[0].Schema;
        var melted = Melted.ToList();
        if (melted.Count == 0)
        {
            throw SinewException.Runtime("unpivot needs at least one column besides the ids", Span);
        }

        return new Schema(Ids.Select(i => input[i])
            .Append(new ColumnInfo(By, ColumnType.Text))
            .Append(new ColumnInfo(Values, melted[0].Type, melted.Any(m => m.Nullable))));
    }

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new UnpivotNode(Span, inputs[0], Ids, By, Values);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required) => [null];
}

public sealed class DistinctNode(TextSpan span, PlanNode input, IReadOnlyList<string>? columns) : PlanNode(span, [input])
{
    /// <summary>The columns kept and compared, or null for all.</summary>
    public IReadOnlyList<string>? Columns { get; } = columns;

    protected override Schema ComputeSchema()
        => Columns is null ? Inputs[0].Schema : new Schema(Columns.Select(c => Inputs[0].Schema[c]));

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new DistinctNode(Span, inputs[0], Columns);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required)
        => [Columns is null ? null : new HashSet<string>(Columns, StringComparer.Ordinal)];
}

/// <summary>
/// complete: adds a row for every step of the key column's range that has no row, per group when
/// <see cref="GroupKeys"/> are set. <see cref="Period"/> steps a date column by calendar periods
/// (<c>complete month(date)</c>); without it the column's own type decides the step.
/// </summary>
public sealed class CompleteNode(
    TextSpan span,
    PlanNode input,
    string column,
    PeriodKind? period,
    ImmutableArray<string> groupKeys,
    IReadOnlyList<KeyValuePair<string, Value>> fills,
    Value? from,
    Value? to) : PlanNode(span, [input])
{
    public string Column { get; } = column;

    public PeriodKind? Period { get; } = period;

    public ImmutableArray<string> GroupKeys { get; } = groupKeys;

    /// <summary>The values new rows get in these columns; other columns are missing there.</summary>
    public IReadOnlyList<KeyValuePair<string, Value>> Fills { get; } = fills;

    public Value? From { get; } = from;

    public Value? To { get; } = to;

    /// <summary>After a run: for each output row, the input row it came from, or -1 for an added row.</summary>
    public int[]? Origins { get; set; }

    protected override Schema ComputeSchema()
    {
        var input = Inputs[0].Schema;
        var kept = new HashSet<string>(GroupKeys.Append(Column).Concat(Fills.Select(f => f.Key)), StringComparer.Ordinal);
        return new Schema(input.Columns.Select(c => kept.Contains(c.Name) ? c : c with { Nullable = true }));
    }

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs)
        => new CompleteNode(Span, inputs[0], Column, Period, GroupKeys, Fills, From, To);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required) => [null];
}

/// <summary>
/// Rewrites a plan before it runs: filters directly over a reader move into the reader, and each
/// reader converts only the columns the rest of the plan uses.
/// </summary>
public static class Optimizer
{
    public static PlanNode Optimize(PlanNode root) => Prune(PushFilters(root), null);

    private static PlanNode PushFilters(PlanNode node)
    {
        if (node.Result is not null)
        {
            return node;
        }

        var inputs = node.Inputs.Select(PushFilters).ToList();
        if (node is FilterNode filter && inputs[0] is ScanNode { Result: null } scan)
        {
            return new ScanNode(scan.Span, scan.Source, scan.Columns, [.. scan.Filters, filter.Condition]);
        }

        return inputs.SequenceEqual(node.Inputs) ? node : node.WithInputs(inputs);
    }

    private static PlanNode Prune(PlanNode node, HashSet<string>? required)
    {
        if (node.Result is not null)
        {
            return node;
        }

        if (node is ScanNode scan)
        {
            if (required is null)
            {
                return scan;
            }

            var columns = scan.Source.Schema.Names.Where(required.Contains).ToList();
            return new ScanNode(scan.Span, scan.Source, columns, scan.Filters);
        }

        node = node.Narrow(required);
        var requirements = node.Requirements(required);
        var inputs = node.Inputs.Select((input, i) => Prune(input, requirements[i])).ToList();
        return inputs.SequenceEqual(node.Inputs) ? node : node.WithInputs(inputs);
    }
}

/// <summary>
/// A step whose output rows each come from one input row, such as sample and unnest. <see cref="Origins"/>
/// records that row for why. When <paramref name="schema"/> is null the new columns depend on the data, so
/// the schema runs the input.
/// </summary>
public sealed class RowMapNode(
    TextSpan span,
    PlanNode input,
    TableEngine engine,
    Func<TableData, (TableData Data, int[] Origins)> map,
    Func<Schema, Schema>? schema) : PlanNode(span, [input])
{
    public Func<TableData, (TableData Data, int[] Origins)> Map { get; } = map;

    /// <summary>After a run: for each output row, the input row it came from.</summary>
    public int[]? Origins { get; set; }

    public TableData Apply(TableData input)
    {
        var (data, origins) = Map(input);
        Origins = origins;
        return data;
    }

    protected override Schema ComputeSchema() => schema is null ? engine.Execute(this).Schema : schema(Inputs[0].Schema);

    public override PlanNode WithInputs(IReadOnlyList<PlanNode> inputs) => new RowMapNode(Span, inputs[0], engine, Map, schema);

    public override IReadOnlyList<HashSet<string>?> Requirements(HashSet<string>? required) => [null];
}
