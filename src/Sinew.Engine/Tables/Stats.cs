using System.Collections.Immutable;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine.Tables;

/// <summary>
/// The stats module: corr and linfit over two columns, and zscore, outliers and bins, which give a value
/// per row. Inside table verbs they work within the current group; outside, they take lists such as t.amount.
/// </summary>
public static class Stats
{
    /// <summary>Aggregates that take two columns: corr(x, y), linfit(x, y).</summary>
    public static readonly HashSet<string> PairNames = ["corr", "linfit"];

    /// <summary>Functions that give a value per row from the whole group.</summary>
    public static readonly HashSet<string> RowNames = ["zscore", "outliers", "bins"];

    /// <summary>Pearson's correlation of two lists of numbers, from -1 to 1, as a float.</summary>
    public static Value Corr(Value[] x, Value[] y, bool skipMissing, string what)
    {
        var (xs, ys) = Pairs("corr", x, y, skipMissing, what);
        if (xs.Length < 2)
        {
            return MissingValue.Instance;
        }

        double[] a = AsDoubles(xs);
        double[] b = AsDoubles(ys);
        double meanA = a.Average();
        double meanB = b.Average();
        double cov = 0, varA = 0, varB = 0;
        for (int i = 0; i < a.Length; i++)
        {
            cov += (a[i] - meanA) * (b[i] - meanB);
            varA += (a[i] - meanA) * (a[i] - meanA);
            varB += (b[i] - meanB) * (b[i] - meanB);
        }

        if (varA == 0 || varB == 0)
        {
            throw SinewException.Runtime("corr() needs values that vary: one of the two is the same in every row", null);
        }

        return new FloatValue(Math.Clamp(cov / Math.Sqrt(varA * varB), -1, 1));
    }

    /// <summary>
    /// The least-squares line through the points: a record { slope, intercept, r2 }. The slope is in the
    /// unit of y per unit of x, the intercept in the unit of y.
    /// </summary>
    public static Value LinFit(Value[] x, Value[] y, bool skipMissing, string what)
    {
        var (xs, ys) = Pairs("linfit", x, y, skipMissing, what);
        if (xs.Length < 2)
        {
            return MissingValue.Instance;
        }

        if (xs[0] is FloatValue || ys[0] is FloatValue)
        {
            double[] a = AsDoubles(xs);
            double[] b = AsDoubles(ys);
            double meanA = a.Average();
            double meanB = b.Average();
            double sxy = 0, sxx = 0, syy = 0;
            for (int i = 0; i < a.Length; i++)
            {
                sxy += (a[i] - meanA) * (b[i] - meanB);
                sxx += (a[i] - meanA) * (a[i] - meanA);
                syy += (b[i] - meanB) * (b[i] - meanB);
            }

            if (sxx == 0)
            {
                throw SameX();
            }

            double floatSlope = sxy / sxx;
            return Fit(new FloatValue(floatSlope), new FloatValue(meanB - floatSlope * meanA), new FloatValue(syy == 0 ? 1 : sxy * sxy / (sxx * syy)));
        }

        var (dx, unitX) = Decimals("linfit", xs, what);
        var (dy, unitY) = Decimals("linfit", ys, what);
        decimal mx = dx.Sum() / dx.Length;
        decimal my = dy.Sum() / dy.Length;
        decimal cxy = 0, cxx = 0, cyy = 0;
        for (int i = 0; i < dx.Length; i++)
        {
            cxy += (dx[i] - mx) * (dy[i] - my);
            cxx += (dx[i] - mx) * (dx[i] - mx);
            cyy += (dy[i] - my) * (dy[i] - my);
        }

        if (cxx == 0)
        {
            throw SameX();
        }

        decimal rawSlope = cxy / cxx;
        decimal intercept = my - rawSlope * mx;
        var (slopeUnit, scale) = Unit.Multiply(unitY, unitX, -1);
        decimal slope = scale == Ratio.One ? rawSlope : Unit.Normalize(scale.Apply(rawSlope));
        decimal r2 = cyy == 0 ? 1 : cxy / cxx * (cxy / cyy);
        return Fit(new NumberValue(Unit.Normalize(slope), slopeUnit), new NumberValue(Unit.Normalize(intercept), unitY), new NumberValue(Unit.Normalize(r2)));

        static SinewException SameX() => SinewException.Runtime("linfit() needs x values that vary: x is the same in every row", null);

        static RecordValue Fit(Value slope, Value intercept, Value r2) => new([
            new("slope", slope),
            new("intercept", intercept),
            new("r2", r2),
        ]);
    }

