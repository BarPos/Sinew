using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Tables;

/// <summary>
/// Aggregates (sum, mean, …) and window functions (rank, running_sum, …). Inside table verbs they
/// work on a column within the current group; outside, aggregates also take a list such as t.amount.
/// </summary>
public static class Aggregates
{
    public static readonly HashSet<string> Names =
        ["count", "sum", "mean", "median", "min", "max", "quantile", "stdev", "first", "last", "share"];

    public static readonly HashSet<string> WindowNames = ["rank", "dense_rank", "row_number", "running_sum", "lag", "lead"];

    /// <summary>One value from a group's values. <paramref name="values"/> is null for <c>count()</c>.</summary>
    public static Value Compute(string name, Value[]? values, IReadOnlyList<Value> extra, int rowCount, string what)
    {
        if (name == "count")
        {
            return new NumberValue(values is null ? rowCount : values.Count(v => v is not MissingValue));
        }

        values ??= [];
        switch (name)
        {
            case "first":
                return values.Length == 0 ? MissingValue.Instance : values[0];
            case "last":
                return values.Length == 0 ? MissingValue.Instance : values[^1];
            case "min" or "max":
            {
                NoMissing(name, values, what);
                if (values.Length == 0)
                {
                    return MissingValue.Instance;
                }

                var best = values[0];
                foreach (var v in values)
                {
                    if (!ValueOrder.IsOrderable(v))
                    {
                        throw SinewException.Runtime($"{name}() cannot order a {v.TypeName}", null);
                    }

                    int c = ValueOrder.Compare(v, best);
                    if (name == "min" ? c < 0 : c > 0)
                    {
                        best = v;
                    }
                }

                return best;
            }
        }

        if (values.Any(v => v is DurationValue))
        {
            return DurationAggregate(name, values, extra, rowCount, what);
        }

        if (values.Any(v => v is UncertainValue))
        {
            return UncertainAggregate(name, values, what);
        }

        var (decimals, floats, unit) = Numbers(name, values, what);
        if (floats is not null)
        {
            return FloatAggregate(name, floats, extra);
        }

        int n = decimals.Length;
        switch (name)
        {
            case "sum":
            case "share":
                return new NumberValue(Sum(decimals), unit);
            case "mean":
                return n == 0 ? MissingValue.Instance : new NumberValue(Sum(decimals) / n, unit);
            case "median":
                return n == 0 ? MissingValue.Instance : new NumberValue(Quantile(decimals, 0.5m), unit);
            case "quantile":
                return n == 0 ? MissingValue.Instance : new NumberValue(Quantile(decimals, Probability(extra)), unit);
            case "stdev":
            {
                if (n < 2)
                {
                    return MissingValue.Instance;
                }

                decimal mean = Sum(decimals) / n;
                decimal squares = 0;
                foreach (decimal d in decimals)
                {
                    squares += (d - mean) * (d - mean);
                }

                return new FloatValue(Math.Sqrt((double)(squares / (n - 1))));
            }

            default:
                throw new InvalidOperationException($"unknown aggregate {name}");
        }
    }

