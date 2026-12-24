using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Render.Charts;
using Sinew.Syntax;
using Environment = Sinew.Engine.Environment;

namespace Sinew.Render;

/// <summary>What show draws for a value: text, a table, a sparkline, or a chart.</summary>
public abstract record Representation;

public sealed record TextRepresentation(string Text) : Representation;

public sealed record TableRepresentation(TableValue Table) : Representation;

public sealed record SparklineRepresentation(string Name, double[] Values) : Representation;

public sealed record ChartRepresentation(ChartValue Chart) : Representation;

/// <summary>A picture a plugin drew.</summary>
public sealed record PictureRepresentation(PictureValue Picture) : Representation;

/// <summary>A plugin's own value, which its plugin presents.</summary>
public sealed record ObjectRepresentation(PluginObjectValue Value) : Representation;

/// <summary>
/// The rules show uses to pick a picture from the shape of a value:
/// one numeric column → sparkline; a date and a number → line chart; a category and a number →
/// horizontal bars, largest first; two numbers → scatter plot; anything else → table.
/// <c>show … as name</c> picks one by name.
/// </summary>
public static class ShowRules
{
    public static readonly string[] Names =
        ["text", "table", "sparkline", "histogram", "line", "area", "bars", "dots", "points", "scatter", "pie", "hexbin"];

    public static Representation Pick(Value value, string? label, TableEngine engine)
    {
        switch (value)
        {
            case ChartValue chart:
                return new ChartRepresentation(chart);
            case PictureValue picture:
                return new PictureRepresentation(picture);
            case PluginObjectValue plugin:
                return new ObjectRepresentation(plugin);
            case ListValue { Column: { } column } list when IsNumericList(list):
                return new SparklineRepresentation(column, Numbers(list.Items));
            case TableValue table when !table.IsGrouped && table.Data.RowCount > 1:
            {
                var columns = table.Data.Schema.Columns;
                if (columns.Count == 1 && IsNumeric(columns[0]))
                {
                    return new SparklineRepresentation(columns[0].Name, Numbers(table.Data.Column(0)));
                }

                if (columns.Count == 2)
                {
                    var (a, b) = (columns[0], columns[1]);
                    if (IsTemporal(a) && IsNumeric(b) || IsTemporal(b) && IsNumeric(a))
                    {
                        var (date, number) = IsTemporal(a) ? (a, b) : (b, a);
                        return Chart(table, label, date.Name, number.Name, Mark.Line);
                    }

                    if (IsCategory(a) && IsNumeric(b) || IsCategory(b) && IsNumeric(a))
                    {
                        var (category, number) = IsCategory(a) ? (a, b) : (b, a);
                        return SortedBars(table, label, category.Name, number.Name, engine);
                    }

                    if (IsNumeric(a) && IsNumeric(b))
                    {
                        return Chart(table, label, a.Name, b.Name, Mark.Points);
                    }
                }

                return new TableRepresentation(table);
            }

            case TableValue table:
                return new TableRepresentation(table);
            default:
                return new TextRepresentation(ShowRenderer.Render(value, label));
        }
    }