    /// <summary>How many standard deviations each value is from the mean, as floats. Missing stays missing.</summary>
    public static Value[] ZScore(Value[] values, string what)
    {
        var (present, numbers) = Present("zscore", values, what);
        var result = new Value[values.Length];
        Array.Fill(result, MissingValue.Instance);
        if (numbers.Length < 2)
        {
            return result;
        }

        double mean = numbers.Average();
        double sd = Math.Sqrt(numbers.Sum(v => (v - mean) * (v - mean)) / (numbers.Length - 1));
        for (int i = 0; i < present.Length; i++)
        {
            result[present[i]] = sd == 0 ? new FloatValue(0) : new FloatValue((numbers[i] - mean) / sd);
        }

        return result;
    }

    /// <summary>
    /// True for values outside the Tukey fences: more than 1.5 times the interquartile range below the first
    /// quartile or above the third. <paramref name="factor"/> replaces 1.5. Missing stays missing.
    /// </summary>
    public static Value[] Outliers(Value[] values, IReadOnlyList<Value> extra, string what)
    {
        double factor = 1.5;
        if (extra.Count > 0)
        {
            factor = extra[0] is NumberValue { Unit: null, Value: > 0 } k
                ? (double)k.Value
                : throw SinewException.Runtime("outliers() takes a positive plain number for how many interquartile ranges count as far, as in outliers(x, 3)", null);
        }

        var (present, numbers) = Present("outliers", values, what);
        var result = new Value[values.Length];
        Array.Fill(result, MissingValue.Instance);
        if (numbers.Length == 0)
        {
            return result;
        }

        var sorted = numbers.Order().ToArray();
        double q1 = Quantile(sorted, 0.25);
        double q3 = Quantile(sorted, 0.75);
        double low = q1 - factor * (q3 - q1);
        double high = q3 + factor * (q3 - q1);
        for (int i = 0; i < present.Length; i++)
        {
            result[present[i]] = BoolValue.Of(numbers[i] < low || numbers[i] > high);
        }

        return result;
    }