    /// <summary>A value per row, for rank, dense_rank, row_number, running_sum, lag and lead.</summary>
    public static Value[] Window(string name, Value[]? values, IReadOnlyList<Value> extra, bool descending, int rowCount, string what)
    {
        var result = new Value[rowCount];
        switch (name)
        {
            case "row_number":
                for (int i = 0; i < rowCount; i++)
                {
                    result[i] = new NumberValue(i + 1);
                }

                return result;
            case "rank" or "dense_rank":
            {
                var order = Enumerable.Range(0, rowCount).ToArray();
                var keys = values!;
                Array.Sort(order, (a, b) =>
                {
                    int c = ValueOrder.Compare(keys[a], keys[b]);
                    if (descending && keys[a] is not MissingValue && keys[b] is not MissingValue)
                    {
                        c = -c;
                    }

                    return c != 0 ? c : a.CompareTo(b);
                });
                int rank = 0;
                int dense = 0;
                for (int k = 0; k < order.Length; k++)
                {
                    bool tie = k > 0 && ValueOrder.Compare(keys[order[k]], keys[order[k - 1]]) == 0;
                    if (!tie)
                    {
                        rank = k + 1;
                        dense++;
                    }

                    result[order[k]] = keys[order[k]] is MissingValue
                        ? MissingValue.Instance
                        : new NumberValue(name == "rank" ? rank : dense);
                }

                return result;
            }

            case "running_sum":
            {
                var (decimals, floats, unit) = Numbers(name, values!, what);
                decimal total = 0;
                double floatTotal = 0;
                for (int i = 0; i < rowCount; i++)
                {
                    if (floats is not null)
                    {
                        floatTotal += floats[i];
                        result[i] = new FloatValue(floatTotal);
                    }
                    else
                    {
                        total += decimals[i];
                        result[i] = new NumberValue(total, unit);
                    }
                }

                return result;
            }

            case "lag" or "lead":
            {
                int offset = 1;
                if (extra.Count > 0)
                {
                    if (extra[0] is not NumberValue { Value: var o } || o != decimal.Truncate(o) || o < 0)
                    {
                        throw SinewException.Runtime($"{name}() takes a whole number of rows", null);
                    }

                    offset = (int)o;
                }

                for (int i = 0; i < rowCount; i++)
                {
                    int source = name == "lag" ? i - offset : i + offset;
                    result[i] = source >= 0 && source < rowCount ? values![source] : MissingValue.Instance;
                }

                return result;
            }

            case "zscore":
                return Stats.ZScore(values!, what);
            case "outliers":
                return Stats.Outliers(values!, extra, what);
            case "bins":
                return Stats.Bins(values!, extra, what);
            default:
                throw new InvalidOperationException($"unknown window function {name}");
        }
    }

    /// <summary>sum, mean, median, quantile and stdev of durations: worked out on their length, given back as durations.</summary>
    private static Value DurationAggregate(string name, Value[] values, IReadOnlyList<Value> extra, int rowCount, string what)
    {
        NoMissing(name, values, what);
        var ticks = values.Select(v => v is DurationValue d
            ? (Value)new NumberValue(d.Value.Ticks)
            : throw SinewException.Runtime($"{what} mixes durations and {v.TypeName} values", null)).ToArray();
        return Compute(name, ticks, extra, rowCount, what) switch
        {
            NumberValue n => new DurationValue(new TimeSpan((long)decimal.Round(n.Value))),
            FloatValue f => new DurationValue(new TimeSpan((long)Math.Round(f.Value))),
            var other => other,
        };
    }

    /// <summary>For aggregates called outside table verbs, on a list or a table column.</summary>
    public static Value ComputeOnList(string name, ListValue list, IReadOnlyList<Value> extra)
        => Compute(name, [.. list.Items], extra, list.Items.Length, "the list");

    /// <summary>sum and mean of values with error margins: the margins add in quadrature.</summary>
    private static Value UncertainAggregate(string name, Value[] values, string what)
    {
        if (name is not ("sum" or "share" or "mean"))
        {
            throw SinewException.Runtime(
                $"{name}() does not work on values with an error margin ({what})",
                null,
                $"use their central values: {name}(x.value), or sum and mean, which carry the margin");
        }

        NoMissing(name, values, what);
        var centers = values.Select(v => v is UncertainValue u ? u.Center : v).ToArray();
        var (decimals, _, unit) = Numbers(name, centers, what);
        decimal squares = 0;
        foreach (var v in values)
        {
            if (v is UncertainValue u)
            {
                decimal error = u.Center.Unit == unit || u.Center.Unit is null || unit is null ? u.Error : u.Center.Unit.ConvertTo(u.Error, unit);
                squares += error * error;
            }
        }

        decimal total = Sum(decimals);
        decimal margin = Uncertainty.Hypot((decimal)Math.Sqrt((double)squares), 0);
        return name == "mean"
            ? new UncertainValue(new NumberValue(total / decimals.Length, unit), margin / decimals.Length)
            : new UncertainValue(new NumberValue(total, unit), margin);
    }

