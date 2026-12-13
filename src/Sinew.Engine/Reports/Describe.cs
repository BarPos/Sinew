using System.Globalization;
using System.Text;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Reports;

/// <summary>
/// <c>describe(monthly.total, by: month)</c>: plain sentences about a column, computed from the data only:
/// the latest value, the change against the previous period, and the largest movers across a category
/// column. It never interprets ("strong growth"); it only states numbers.
/// </summary>
public static class Describe
{
    public const string Usage = "describe(monthly.total, by: month) or describe(monthly.total, by: month, across: region)";

    public static void Register(Environment env)
    {
        env.Define("describe", new SyntaxFunction("describe", Usage, Run));
    }

    private static Value Run(SyntaxCall call)
    {
        var positional = call.Arguments.Where(a => a.IsPositional).ToList();
        Value? input = call.Input;
        TextSpan inputSpan = call.InputSpan;
        if (input is null)
        {
            if (positional.Count == 0)
            {
                throw call.Error("describe needs a column", hint: "write: " + Usage);
            }

            input = call.Evaluate(positional[0].Value);
            inputSpan = positional[0].Span;
            positional.RemoveAt(0);
        }

        if (positional.Count > 0)
        {
            throw call.Error("describe takes one column; name the others with by: and across:", positional[0].Span, "write: " + Usage);
        }

        if (input is not ListValue { Table: { } table, Column: { } column })
        {
            throw call.Error(
                $"describe needs a column of a table, got a {input.TypeName}",
                inputSpan,
                "write the table and the column: describe(monthly.total, by: month)");
        }

        string? by = null, across = null;
        TextSpan bySpan = call.Span, acrossSpan = call.Span;
        foreach (var argument in call.Arguments.Where(a => !a.IsPositional))
        {
            switch (argument.Name)
            {
                case "by":
                    by = ColumnName(call, argument);
                    bySpan = argument.Span;
                    break;
                case "across":
                    across = ColumnName(call, argument);
                    acrossSpan = argument.Span;
                    break;
                default:
                    throw call.Error($"describe has no option '{argument.Name}'", argument.Span,
                        Suggestions.DidYouMean(argument.Name ?? "", ["by", "across"]) ?? "options: by, across");
            }
        }

        var data = table.Data;
        Require(call, data, column, inputSpan);
        if (by is not null)
        {
            Require(call, data, by, bySpan);
        }

        if (across is not null)
        {
            Require(call, data, across, acrossSpan);
        }
        else if (by is not null)
        {
            // movers need a category: the first text column that is neither the period nor the value
            across = data.Schema.Columns.FirstOrDefault(c => c.Type.Kind == ColumnKind.Text && c.Name != by && c.Name != column)?.Name;
        }

        return new TextValue(Sentences(data, column, by, across));
    }

    private static string ColumnName(SyntaxCall call, Argument argument) => argument.Value switch
    {
        NameExpr name => name.Name,
        StringExpr { Segments: [TextSegment text] } => text.Text,
        _ => call.Evaluate(argument.Value) switch
        {
            TextValue t => t.Value,
            ColumnRefValue c => c.Column,
            var other => throw call.Error($"{argument.Name}: needs a column name, got a {other.TypeName}", argument.Span),
        },
    };

    private static void Require(SyntaxCall call, TableData data, string column, TextSpan span)
    {
        if (!data.Schema.Has(column))
        {
            throw call.Error($"unknown column '{column}'", span, Suggestions.DidYouMean(column, data.Schema.Names) ?? "columns: " + data.Schema.Describe());
        }
    }

