using System.Globalization;
using System.Text;
using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>
/// What <c>explain</c> and <c>why</c> return: the text they print and, for why, the input rows behind a row.
/// Shown, it prints the text and then the rows.
/// </summary>
public sealed record ExplainValue(string Text, TableValue? Rows = null, string? RowsLabel = null) : Value
{
    public override string TypeName => "explanation";
}

/// <summary>
/// Lineage: <c>explain</c> lists the files a value was read from (with their SHA-256 and read time) and
/// every verb applied, with row counts; <c>why</c> traces one row back to the input rows that made it.
/// </summary>
public static class Provenance
{
    public static ExplainValue Explain(Interpreter interpreter, Value value, ExplainExpr expr)
    {
        var (table, tail) = value switch
        {
            TableValue t => (t, null),
            ListValue { Table: { } t, Column: { } c } => (t, $"→ column {c}"),
            RecordValue { Origin: ({ } t, int row) } => (t, $"→ row {row + 1}"),
            _ => ((TableValue?)null, (string?)null),
        };
        if (table is null)
        {
            string what = expr.Target.Span.Text;
            return new ExplainValue(value is NumberValue or TextValue or BoolValue or DateValue or DateTimeValue or ListValue or RecordValue
                ? $"{what} is {ValueText.Repr(value)}; it was computed in the program, not read from a table"
                : $"{what} is a {value.TypeName}; only tables, their columns and their rows have a lineage");
        }

        interpreter.Tables.RunAsWritten(table.Plan);
        var lines = new List<string>();
        Describe(table.Plan, lines, "");
        if (tail is not null)
        {
            lines.Add("  " + tail);
        }

        return new ExplainValue(string.Join("\n", lines));
    }

    private static void Describe(PlanNode node, List<string> lines, string indent)
    {
        switch (node)
        {
            case ScanNode scan:
                lines.Add(indent + Source(scan.Source, scan.Result?.RowCount));
                return;
            case DataNode { Origins.Count: > 0 } data:
                if (data.Origins.Count == 1)
                {
                    lines.Add(indent + data.Origins[0].Describe(data.Result!.RowCount));
                }
                else
                {
                    foreach (var origin in data.Origins)
                    {
                        lines.Add(indent + origin.Describe());
                    }

                    lines.Add($"{indent}  → {Pad($"together ({data.Origins.Count} sources)")}{Rows(data.Result!.RowCount)}");
                }

                return;
            case DataNode data:
                lines.Add(indent + (data.Source is { } source
                    ? Source(source, data.Result!.RowCount)
                    : $"{(data.Result!.Sources.IsDefaultOrEmpty ? "a table made in the program" : string.Join(", ", data.Result.Sources))} ({Rows(data.Result.RowCount)})"));
                return;
        }

        // Steps one verb made share its label: describe from where the verb started.
        var start = node.VerbInput ?? node.Inputs[0];
        Describe(start, lines, indent);
        if (node.Label is null)
        {
            return;
        }

        int before = start.Result?.RowCount ?? 0;
        int after = node.Result?.RowCount ?? 0;
        string label = node.Label;
        if (node is JoinNode or UnionNode)
        {
            var others = node.Inputs.Skip(1).SelectMany(i => i.Result?.Sources ?? []).Distinct().ToList();
            if (others.Count > 0)
            {
                label += $" ({string.Join(", ", others)})";
            }
        }

        if (node.GroupLabel is { } group)
        {
            IReadOnlyList<string> keys = node switch
            {
                TopNode top => top.GroupKeys,
                WindowNode window => window.GroupKeys,
                _ => [],
            };
            int groups = node is AggregateNode ? after : TableEngine.Groups(start.Result!, keys).Count;
            lines.Add($"{indent}  → {Pad(group)}{Plural(groups, "group")}");
            lines.Add(node is AggregateNode ? $"{indent}  → {label}" : $"{indent}  → {Pad(label)}{before} → {Rows(after)}");
            return;
        }

        lines.Add($"{indent}  → {Pad(label)}{(before == after ? Rows(after) : $"{before} → {Rows(after)}")}");
    }

    private static string Pad(string text) => text.Length >= 36 ? text + "   " : text.PadRight(39);

    private static string Source(CsvSource source, int? rows) => SourceInfo.Of(source).Describe(rows);

    private static string Rows(int count) => Plural(count, "row");

    private static string Plural(int count, string word) => Schema.Plural(count, word);

    // ----- why -----

    public static ExplainValue Why(Interpreter interpreter, Value value, ExplainExpr expr)
    {
        if (value is not RecordValue { Origin: ({ } table, int row) })
        {
            throw SinewException.Runtime(
                "why traces one row of a table back to its input rows",
                expr.Target.Span,
                "write: why monthly[1]");
        }

        interpreter.Tables.RunAsWritten(table.Plan);
        var found = new Dictionary<PlanNode, SortedSet<int>>(ReferenceEqualityComparer.Instance);
        Trace(interpreter.Tables, table.Plan, [row], found);

        var text = new StringBuilder();
        TableValue? rows = null;
        string? label = null;
        foreach (var (leaf, set) in found)
        {
            var source = leaf switch
            {
                ScanNode scan => scan.Source,
                DataNode data => data.Source,
                _ => null,
            };
            string name = source?.Name ?? "a table made in the program";
            int total = leaf.Result!.RowCount;
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.Append(set.Count == 1 ? "1 input row" : $"{set.Count} input rows").Append(" from ").Append(name);
            if (source is not null)
            {
                var lines = source.Lines;
                text.Append(": ").Append(set.Count == 1 ? "line " : "lines ").Append(Ranges(set.Select(r => lines[r]).ToList()));
            }
            else
            {
                text.Append(": ").Append(set.Count == 1 ? "row " : "rows ").Append(Ranges(set.Select(r => r + 1).ToList()));
            }

            if (set.Count < total)
            {
                text.Append($" (of {total})");
            }

            if (rows is null)
            {
                rows = RowsWithLines(interpreter, leaf, set, source);
                label = name;
            }
        }

        if (rows is not null)
        {
            text.Append($"\nsee them with: why {expr.Target.Span.Text} | show");
        }

        return new ExplainValue(text.ToString(), rows, label);
    }