    /// <summary>The representation named after <c>as</c>.</summary>
    public static Representation Named(Value value, string name, string? label, TableEngine engine, TextSpan? span)
    {
        if (!Names.Contains(name))
        {
            // a name a plugin in use adds, such as treemap: the plugin makes the value, which is then shown as usual
            var plugins = engine.Interpreter.PluginShows;
            if (plugins.TryGetValue(name, out var pluginShow))
            {
                return Pick(pluginShow.Make(value, label, span), label, engine);
            }

            string[] all = [.. Names, .. plugins.Keys.Order(StringComparer.Ordinal)];
            throw SinewException.Runtime($"show has no representation '{name}'", span,
                Suggestions.DidYouMean(name, all) ?? "representations: " + string.Join(", ", all));
        }

        SinewException Needs(string what) => SinewException.Runtime($"show as {name} needs {what}, but this is a {Describe(value)}", span);

        switch (name)
        {
            case "text":
                return new TextRepresentation(value is TableValue t ? ShowRenderer.RenderTable(t, label) : ValueText.Repr(value));
            case "table":
                return value is TableValue table ? new TableRepresentation(table) : throw Needs("a table");
        }

        // The rest are pictures of one or two columns.
        if (value is ListValue list)
        {
            if (!IsNumericList(list))
            {
                throw Needs("numbers");
            }

            if (name == "sparkline")
            {
                return new SparklineRepresentation(list.Column ?? label ?? "values", Numbers(list.Items));
            }

            value = new TableValue(new DataNode(default, TableData.FromColumns([list.Column ?? label ?? "value"], [[.. list.Items]], [])), engine);
            if (name != "histogram")
            {
                throw Needs("a table with two columns (a list has only values)");
            }
        }

        if (value is ChartValue)
        {
            throw Needs("a table (a chart is already a picture)");
        }

        if (value is not TableValue tableValue)
        {
            throw Needs("a table or a column");
        }

        var columns = tableValue.Data.Schema.Columns;
        ColumnInfo? First(Func<ColumnInfo, bool> test, ColumnInfo? not = null) => columns.FirstOrDefault(c => test(c) && c != not);

        switch (name)
        {
            case "sparkline":
            {
                var number = First(IsNumeric) ?? throw Needs("a number column");
                return new SparklineRepresentation(number.Name, Numbers(tableValue.Data.Column(number.Name)));
            }

            case "histogram":
            {
                var number = First(IsNumeric) ?? throw Needs("a number column");
                return Histogram(tableValue, number.Name, label, engine);
            }

            case "line" or "area":
            {
                var x = First(IsTemporal) ?? First(IsNumeric) ?? throw Needs("a date or number column for x");
                var y = First(IsNumeric, x) ?? throw Needs("a number column for y");
                return Chart(tableValue, label, x.Name, y.Name, name == "line" ? Mark.Line : Mark.Area);
            }

            case "bars":
            {
                var y = columns.LastOrDefault(IsNumeric) ?? throw Needs("a number column");
                var x = First(c => c != y && !IsNumeric(c)) ?? First(c => c != y) ?? throw Needs("a column to group the bars by");
                return IsCategory(x) ? SortedBars(tableValue, label, x.Name, y.Name, engine) : Chart(tableValue, label, x.Name, y.Name, Mark.Bars);
            }

            case "dots":
            {
                var y = First(IsNumeric) ?? throw Needs("a number column");
                var x = First(c => c != y && !IsNumeric(c)) ?? throw Needs("a category column");
                return Chart(tableValue, label, y.Name, x.Name, Mark.Points);
            }

            case "points" or "scatter":
            {
                var x = First(IsNumeric) ?? First(IsTemporal) ?? throw Needs("two number columns");
                var y = First(IsNumeric, x) ?? throw Needs("two number columns");
                return Chart(tableValue, label, x.Name, y.Name, Mark.Points);
            }

            case "hexbin":
            {
                var x = First(IsNumeric) ?? throw Needs("two number columns");
                var y = First(IsNumeric, x) ?? throw Needs("two number columns");
                return Chart(tableValue, label, x.Name, y.Name, Mark.Hex);
            }

            default: // pie
            {
                var y = First(IsNumeric) ?? throw Needs("a number column");
                var x = First(c => c != y && !IsNumeric(c)) ?? throw Needs("a category column");
                if (tableValue.Data.Column(y.Name).Any(v => v is NumberValue { Value: < 0 } or FloatValue { Value: < 0 }))
                {
                    throw SinewException.Runtime("a pie cannot show negative numbers", span, "use bars instead: show … as bars");
                }

                return Chart(tableValue, label, x.Name, y.Name, Mark.Arc);
            }
        }
    }

    private static string Describe(Value value) => value switch
    {
        TableValue t => $"table of {string.Join(", ", t.Data.Schema.Columns.Select(c => $"{c.Name} ({c.TypeLabel})"))}",
        _ => value.TypeName,
    };

    private static bool IsNumeric(ColumnInfo c) => c.Type.Kind is ColumnKind.Number or ColumnKind.Float or ColumnKind.Uncertain;