    /// <summary>
    /// The bin each value falls in, as the bin's lower edge in the values' unit, so bins sort and group well.
    /// <c>bins(x)</c> or <c>bins(x, 5)</c> splits the range into equal parts (10 by default);
    /// <c>bins(x, width: 100 zl)</c> uses bins of that width that start at multiples of it.
    /// </summary>
    public static Value[] Bins(Value[] values, IReadOnlyList<Value> extra, string what)
    {
        Value? count = extra.Count > 0 && extra[0] is not MissingValue ? extra[0] : null;
        Value? width = extra.Count > 1 && extra[1] is not MissingValue ? extra[1] : null;
        if (count is not null && width is not null)
        {
            throw SinewException.Runtime("bins() takes a number of bins or a width, not both", null);
        }

        var result = new Value[values.Length];
        Array.Fill(result, MissingValue.Instance);
        var indexes = Enumerable.Range(0, values.Length).Where(i => values[i] is not MissingValue).ToArray();
        if (indexes.Length == 0)
        {
            return result;
        }

        var items = indexes.Select(i => values[i]).ToArray();
        if (items.All(v => v is FloatValue))
        {
            double[] numbers = [.. items.Select(v => ((FloatValue)v).Value)];
            double step;
            double start;
            if (width is not null)
            {
                step = width is FloatValue f ? f.Value : width is NumberValue { Unit: null } n ? (double)n.Value : throw BadWidth();
                if (step <= 0)
                {
                    throw BadWidth();
                }

                for (int i = 0; i < numbers.Length; i++)
                {
                    result[indexes[i]] = new FloatValue(Math.Floor(numbers[i] / step) * step);
                }

                return result;
            }

            int n0 = BinCount(count);
            start = numbers.Min();
            step = (numbers.Max() - start) / n0;
            for (int i = 0; i < numbers.Length; i++)
            {
                int k = step == 0 ? 0 : Math.Min((int)Math.Floor((numbers[i] - start) / step), n0 - 1);
                result[indexes[i]] = new FloatValue(start + k * step);
            }

            return result;
        }

        var (decimals, unit) = Decimals("bins", items, what);
        if (width is not null)
        {
            decimal w = width switch
            {
                NumberValue n when n.Unit == unit => n.Value,
                NumberValue n when n.Unit is not null && unit is not null && n.Unit.SameDimension(unit) => n.Unit.ConvertTo(n.Value, unit),
                NumberValue n => throw SinewException.Runtime(
                    $"the width is {(n.Unit is null ? "a plain number" : "in " + n.Unit.Name)}, but the values are {(unit is null ? "plain numbers" : "in " + unit.Name)}",
                    null,
                    unit is null ? null : $"write it with the unit, as in width: 10 {unit.Name}"),
                _ => throw BadWidth(),
            };
            if (w <= 0)
            {
                throw BadWidth();
            }

            for (int i = 0; i < decimals.Length; i++)
            {
                result[indexes[i]] = new NumberValue(decimal.Floor(decimals[i] / w) * w, unit);
            }

            return result;
        }

        int bins = BinCount(count);
        decimal low = decimals.Min();
        decimal size = (decimals.Max() - low) / bins;
        for (int i = 0; i < decimals.Length; i++)
        {
            int k = size == 0 ? 0 : Math.Min((int)decimal.Floor((decimals[i] - low) / size), bins - 1);
            result[indexes[i]] = new NumberValue(Unit.Normalize(low + k * size), unit);
        }

        return result;

        static SinewException BadWidth() => SinewException.Runtime("the width of bins must be a positive number in the unit of the values", null);
    }

    private static int BinCount(Value? count) => count switch
    {
        null => 10,
        NumberValue { Unit: null, Value: var n } when n == decimal.Truncate(n) && n >= 1 && n <= 10_000 => (int)n,
        _ => throw SinewException.Runtime("the number of bins must be a whole number from 1 to 10000", null, "for bins of a fixed size write bins(x, width: 10)"),
    };

    /// <summary>Lists: zscore(t.amount), outliers(t.amount), bins(t.amount, 5), corr(t.x, t.y), linfit(t.x, t.y).</summary>
    public static void Register(Environment env)
    {
        foreach (string name in PairNames)
        {
            env.Define(name, new BuiltinFunction(name, ["x", "y", "skip?"], ctx =>
            {
                var x = List(ctx, 0, name);
                var y = List(ctx, 1, name);
                bool skip = ctx[2] is BoolValue { Value: true };
                return Wrap(ctx, () => name == "corr"
                    ? Corr([.. x.Items], [.. y.Items], skip, "the lists")
                    : LinFit([.. x.Items], [.. y.Items], skip, "the lists"));
            }));
        }

        env.Define("zscore", new BuiltinFunction("zscore", ["values"], ctx =>
        {
            var list = List(ctx, 0, "zscore");
            return Wrap(ctx, () => new ListValue([.. ZScore([.. list.Items], "the list")]));
        }));
        env.Define("outliers", new BuiltinFunction("outliers", ["values", "factor?"], ctx =>
        {
            var list = List(ctx, 0, "outliers");
            return Wrap(ctx, () =>
            {
                var flags = Outliers([.. list.Items], ctx[1] is { } k ? [k] : [], "the list");
                return new ListValue([.. list.Items.Where((_, i) => flags[i] is BoolValue { Value: true })]);
            });
        }));
        env.Define("bins", new BuiltinFunction("bins", ["values", "count?", "width?"], ctx =>
        {
            var list = List(ctx, 0, "bins");
            return Wrap(ctx, () => new ListValue([.. Bins([.. list.Items], [ctx[1] ?? MissingValue.Instance, ctx[2] ?? MissingValue.Instance], "the list")]));
        }));
    }