    private static void NoMissing(string name, Value[] values, string what)
    {
        int missing = values.Count(v => v is MissingValue);
        if (missing > 0)
        {
            string column = what.StartsWith("column '", StringComparison.Ordinal) ? what[8..^1] : "x";
            throw SinewException.Runtime(
                $"{what} has {Schema.Plural(missing, "missing value")}, so {name}() needs to be told what to do with them",
                null,
                name == "running_sum"
                    ? $"fill them first: derive {column} = {column} | fill 0"
                    : $"leave them out with {name}({column}, skip na), or fill them first: derive {column} = {column} | fill 0");
        }
    }

    private static (decimal[] Decimals, double[]? Floats, Unit? Unit) Numbers(string name, Value[] values, string what)
    {
        NoMissing(name, values, what);
        if (values.Length > 0 && values.All(v => v is FloatValue))
        {
            return ([], [.. values.Select(v => ((FloatValue)v).Value)], null);
        }

        var unit = values.Length > 0 && values[0] is NumberValue first ? first.Unit : null;
        var result = new decimal[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = values[i] switch
            {
                NumberValue n when n.Unit == unit => n.Value,
                NumberValue n when n.Unit is not null && n.Unit.SameDimension(unit) => n.Unit.ConvertTo(n.Value, unit!),
                NumberValue n => throw SinewException.Runtime(
                    $"{what} mixes {(unit?.Name ?? "plain numbers")} and {(n.Unit?.Name ?? "plain numbers")}, so {name}() cannot add them up",
                    null,
                    n.Unit?.Currency is not null && unit?.Currency is not null ? $"convert them first: x | to {unit.Name} using rates" : null),
                FloatValue => throw SinewException.Runtime($"{what} mixes float and number values", null, "convert explicitly with float(x) or decimal(x)"),
                var other => throw SinewException.Runtime($"{name}() needs numbers, but {what} holds {other.TypeName} values", null),
            };
        }

        return (result, null, unit);
    }

    private static Value FloatAggregate(string name, double[] values, IReadOnlyList<Value> extra)
    {
        int n = values.Length;
        switch (name)
        {
            case "sum" or "share":
                return new FloatValue(values.Sum());
            case "mean":
                return n == 0 ? MissingValue.Instance : new FloatValue(values.Average());
            case "median" or "quantile":
            {
                if (n == 0)
                {
                    return MissingValue.Instance;
                }

                var sorted = values.Order().ToArray();
                double p = name == "median" ? 0.5 : (double)Probability(extra);
                double h = (n - 1) * p;
                int lo = (int)Math.Floor(h);
                int hi = Math.Min(lo + 1, n - 1);
                return new FloatValue(sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]));
            }

            case "stdev":
            {
                if (n < 2)
                {
                    return MissingValue.Instance;
                }

                double mean = values.Average();
                return new FloatValue(Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (n - 1)));
            }

            default:
                throw new InvalidOperationException($"unknown aggregate {name}");
        }
    }

    private static decimal Sum(decimal[] values)
    {
        decimal total = 0;
        foreach (decimal d in values)
        {
            total += d;
        }

        return total;
    }

    private static decimal Quantile(decimal[] values, decimal p)
    {
        var sorted = values.Order().ToArray();
        decimal h = (sorted.Length - 1) * p;
        int lo = (int)decimal.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }

    private static decimal Probability(IReadOnlyList<Value> extra)
    {
        if (extra.Count == 0 || extra[0] is not NumberValue { Value: var p } || p < 0 || p > 1)
        {
            throw SinewException.Runtime("quantile() needs a fraction from 0 to 1, as in quantile(amount, 0.9)", null);
        }

        return p;
    }
}