    private static bool IsTemporal(ColumnInfo c) => c.Type.Kind is ColumnKind.Date or ColumnKind.DateTime or ColumnKind.Period;

    private static bool IsCategory(ColumnInfo c) => c.Type.Kind is ColumnKind.Text or ColumnKind.Bool;

    private static bool IsNumericList(ListValue list)
        => list.Items.Length > 0 && list.Items.All(v => v is NumberValue or FloatValue or MissingValue) && list.Items.Any(v => v is not MissingValue);

    private static double[] Numbers(IEnumerable<Value> values) => [.. values.Select(v => v is MissingValue ? double.NaN : Plot.ToDouble(v))];

    private static Encoding Column(string channel, string name) => new(channel, new NameExpr(default, name), new Environment());

    public static ChartRepresentation Chart(TableValue table, string? label, string x, string y, Mark mark)
        => new(new ChartValue(table, [Column("x", x), Column("y", y)], [new LayerValue(mark, [], default)]) { Source = label });

    /// <summary>Horizontal bars, largest first.</summary>
    private static ChartRepresentation SortedBars(TableValue table, string? label, string category, string number, TableEngine engine)
    {
        var data = table.Data;
        var values = data.Column(number);
        int[] order = [.. Enumerable.Range(0, data.RowCount).OrderByDescending(r => values[r] is MissingValue ? double.NegativeInfinity : Plot.ToDouble(values[r]))];
        var sorted = new TableValue(new DataNode(default, data.Take(order)), engine);
        return new(new ChartValue(sorted, [Column("x", number), Column("y", category)], [new LayerValue(Mark.Bars, [], default)]) { Source = label });
    }

    private static ChartRepresentation Histogram(TableValue table, string column, string? label, TableEngine engine)
    {
        var values = table.Data.Column(column).Where(v => v is not MissingValue).Select(Plot.ToDouble).ToList();
        if (values.Count == 0)
        {
            throw SinewException.Runtime($"{column} has no values to count", null);
        }

        double min = values.Min(), max = values.Max();
        int target = Math.Clamp((int)Math.Ceiling(Math.Log2(values.Count)) + 1, 5, 20);
        double step = max > min ? Ticks.NiceStep(max - min, target) : 1;
        double start = Math.Floor(min / step) * step;
        int bins = Math.Max(1, (int)Math.Floor((max - start) / step) + 1);
        var counts = new int[bins];
        foreach (double v in values)
        {
            counts[Math.Min(bins - 1, (int)Math.Floor((v - start) / step))]++;
        }

        bool compact = Math.Max(Math.Abs(start), Math.Abs(start + (bins * step))) >= 10_000;
        var labels = new Value[bins];
        var numbers = new Value[bins];
        for (int i = 0; i < bins; i++)
        {
            double lo = start + (i * step);
            labels[i] = new TextValue($"{Format.Tick(lo, step, compact)}–{Format.Tick(lo + step, step, compact)}");
            numbers[i] = new NumberValue(counts[i]);
        }

        var data = TableData.FromColumns([column, "count"], [labels, numbers], table.Data.Sources);
        var binned = new TableValue(new DataNode(default, data), engine);
        return new(new ChartValue(binned, [Column("x", column), Column("y", "count")], [new LayerValue(Mark.Bars, [], default)])
        {
            Source = label,
        });
    }

    /// <summary>A line of values against their row numbers, for saving a sparkline as a picture.</summary>
    public static ChartValue IndexLine(SparklineRepresentation spark, TableEngine engine)
    {
        Value[] rows = [.. Enumerable.Range(1, spark.Values.Length).Select(i => (Value)new NumberValue(i))];
        Value[] values = [.. spark.Values.Select(v => double.IsNaN(v) ? MissingValue.Instance : (Value)new FloatValue(v))];
        var data = TableData.FromColumns(["row", spark.Name], [rows, values], []);
        return Chart(new TableValue(new DataNode(default, data), engine), null, "row", spark.Name, Mark.Line).Chart;
    }
}
