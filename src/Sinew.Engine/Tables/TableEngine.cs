using System.Collections.Immutable;
using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>A table: a lazy plan that runs the first time its rows are needed. After group by, it also carries the group keys.</summary>
public sealed record TableValue(PlanNode Plan, TableEngine Engine, ImmutableArray<string> GroupKeys) : Value
{
    public TableValue(PlanNode plan, TableEngine engine)
        : this(plan, engine, [])
    {
    }

    public override string TypeName => "table";

    public bool IsGrouped => !GroupKeys.IsDefaultOrEmpty;

    /// <summary>After group by: the group by as written, and the plan before it, for explain.</summary>
    public string? GroupedBy { get; init; }

    public PlanNode? GroupedFrom { get; init; }

    public Schema Schema => Plan.Schema;

    public TableData Data => Engine.Execute(Plan);
}

/// <summary>Runs plans. One engine belongs to one interpreter, whose functions the plans may call.</summary>
public sealed class TableEngine
{
    public TableEngine(Interpreter interpreter)
    {
        Interpreter = interpreter;
    }

    public Interpreter Interpreter { get; }

    /// <summary>Relative file paths are read from here.</summary>
    public string BaseDirectory { get; set; } = Directory.GetCurrentDirectory();

    /// <summary>The folder relative paths in save start from. Defaults to <see cref="BaseDirectory"/>.</summary>
    public string? OutputDirectory { get; set; }

    /// <summary>Where readers say what they detected (delimiter, encoding, …).</summary>
    public TextWriter Notes { get; set; } = TextWriter.Null;

    /// <summary>What <c>read csv stdin</c> reads.</summary>
    public TextReader? Stdin { get; set; }

    public TableData Execute(PlanNode node)
    {
        if (node.Result is { } done)
        {
            return done;
        }

        var optimized = Optimizer.Optimize(node);
        var result = Run(optimized);
        node.Result = result;
        return result;
    }

    private TableData Run(PlanNode node)
    {
        if (node.Result is { } done)
        {
            return done;
        }

        try
        {
            var result = node switch
            {
                ScanNode scan => scan.Source.Read(this, scan.Columns, scan.Filters),
                FilterNode filter => Filter(Run(filter.Inputs[0]), filter.Condition),
                ComputeNode compute => Compute(Run(compute.Inputs[0]), compute.Outputs),
                WindowNode window => Window(Run(window.Inputs[0]), window),
                AggregateNode aggregate => Aggregate(Run(aggregate.Inputs[0]), aggregate),
                SortNode sort => Sort(Run(sort.Inputs[0]), sort.Keys),
                TopNode top => Top(Run(top.Inputs[0]), top),
                JoinNode join => Join(Run(join.Inputs[0]), Run(join.Inputs[1]), join),
                UnionNode union => Union(union, [.. union.Inputs.Select(Run)]),
                PivotNode pivot => Pivot(Run(pivot.Inputs[0]), pivot),
                UnpivotNode unpivot => Unpivot(Run(unpivot.Inputs[0]), unpivot),
                DistinctNode distinct => Distinct(Run(distinct.Inputs[0]), distinct.Columns),
                CompleteNode complete => Complete(Run(complete.Inputs[0]), complete),
                RowMapNode map => map.Apply(Run(map.Inputs[0])),
                _ => throw new InvalidOperationException($"unknown plan node {node.GetType().Name}"),
            };
            node.Result = result;
            return result;
        }
        catch (SinewException ex) when (ex.Span is null)
        {
            throw new SinewException(ex.Kind, ex.Message, node.Span, ex.Hint);
        }
    }

    /// <summary>Runs a plan as written, without the optimizer, keeping every step's result for explain and why.</summary>
    internal void RunAsWritten(PlanNode node)
    {
        foreach (var input in node.Inputs)
        {
            RunAsWritten(input);
        }

        node.Result ??= Run(node);
    }

    internal TableData Filter(TableData data, BExpr condition)
    {
        var keep = FilterRows(data, condition);
        return keep.Count == data.RowCount ? data : data.Take([.. keep]);
    }