    private static ListValue List(CallContext ctx, int index, string name) => ctx[index] switch
    {
        ListValue list => list,
        TableValue => throw ctx.Error($"{name}() needs a column, such as t.amount, not a whole table", index),
        var other => throw ctx.Error($"{name}() needs a list or a column such as t.amount, got a {other!.TypeName}", index),
    };

    private static Value Wrap(CallContext ctx, Func<Value> compute)
    {
        try
        {
            return compute();
        }
        catch (SinewException ex) when (ex.Span is null)
        {
            throw ctx.Error(ex.Message, 0, ex.Hint);
        }
    }

    private static (Value[] X, Value[] Y) Pairs(string name, Value[] x, Value[] y, bool skipMissing, string what)
    {
        if (x.Length != y.Length)
        {
            throw SinewException.Runtime($"{name}() needs two lists of the same length, got {x.Length} and {y.Length}", null);
        }

        var keep = Enumerable.Range(0, x.Length).Where(i => x[i] is not MissingValue && y[i] is not MissingValue).ToArray();
        if (keep.Length < x.Length && !skipMissing)
        {
            throw SinewException.Runtime(
                $"{what} have {Schema.Plural(x.Length - keep.Length, "row")} with a missing value, so {name}() needs to be told what to do with them",
                null,
                $"leave those rows out with {name}(x, y, skip na), or fill them first");
        }

        return ([.. keep.Select(i => x[i])], [.. keep.Select(i => y[i])]);
    }

    private static (int[] Indexes, double[] Numbers) Present(string name, Value[] values, string what)
    {
        var indexes = Enumerable.Range(0, values.Length).Where(i => values[i] is not MissingValue).ToArray();
        return (indexes, AsDoubles([.. indexes.Select(i => values[i])], name, what));
    }

    private static double[] AsDoubles(Value[] values, string name = "this", string what = "the values") => [.. values.Select(v => v switch
    {
        NumberValue n => (double)n.Value,
        FloatValue f => f.Value,
        var other => throw SinewException.Runtime($"{name}() needs numbers, but {what} holds {other.TypeName} values", null),
    })];

    private static (decimal[] Values, Unit? Unit) Decimals(string name, Value[] values, string what)
    {
        var unit = values.Length > 0 && values[0] is NumberValue first ? first.Unit : null;
        var result = new decimal[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = values[i] switch
            {
                NumberValue n when n.Unit == unit => n.Value,
                NumberValue n when n.Unit is not null && unit is not null && n.Unit.SameDimension(unit) => n.Unit.ConvertTo(n.Value, unit),
                NumberValue n => throw SinewException.Runtime($"{what} mix {(unit?.Name ?? "plain numbers")} and {(n.Unit?.Name ?? "plain numbers")}", null),
                FloatValue => throw SinewException.Runtime($"{what} mix float and number values", null, "convert explicitly with float(x) or decimal(x)"),
                var other => throw SinewException.Runtime($"{name}() needs numbers, but {what} holds {other.TypeName} values", null),
            };
        }

        return (result, unit);
    }

    private static double Quantile(double[] sorted, double p)
    {
        double h = (sorted.Length - 1) * p;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Length - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }
}