    /// <summary>The sentences for <paramref name="column"/>, by period when <paramref name="by"/> is given.</summary>
    public static string Sentences(TableData data, string column, string? by, string? across)
    {
        var values = data.Column(column);
        var kind = data.Schema[column].Type.Kind;
        if (kind is not (ColumnKind.Number or ColumnKind.Float))
        {
            throw SinewException.Runtime($"describe needs a column of numbers, and '{column}' holds {data.Schema[column].Type}", null);
        }

        Unit? unit = values.OfType<NumberValue>().FirstOrDefault()?.Unit;
        string name = Capitalize(column);

        if (by is null)
        {
            var present = values.Select(Number).Where(v => v is not null).Select(v => v!.Value).ToList();
            if (present.Count == 0)
            {
                return $"{name} has no values.";
            }

            var text = new StringBuilder($"{name} has {Schema.Plural(present.Count, "value")}, from {Amount(present.Min(), unit)} to {Amount(present.Max(), unit)}");
            text.Append(present.Count > 1
                ? $"; the last is {Amount(present[^1], unit)}, {Change(present[^1] - present[^2], present[^2], unit, "the one before")}."
                : ".");
            return text.ToString();
        }

        var periods = Totals(data, column, by, null);
        if (periods.Count == 0)
        {
            return $"{name} has no values.";
        }

        var (lastKey, last) = periods[^1];
        if (periods.Count == 1)
        {
            return $"{name} was {Amount(last, unit)} in {Label(lastKey)}.";
        }

        var (previousKey, previous) = periods[^2];
        var sb = new StringBuilder();
        decimal delta = last - previous;
        if (delta == 0)
        {
            sb.Append($"{name} was unchanged at {Amount(last, unit)} in {Label(lastKey)}.");
        }
        else
        {
            string verb = delta > 0 ? "rose" : "fell";
            string percent = previous == 0 ? "" : $" {Percent(Math.Abs(delta) / Math.Abs(previous))}";
            sb.Append($"{name} {verb}{percent} to {Amount(last, unit)} in {Label(lastKey)}, from {Amount(previous, unit)} in {Label(previousKey)}.");
        }

        if (periods.Count > 2)
        {
            var (highKey, high) = periods.MaxBy(p => p.Total);
            var (lowKey, low) = periods.MinBy(p => p.Total);
            sb.Append($" Over {periods.Count} periods it ranged from {Amount(low, unit)} ({Label(lowKey)}) to {Amount(high, unit)} ({Label(highKey)}).");
        }

        if (across is not null)
        {
            var now = Totals(data, column, across, (by, lastKey)).ToDictionary(p => Label(p.Key), p => p.Total);
            var before = Totals(data, column, across, (by, previousKey)).ToDictionary(p => Label(p.Key), p => p.Total);
            var changes = now.Where(p => before.ContainsKey(p.Key))
                .Select(p => (Name: p.Key, Delta: p.Value - before[p.Key], Before: before[p.Key]))
                .ToList();
            var rise = changes.Where(c => c.Delta > 0).OrderByDescending(c => c.Delta).FirstOrDefault();
            var fall = changes.Where(c => c.Delta < 0).OrderBy(c => c.Delta).FirstOrDefault();
            if (rise.Name is not null || fall.Name is not null)
            {
                sb.Append($" By {across}, ");
                if (rise.Name is not null)
                {
                    sb.Append($"the largest rise was {rise.Name} ({Signed(rise.Delta, rise.Before, unit)})");
                }

                if (rise.Name is not null && fall.Name is not null)
                {
                    sb.Append(" and ");
                }

                if (fall.Name is not null)
                {
                    sb.Append($"the largest fall was {fall.Name} ({Signed(fall.Delta, fall.Before, unit)})");
                }

                sb.Append('.');
            }
            else if (changes.Count > 0)
            {
                sb.Append($" No {across} changed.");
            }
        }

        return sb.ToString();
    }

    /// <summary>The column summed per key, in key order; only rows where <paramref name="only"/> holds when given.</summary>
    private static List<(Value Key, decimal Total)> Totals(TableData data, string column, string key, (string Column, Value Key)? only)
    {
        var values = data.Column(column);
        var keys = data.Column(key);
        var filter = only is { } o ? data.Column(o.Column) : null;
        var totals = new Dictionary<Value, decimal>();
        for (int r = 0; r < data.RowCount; r++)
        {
            if (filter is not null && !filter[r].Equals(only!.Value.Key))
            {
                continue;
            }

            if (keys[r] is MissingValue || Number(values[r]) is not { } v)
            {
                continue;
            }

            totals[keys[r]] = totals.GetValueOrDefault(keys[r]) + v;
        }

        return [.. totals.Select(p => (p.Key, p.Value)).OrderBy(p => p.Key, Comparer<Value>.Create(ValueOrder.Compare))];
    }

    private static decimal? Number(Value value) => value switch
    {
        NumberValue n => n.Value,
        FloatValue f when double.IsFinite(f.Value) => (decimal)f.Value,
        _ => null,
    };

    private static string Label(Value key) => key switch
    {
        DateValue d => d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeValue d => d.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => ValueText.ToText(key),
    };

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..].Replace('_', ' ');

    private static string Change(decimal delta, decimal before, Unit? unit, string what)
        => delta == 0 ? $"the same as {what}" : $"{(delta > 0 ? "up" : "down")} {Amount(Math.Abs(delta), unit)}{(before == 0 ? "" : $" ({Percent(Math.Abs(delta) / Math.Abs(before))})")} on {what}";

    private static string Signed(decimal delta, decimal before, Unit? unit)
    {
        string sign = delta > 0 ? "+" : "-";
        string text = sign + Amount(Math.Abs(delta), unit);
        return before == 0 ? text : $"{text}, {sign}{Percent(Math.Abs(delta) / Math.Abs(before))}";
    }

    private static string Percent(decimal ratio) => (ratio * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>An amount with thousands separators and at most two decimals: 184,220.5 zl.</summary>
    public static string Amount(decimal value, Unit? unit)
    {
        decimal rounded = Math.Round(value, 2, MidpointRounding.ToEven);
        string text = rounded.ToString("#,0.##", CultureInfo.InvariantCulture);
        return unit is null ? text : text + " " + unit.Name;
    }
}