    /// <summary>The rows of <paramref name="data"/> that pass <paramref name="condition"/>.</summary>
    internal List<int> FilterRows(TableData data, BExpr condition)
    {
        var frame = Frame.All(data);
        var keep = new List<int>(data.RowCount);
        for (int i = 0; i < data.RowCount; i++)
        {
            switch (Evaluator.Evaluate(Interpreter, condition, frame, i))
            {
                case BoolValue { Value: true }:
                    keep.Add(i);
                    break;
                case BoolValue or MissingValue:
                    break;
                case var other:
                    throw SinewException.Runtime($"where needs a condition that is true or false, but this is a {other.TypeName}", condition.Span,
                        "compare it with something, as in: where amount > 0");
            }
        }

        return keep;
    }

    private TableData Compute(TableData data, IReadOnlyList<OutputColumn> outputs)
    {
        var frame = Frame.All(data);
        var columns = new List<Value[]>(outputs.Count);
        var types = new List<ColumnType?>(outputs.Count);
        foreach (var output in outputs)
        {
            columns.Add(output.Expr is BColumn c ? data.Column(c.Name) : Evaluate(output, frame));
            types.Add(output.Type is not null
                ? ColumnType.FromSinewType(output.Type)
                : output.Expr is BColumn col ? data.Schema[col.Name].Type : null);
        }

        return TableData.FromColumns([.. outputs.Select(o => o.Name)], columns, data.Sources, types, data.RowCount);
    }

    private Value[] Evaluate(OutputColumn output, Frame frame)
    {
        var values = Evaluator.EvaluateRows(Interpreter, output.Expr, frame);
        return output.Type is null ? values : Coerce(values, output);
    }