    /// <summary>The traced rows of one input, with the line each came from as the first column.</summary>
    private static TableValue RowsWithLines(Interpreter interpreter, PlanNode leaf, SortedSet<int> set, CsvSource? source)
    {
        var data = leaf.Result!.Take([.. set]);
        if (source is null || data.Schema.Has("line"))
        {
            return new TableValue(new DataNode(leaf.Span, data), interpreter.Tables);
        }

        var lines = set.Select(r => (Value)new NumberValue(source.Lines[r])).ToArray();
        var names = new List<string> { "line" };
        names.AddRange(data.Schema.Names);
        var columns = new List<Value[]> { lines };
        columns.AddRange(Enumerable.Range(0, data.Schema.Count).Select(data.Column));
        var types = new List<ColumnType?> { ColumnType.Number };
        types.AddRange(data.Schema.Columns.Select(c => (ColumnType?)c.Type));
        return new TableValue(new DataNode(leaf.Span, TableData.FromColumns(names, columns, data.Sources, types, set.Count)), interpreter.Tables);
    }

    /// <summary>2, 5–9, 12: runs of consecutive numbers; long lists end with "…".</summary>
    private static string Ranges(List<int> numbers)
    {
        var parts = new List<string>();
        for (int i = 0; i < numbers.Count;)
        {
            int j = i;
            while (j + 1 < numbers.Count && numbers[j + 1] == numbers[j] + 1)
            {
                j++;
            }

            parts.Add(i == j ? numbers[i].ToString(CultureInfo.InvariantCulture) : $"{numbers[i]}–{numbers[j]}");
            i = j + 1;
        }

        return parts.Count <= 8 ? string.Join(", ", parts) : string.Join(", ", parts.Take(8)) + ", …";
    }

    /// <summary>Maps rows of <paramref name="node"/>'s result to rows of its inputs, down to the readers.</summary>
    private static void Trace(TableEngine engine, PlanNode node, IEnumerable<int> rows, Dictionary<PlanNode, SortedSet<int>> found)
    {
        var wanted = rows.ToList();
        if (wanted.Count == 0)
        {
            return;
        }

        if (node is ScanNode or DataNode)
        {
            if (!found.TryGetValue(node, out var set))
            {
                found[node] = set = [];
            }

            set.UnionWith(wanted);
            return;
        }

        var input = node.Inputs[0].Result!;
        switch (node)
        {
            case ComputeNode or WindowNode:
                Trace(engine, node.Inputs[0], wanted, found);
                break;
            case FilterNode filter:
            {
                var kept = engine.FilterRows(input, filter.Condition);
                Trace(engine, node.Inputs[0], wanted.Select(r => kept[r]), found);
                break;
            }

            case SortNode sort:
            {
                var order = engine.SortedRows(input, [.. Enumerable.Range(0, input.RowCount)], sort.Keys);
                Trace(engine, node.Inputs[0], wanted.Select(r => order[r]), found);
                break;
            }

            case TopNode top:
            {
                var taken = engine.TopRows(input, top);
                Trace(engine, node.Inputs[0], wanted.Select(r => taken[r]), found);
                break;
            }

            case AggregateNode aggregate:
            {
                var groups = TableEngine.Groups(input, aggregate.Keys);
                Trace(engine, node.Inputs[0], wanted.SelectMany(r => groups[r]), found);
                break;
            }

            case PivotNode pivot:
            {
                var groups = TableEngine.Groups(input, pivot.Ids);
                Trace(engine, node.Inputs[0], wanted.SelectMany(r => groups[r]), found);
                break;
            }

            case DistinctNode distinct:
            {
                var groups = TableEngine.Groups(input, distinct.Columns ?? [.. input.Schema.Names]);
                Trace(engine, node.Inputs[0], wanted.SelectMany(r => groups[r]), found);
                break;
            }

            case CompleteNode complete when complete.Origins is { } origins:
                Trace(engine, node.Inputs[0], wanted.Select(r => origins[r]).Where(r => r >= 0), found);
                break;
            case RowMapNode map when map.Origins is { } mapped:
                Trace(engine, node.Inputs[0], wanted.Select(r => mapped[r]), found);
                break;
            case UnpivotNode unpivot:
            {
                int per = Math.Max(1, unpivot.Melted.Count());
                Trace(engine, node.Inputs[0], wanted.Select(r => r / per).Distinct(), found);
                break;
            }

            case JoinNode join:
            {
                var (left, right) = TableEngine.JoinRows(input, node.Inputs[1].Result!, join);
                Trace(engine, node.Inputs[0], wanted.Select(r => left[r]), found);
                if (right.Count == left.Count)
                {
                    Trace(engine, node.Inputs[1], wanted.Select(r => right[r]).Where(r => r >= 0), found);
                }

                break;
            }

            case UnionNode:
            {
                int offset = 0;
                foreach (var part in node.Inputs)
                {
                    int count = part.Result!.RowCount;
                    Trace(engine, part, wanted.Where(r => r >= offset && r < offset + count).Select(r => r - offset), found);
                    offset += count;
                }

                break;
            }

            default:
                throw SinewException.Runtime($"why cannot trace rows through {node.Label ?? node.GetType().Name}", node.Span);
        }
    }
}