    private static Value[] Coerce(Value[] values, OutputColumn output)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is not MissingValue)
            {
                values[i] = Interpreter.Coerce(values[i], output.Type!, output.Expr.Span, $"column '{output.Name}'");
            }
        }

        return values;
    }

    /// <summary>Splits rows into groups by the key columns, in order of first appearance.</summary>
    internal static List<int[]> Groups(TableData data, IReadOnlyList<string> keys)
    {
        if (keys.Count == 0)
        {
            return [[.. Enumerable.Range(0, data.RowCount)]];
        }

        var keyColumns = keys.Select(data.Column).ToList();
        var groups = new Dictionary<Value[], List<int>>(KeyComparer.Instance);
        var order = new List<List<int>>();
        for (int row = 0; row < data.RowCount; row++)
        {
            var key = keyColumns.Select(c => c[row]).ToArray();
            if (!groups.TryGetValue(key, out var rows))
            {
                rows = [];
                groups[key] = rows;
                order.Add(rows);
            }

            rows.Add(row);
        }

        return [.. order.Select(g => g.ToArray())];
    }

    private TableData Window(TableData data, WindowNode node)
    {
        var values = new Value[data.RowCount];
        foreach (var rows in Groups(data, node.GroupKeys))
        {
            var frame = new Frame(data, rows);
            var computed = Evaluate(node.Output, frame);
            for (int i = 0; i < rows.Length; i++)
            {
                values[rows[i]] = computed[i];
            }
        }

        var names = data.Schema.Names.ToList();
        var columns = Enumerable.Range(0, data.Schema.Count).Select(data.Column).ToList();
        var types = data.Schema.Columns.Select(c => (ColumnType?)c.Type).ToList();
        var newType = node.Output.Type is null ? null : ColumnType.FromSinewType(node.Output.Type);
        int existing = names.IndexOf(node.Output.Name);
        if (existing >= 0)
        {
            columns[existing] = values;
            types[existing] = newType;
        }
        else
        {
            names.Add(node.Output.Name);
            columns.Add(values);
            types.Add(newType);
        }

        return TableData.FromColumns(names, columns, data.Sources, types, data.RowCount);
    }

    private TableData Aggregate(TableData data, AggregateNode node)
    {
        var groups = Groups(data, node.Keys);
        var whole = Frame.All(data);
        var columns = node.Keys.Select(_ => new Value[groups.Count]).Concat(node.Outputs.Select(_ => new Value[groups.Count])).ToList();
        for (int g = 0; g < groups.Count; g++)
        {
            var frame = new Frame(data, groups[g], whole);
            for (int k = 0; k < node.Keys.Length; k++)
            {
                columns[k][g] = data.Column(node.Keys[k])[groups[g][0]];
            }

            for (int o = 0; o < node.Outputs.Count; o++)
            {
                var output = node.Outputs[o];
                var value = Evaluator.Evaluate(Interpreter, output.Expr, frame, -1);
                if (output.Type is not null && value is not MissingValue)
                {
                    value = Interpreter.Coerce(value, output.Type, output.Expr.Span, $"column '{output.Name}'");
                }

                columns[node.Keys.Length + o][g] = value;
            }
        }

        var types = node.Keys.Select(k => (ColumnType?)data.Schema[k].Type)
            .Concat(node.Outputs.Select(o => o.Type is null ? null : ColumnType.FromSinewType(o.Type)))
            .ToList();
        return TableData.FromColumns([.. node.Keys, .. node.Outputs.Select(o => o.Name)], columns, data.Sources, types, groups.Count);
    }

    internal int[] SortedRows(TableData data, int[] rows, IReadOnlyList<SortKey> keys)
    {
        var frame = new Frame(data, rows);
        var keyValues = keys.Select(k => Evaluator.EvaluateRows(Interpreter, k.Expr, frame)).ToList();
        var order = Enumerable.Range(0, rows.Length).ToArray();
        var comparison = new Comparison<int>((a, b) =>
        {
            for (int k = 0; k < keys.Count; k++)
            {
                var x = keyValues[k][a];
                var y = keyValues[k][b];
                int c;
                try
                {
                    c = ValueOrder.Compare(x, y);
                }
                catch (SinewException ex)
                {
                    throw new SinewException(ex.Kind, ex.Message, keys[k].Expr.Span, ex.Hint);
                }

                if (keys[k].Descending && x is not MissingValue && y is not MissingValue)
                {
                    c = -c;
                }

                if (c != 0)
                {
                    return c;
                }
            }

            return a.CompareTo(b); // stable
        });
        try
        {
            Array.Sort(order, comparison);
        }
        catch (InvalidOperationException ex) when (ex.InnerException is SinewException inner)
        {
            throw inner;
        }

        return [.. order.Select(i => rows[i])];
    }

    private TableData Sort(TableData data, IReadOnlyList<SortKey> keys)
        => data.Take(SortedRows(data, [.. Enumerable.Range(0, data.RowCount)], keys));

    private TableData Top(TableData data, TopNode node) => data.Take(TopRows(data, node));

    internal int[] TopRows(TableData data, TopNode node)
    {
        var rows = new List<int>();
        foreach (var group in Groups(data, node.GroupKeys))
        {
            var ordered = node.Keys.Count == 0 ? group : SortedRows(data, group, node.Keys);
            rows.AddRange(ordered.Take(node.Count));
        }

        return [.. rows];
    }

    private static TableData Join(TableData left, TableData right, JoinNode node)
    {
        var (leftRows, rightRows) = JoinRows(left, right, node);
        var names = left.Schema.Names.ToList();
        var columns = new List<Value[]>();
        var types = new List<ColumnType?>();
        for (int c = 0; c < left.Schema.Count; c++)
        {
            var source = left.Column(c);
            columns.Add([.. leftRows.Select(r => source[r])]);
            types.Add(left.Schema.Columns[c].Type);
        }

        foreach (var info in node.RightColumns)
        {
            var source = right.Column(info.Name);
            names.Add(info.Name);
            columns.Add([.. rightRows.Select(r => r < 0 ? MissingValue.Instance : source[r])]);
            types.Add(info.Type);
        }

        return TableData.FromColumns(names, columns, [.. left.Sources.Union(right.Sources)], types, leftRows.Count);
    }

    /// <summary>For each result row of a join, its row in the left table and in the right one (-1 for none).</summary>
    internal static (List<int> Left, List<int> Right) JoinRows(TableData left, TableData right, JoinNode node)
    {
        var rightKeys = node.RightKeys.Select(right.Column).ToList();
        var index = new Dictionary<Value[], List<int>>(KeyComparer.Instance);
        for (int row = 0; row < right.RowCount; row++)
        {
            var key = rightKeys.Select(c => c[row]).ToArray();
            if (key.Any(v => v is MissingValue))
            {
                continue;
            }

            if (!index.TryGetValue(key, out var rows))
            {
                index[key] = rows = [];
            }

            rows.Add(row);
        }

        var leftKeys = node.LeftKeys.Select(left.Column).ToList();
        var leftRows = new List<int>();
        var rightRows = new List<int>(); // -1 = no match (left join)
        for (int row = 0; row < left.RowCount; row++)
        {
            var key = leftKeys.Select(c => c[row]).ToArray();
            List<int>? matches = null;
            if (!key.Any(v => v is MissingValue))
            {
                index.TryGetValue(key, out matches);
            }

            if (node.ExpectOne is { } expectSpan && matches is { Count: > 1 })
            {
                string keyText = string.Join(", ", node.LeftKeys.Select((k, i) => $"{k} {ValueText.Repr(key[i])}"));
                throw SinewException.Runtime(
                    $"join expected one match per row, but {keyText} matches {matches.Count} rows in the right table",
                    expectSpan,
                    "remove the duplicates from the right table, or drop 'expect one'");
            }

            switch (node.Kind)
            {
                case JoinKind.Anti:
                    if (matches is null)
                    {
                        leftRows.Add(row);
                    }

                    break;
                case JoinKind.Left when matches is null:
                    leftRows.Add(row);
                    rightRows.Add(-1);
                    break;
                default:
                    foreach (int match in matches ?? [])
                    {
                        leftRows.Add(row);
                        rightRows.Add(match);
                    }

                    break;
            }
        }

        return (leftRows, rightRows);
    }

    private static TableData Union(UnionNode node, List<TableData> tables)
    {
        var names = node.Schema.Names.ToList();
        var columns = names.Select(n => tables.SelectMany(t => t.Column(n)).ToArray()).ToList();
        foreach (string name in names)
        {
            var kinds = tables.Select(t => t.Schema[name].Type).Where(t => t.Kind != ColumnKind.Unknown).DistinctBy(t => (t.Kind, t.Period)).ToList();
            if (kinds.Count > 1)
            {
                throw SinewException.Runtime($"union: column '{name}' is {kinds[0].Name} in one table and {kinds[1].Name} in another", node.Span);
            }
        }

        var sources = tables.SelectMany(t => t.Sources).Distinct().ToImmutableArray();
        return TableData.FromColumns(names, columns, sources, null, tables.Sum(t => t.RowCount));
    }

    private static TableData Pivot(TableData data, PivotNode node)
    {
        var groups = Groups(data, node.Ids);
        var byColumn = data.Column(node.By);
        var valueColumn = data.Column(node.Values);
        var headers = byColumn.Where(v => v is not MissingValue).Distinct(KeyComparer.Instance).ToList();
        try
        {
            headers.Sort(ValueOrder.Compare);
        }
        catch (InvalidOperationException ex) when (ex.InnerException is SinewException inner)
        {
            throw inner;
        }

        var headerNames = headers.Select(ValueText.ToText).ToList();
        foreach (string header in headerNames.Where(node.Ids.Contains))
        {
            throw SinewException.Runtime($"pivot would make a column '{header}', but an id column has that name", node.Span);
        }

        var cells = headers.Select(_ => Enumerable.Repeat<Value>(MissingValue.Instance, groups.Count).ToArray()).ToList();
        var filled = headers.Select(_ => new bool[groups.Count]).ToList();
        var position = headers.Select((h, i) => (h, i)).ToDictionary(p => p.h, p => p.i, KeyComparer.Instance);
        for (int g = 0; g < groups.Count; g++)
        {
            foreach (int row in groups[g])
            {
                if (byColumn[row] is MissingValue)
                {
                    continue;
                }

                int c = position[byColumn[row]];
                if (filled[c][g])
                {
                    string ids = string.Join(", ", node.Ids.Select(id => $"{id} {ValueText.Repr(data.Column(id)[row])}"));
                    throw SinewException.Runtime(
                        $"pivot found more than one value of '{node.Values}' for {ids} and {node.By} {ValueText.Repr(byColumn[row])}",
                        node.Span,
                        "summarize first so each pair has one value");
                }

                cells[c][g] = valueColumn[row];
                filled[c][g] = true;
            }
        }

        var names = node.Ids.Concat(headerNames).ToList();
        var columns = node.Ids.Select(id => groups.Select(g => data.Column(id)[g[0]]).ToArray()).Concat(cells).ToList();
        var valueType = data.Schema[node.Values].Type;
        var types = node.Ids.Select(id => (ColumnType?)data.Schema[id].Type).Concat(headers.Select(_ => (ColumnType?)valueType)).ToList();
        return TableData.FromColumns(names, columns, data.Sources, types, groups.Count);
    }

    /// <summary>The most rows complete adds, so a typo in a range cannot fill the memory.</summary>
    private const int MaxCompleteSteps = 1_000_000;

    private static TableData Complete(TableData data, CompleteNode node)
    {
        var info = data.Schema[node.Column];
        var keyType = info.Type;
        string usage = "complete works on a column of periods, dates or whole numbers, as in complete month, or complete month(date)";

        // Each key becomes a slot: a day number for dates and periods, the number itself for numbers.
        Func<Value, long?> slotOf;
        Func<long, Value> valueAt;
        Func<long, long> next;
        if (node.Period is { } period)
        {
            if (keyType.Kind is not (ColumnKind.Date or ColumnKind.Period))
            {
                throw SinewException.Runtime($"complete {period.ToString().ToLowerInvariant()}(…) needs a column of dates, but '{node.Column}' is {keyType.Name}", node.Span);
            }

            slotOf = v => v switch
            {
                DateValue d => PeriodValue.Of(period, d.Value).Start.DayNumber,
                PeriodValue p => PeriodValue.Of(period, p.Start).Start.DayNumber,
                DateTimeValue dt => PeriodValue.Of(period, DateOnly.FromDateTime(dt.Value)).Start.DayNumber,
                _ => null,
            };
            valueAt = keyType.Kind == ColumnKind.Period
                ? slot => new PeriodValue(keyType.Period, DateOnly.FromDayNumber((int)slot))
                : slot => new DateValue(DateOnly.FromDayNumber((int)slot));
            next = slot => NextPeriod(period, slot);
        }
        else if (keyType.Kind == ColumnKind.Period)
        {
            var kind = keyType.Period;
            slotOf = v => v switch
            {
                PeriodValue p => PeriodValue.Of(kind, p.Start).Start.DayNumber,
                DateValue d => PeriodValue.Of(kind, d.Value).Start.DayNumber,
                _ => null,
            };
            valueAt = slot => new PeriodValue(kind, DateOnly.FromDayNumber((int)slot));
            next = slot => NextPeriod(kind, slot);
        }
        else if (keyType.Kind == ColumnKind.Date)
        {
            slotOf = v => v switch
            {
                DateValue d => d.Value.DayNumber,
                PeriodValue p => p.Start.DayNumber,
                _ => null,
            };
            valueAt = slot => new DateValue(DateOnly.FromDayNumber((int)slot));
            next = slot => slot + 1;
        }
        else if (keyType.Kind == ColumnKind.Number)
        {
            slotOf = v => v switch
            {
                NumberValue n when n.Value == decimal.Truncate(n.Value) && Math.Abs(n.Value) < long.MaxValue / 2 => (long)n.Value,
                NumberValue n => throw SinewException.Runtime($"complete steps through whole numbers, but '{node.Column}' holds {ValueText.Repr(n)}", node.Span,
                    "round the column first, or complete a column of dates or periods"),
                _ => null,
            };
            valueAt = slot => new NumberValue(slot, keyType.Unit);
            next = slot => slot + 1;
        }
        else
        {
            throw SinewException.Runtime($"complete cannot step through '{node.Column}', a column of {keyType.Name}", node.Span, usage);
        }

        var keys = data.Column(node.Column);
        var slots = keys.Select(slotOf).ToArray();
        long? Bound(Value? given, string word) => given is null
            ? null
            : slotOf(given) ?? throw SinewException.Runtime($"complete … {word} needs a value like the ones in '{node.Column}', got {ValueText.Repr(given)}", node.Span);

        long? first = Bound(node.From, "from") ?? slots.Where(s => s is not null).Min();
        long? last = Bound(node.To, "to") ?? slots.Where(s => s is not null).Max();
        var range = new List<long>();
        if (first is { } start && last is { } end)
        {
            for (long slot = start; slot <= end; slot = next(slot))
            {
                if (range.Count == MaxCompleteSteps)
                {
                    throw SinewException.Runtime($"complete would add more than {MaxCompleteSteps:N0} rows", node.Span, "check the range, or complete a coarser period such as month");
                }

                range.Add(slot);
            }
        }

        var names = data.Schema.Names.ToList();
        var fills = node.Fills.ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        var origins = new List<int>();
        var keyValues = new List<Value>();
        var groupRows = new List<int>(); // for added rows: a row of the group, to copy its keys from
        foreach (var group in Groups(data, node.GroupKeys))
        {
            // the group's rows in key order, with every missing step of the range in between
            var present = new HashSet<long>(group.Where(r => slots[r] is not null).Select(r => slots[r]!.Value));
            var entries = group.Select(r => (Slot: slots[r] ?? long.MinValue, Row: r))
                .Concat(range.Where(s => !present.Contains(s)).Select(s => (Slot: s, Row: -1)))
                .OrderBy(e => e.Slot)
                .ThenBy(e => e.Row < 0 ? int.MaxValue : e.Row)
                .ToList();
            foreach (var (slot, row) in entries)
            {
                origins.Add(row);
                keyValues.Add(row >= 0 ? keys[row] : valueAt(slot));
                groupRows.Add(group[0]);
            }
        }

        var groupKeys = new HashSet<string>(node.GroupKeys, StringComparer.Ordinal);
        var columns = new List<Value[]>(names.Count);
        foreach (string name in names)
        {
            var source = data.Column(name);
            var column = new Value[origins.Count];
            for (int i = 0; i < column.Length; i++)
            {
                int row = origins[i];
                column[i] = row >= 0 ? source[row]
                    : name == node.Column ? keyValues[i]
                    : groupKeys.Contains(name) ? source[groupRows[i]]
                    : fills.TryGetValue(name, out var fill) ? fill
                    : MissingValue.Instance;
            }

            columns.Add(column);
        }

        node.Origins = [.. origins];
        var types = data.Schema.Columns.Select(c => (ColumnType?)c.Type).ToList();
        return TableData.FromColumns(names, columns, data.Sources, types, origins.Count);
    }

    private static long NextPeriod(PeriodKind kind, long slot)
    {
        var date = DateOnly.FromDayNumber((int)slot);
        return (kind switch
        {
            PeriodKind.Day => date.AddDays(1),
            PeriodKind.Week => date.AddDays(7),
            PeriodKind.Month => date.AddMonths(1),
            PeriodKind.Quarter => date.AddMonths(3),
            _ => date.AddYears(1),
        }).DayNumber;
    }

    private static TableData Unpivot(TableData data, UnpivotNode node)
    {
        var melted = node.Melted.ToList();
        var kinds = melted.Select(m => m.Type).DistinctBy(t => (t.Kind, t.Period)).ToList();
        if (kinds.Count > 1)
        {
            throw SinewException.Runtime(
                $"unpivot needs columns of one type, but these mix {kinds[0].Name} and {kinds[1].Name}",
                node.Span,
                "list the other columns as ids so they stay as they are");
        }

        int rows = data.RowCount * melted.Count;
        var ids = node.Ids.Select(_ => new Value[rows]).ToList();
        var names = new Value[rows];
        var values = new Value[rows];
        int at = 0;
        for (int row = 0; row < data.RowCount; row++)
        {
            foreach (var column in melted)
            {
                for (int i = 0; i < node.Ids.Count; i++)
                {
                    ids[i][at] = data.Column(node.Ids[i])[row];
                }

                names[at] = new TextValue(column.Name);
                values[at] = data.Column(column.Name)[row];
                at++;
            }
        }

        var types = node.Ids.Select(id => (ColumnType?)data.Schema[id].Type).Append(ColumnType.Text).Append(melted[0].Type).ToList();
        return TableData.FromColumns([.. node.Ids, node.By, node.Values], [.. ids, names, values], data.Sources, types, rows);
    }

    private static TableData Distinct(TableData data, IReadOnlyList<string>? columns)
    {
        var keys = columns ?? [.. data.Schema.Names];
        var seen = new HashSet<Value[]>(KeyComparer.Instance);
        var rows = new List<int>();
        var keyColumns = keys.Select(data.Column).ToList();
        for (int row = 0; row < data.RowCount; row++)
        {
            if (seen.Add([.. keyColumns.Select(c => c[row])]))
            {
                rows.Add(row);
            }
        }

        var taken = data.Take([.. rows]);
        if (columns is null)
        {
            return taken;
        }

        return TableData.FromColumns(
            [.. columns],
            [.. columns.Select(taken.Column)],
            data.Sources,
            [.. columns.Select(c => (ColumnType?)data.Schema[c].Type)],
            rows.Count);
    }
}
