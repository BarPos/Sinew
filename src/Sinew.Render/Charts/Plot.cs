using System.Collections.Immutable;
using System.Globalization;
using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Render.Charts;

public enum ValueKind
{
    Numeric,
    Temporal,
    Categorical,
}

public enum ScaleKind
{
    Linear,
    Log,
    Time,
    Band,
}

/// <summary>One drawn item: a point of a line, a bar, a cell, after its encodings were evaluated.</summary>
public sealed class Datum
{
    public int Row { get; init; }

    public Value X { get; init; } = MissingValue.Instance;

    public Value Y { get; init; } = MissingValue.Instance;

    /// <summary>Position on the x scale: a number, a day number, or a band index.</summary>
    public double Xd { get; set; }

    public double Yd { get; set; }

    /// <summary>Where a bar or area starts: 0, or the top of the segment below when stacked.</summary>
    public double Base { get; set; }

    public double? Low { get; init; }

    public double? High { get; init; }

    public string Series { get; init; } = "";

    public int SeriesIndex { get; set; } = -1;

    /// <summary>The datum's slot among the series drawn side by side in one band (dodged bars).</summary>
    public int Slot { get; set; }

    public int Slots { get; set; } = 1;

    public double? Size { get; init; }

    public double? Fill { get; init; }

    /// <summary>The fill value as written in the data, for labels.</summary>
    public Value? FillValue { get; init; }

    public double? ColorValue { get; init; }

    public string? Label { get; init; }

    public string Facet { get; init; } = "";

    /// <summary>The frame of an animated chart the datum belongs to, from 0; -1 when it shows in every frame.</summary>
    public int Frame { get; set; } = -1;

    /// <summary>The facet of rows drawn in every small multiple: rows of a plugin layer that has no facet column.</summary>
    public const string EveryFacet = "\0every";

    public string Tip { get; init; } = "";

    /// <summary>For rectangles: the far end on x and y, when the axis holds values.</summary>
    public double? X2d { get; set; }

    public double? Y2d { get; set; }

    /// <summary>For rectangles on a category axis: the share of the band they cover.</summary>
    public double? Width { get; init; }

    /// <summary>How opaque a plugin layer's rectangle or shape is, from 0 to 1, as confidence bands need.</summary>
    public double? Opacity { get; init; }

    public double? Height { get; init; }

    /// <summary>For shapes: which polygon the row belongs to.</summary>
    public string Group { get; init; } = "";
}

/// <summary>A layer after evaluation.</summary>
public sealed class PlotLayer
{
    public PlotLayer(Mark mark, List<Datum> data)
    {
        Mark = mark;
        Data = data;
    }

    public Mark Mark { get; }

    public List<Datum> Data { get; }

    public bool Stacked { get; init; }

    /// <summary>Bars that grow to the right from a category axis on the left.</summary>
    public bool Horizontal { get; set; }

    /// <summary>A colour given as a constant, such as color: "gray".</summary>
    public Rgb? Color { get; init; }

    /// <summary>For rule: the lines, each a value on the x or y scale.</summary>
    public List<(bool Vertical, double Position, Value Value, string? Label)> Rules { get; } = [];

    public bool HasSeries => Data.Any(d => d.SeriesIndex >= 0);

    /// <summary>Drawn from a table of its own, as plugin marks' layers are, so a highlight of the chart's rows leaves it alone.</summary>
    public bool OwnTable { get; set; }
}

/// <summary>An axis: how values map to positions, and its ticks.</summary>
public sealed class Scale
{
    public ScaleKind Kind { get; set; }

    public string Title { get; set; } = "";

    public double Min { get; set; }

    public double Max { get; set; } = 1;

    public List<string> Categories { get; } = [];

    public List<(double Position, string Label)> Ticks { get; } = [];

    /// <summary>The temporal values were periods of this kind, so ticks fall on period starts.</summary>
    public PeriodKind? Period { get; set; }

    public bool IsBand => Kind == ScaleKind.Band;

    /// <summary>0 to 1 across the axis.</summary>
    public double Normalize(double d)
    {
        if (IsBand)
        {
            return Categories.Count == 0 ? 0.5 : (d + 0.5) / Categories.Count;
        }

        if (Kind == ScaleKind.Log)
        {
            return (Math.Log10(d) - Math.Log10(Min)) / (Math.Log10(Max) - Math.Log10(Min));
        }

        return Max == Min ? 0.5 : (d - Min) / (Max - Min);
    }
}

/// <summary>A chart after evaluation: scales, layers and series, shared by the SVG and terminal renderers.</summary>
public sealed class Plot
{
    public Plot(ChartValue chart, Theme theme)
    {
        Chart = chart;
        Theme = theme;
    }

    public ChartValue Chart { get; }

    public Theme Theme { get; }

    public Scale X { get; } = new();

    public Scale Y { get; } = new();

    public List<PlotLayer> Layers { get; } = [];

    /// <summary>Series names in colour order.</summary>
    public List<string> Series { get; } = [];

    public string? SeriesTitle { get; set; }

    /// <summary>Ranges of numeric colour, fill and size encodings.</summary>
    public (double Min, double Max)? ColorRange { get; set; }

    public string? ColorTitle { get; set; }

    public (double Min, double Max)? SizeRange { get; set; }

    public List<string> Facets { get; } = [];

    /// <summary>The frames of an animated chart, in order: the values of the column it is animated by.</summary>
    public List<string> Frames { get; } = [];

    /// <summary>Each row's frame, when the chart is animated.</summary>
    public int[]? RowFrames { get; set; }

    public int MissingRows { get; set; }

    /// <summary>Drawn on a plain panel from 0 to 1, without axes: set by plugin marks such as treemaps.</summary>
    public bool Panel { get; set; }

    /// <summary>A panel kept square, as sunbursts and radar charts need.</summary>
    public bool Square { get; set; }

    /// <summary>About how many ticks fit along each axis of one panel.</summary>
    public int XTickCount
    {
        get
        {
            int columns = Facets.Count == 0 ? 1 : Chart.FacetColumns > 0 ? Math.Min(Chart.FacetColumns, Facets.Count) : (int)Math.Ceiling(Math.Sqrt(Facets.Count));
            return Math.Clamp((int)((Chart.Width / (double)columns) - 80) / 90, 2, 10);
        }
    }

    public int YTickCount
    {
        get
        {
            int columns = Facets.Count == 0 ? 1 : Chart.FacetColumns > 0 ? Math.Min(Chart.FacetColumns, Facets.Count) : (int)Math.Ceiling(Math.Sqrt(Facets.Count));
            int rows = Facets.Count == 0 ? 1 : (int)Math.Ceiling(Facets.Count / (double)columns);
            return Math.Clamp((int)((Chart.Height - 120) / (double)rows) / 55, 2, 8);
        }
    }

    public Rgb SeriesColor(int index) => Theme.SeriesColor(index);

    /// <summary>Whether a datum is drawn muted: the chart highlights some rows of its table, and not this one.</summary>
    public bool Muted(PlotLayer layer, Datum datum)
        => Chart.Highlight is { } highlight && !layer.OwnTable && layer.Mark != Mark.Rule && !highlight.Contains(datum.Row);

    /// <summary>A colour, or the muted grey when the datum is not highlighted.</summary>
    public Rgb Mute(PlotLayer layer, Datum datum, Rgb color) => Muted(layer, datum) ? Theme.Other : color;

    public Rgb ColorOf(PlotLayer layer, Datum datum)
    {
        if (Muted(layer, datum))
        {
            return Theme.Other;
        }

        if (datum.ColorValue is double v && ColorRange is var (min, max))
        {
            return Theme.Ramp(max == min ? 0.5 : (v - min) / (max - min));
        }

        if (datum.SeriesIndex >= 0)
        {
            return SeriesColor(datum.SeriesIndex);
        }

        return layer.Color ?? Theme.Series[0];
    }

    public static ValueKind KindOf(Value value) => value switch
    {
        NumberValue or FloatValue or UncertainValue => ValueKind.Numeric,
        DateValue or DateTimeValue or PeriodValue => ValueKind.Temporal,
        _ => ValueKind.Categorical,
    };

    public static double ToDouble(Value value) => value switch
    {
        NumberValue n => (double)n.Value,
        UncertainValue u => (double)u.Center.Value,
        FloatValue f => f.Value,
        DateValue d => d.Value.DayNumber,
        DateTimeValue dt => dt.Value.Ticks / (double)TimeSpan.TicksPerDay,
        PeriodValue p => p.Start.DayNumber,
        _ => double.NaN,
    };

    public static string Key(Value value) => value switch
    {
        DateValue d => d.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeValue dt => dt.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        _ => ValueText.ToText(value),
    };

    /// <summary>A value as shown in tooltips and labels.</summary>
    public static string Show(Value value) => value switch
    {
        NumberValue n => Format.Number(n.Value),
        UncertainValue u when Uncertainty.Rounded(u) is var (center, error) => $"{Format.Number(center)} ± {Format.Number(error)}",
        FloatValue f => Format.Float(f.Value),
        _ => Key(value),
    };
}

/// <summary>Evaluates a chart into a <see cref="Plot"/>.</summary>
public static class PlotBuilder
{
    public static Plot Build(ChartValue chart)
    {
        var theme = Theme.For(chart);
        var plot = new Plot(chart, theme);
        var data = chart.Table.Data;

        string[] facets = new string[data.RowCount];
        if (chart.Facet is { } facetEncoding)
        {
            var facet = chart.Resolve(facetEncoding, data);
            for (int r = 0; r < data.RowCount; r++)
            {
                facets[r] = Plot.Key(facet.At(r));
            }

            var keys = Enumerable.Range(0, data.RowCount).Select(r => facet.At(r)).Where(v => v is not MissingValue).ToList();
            IEnumerable<Value> ordered = keys.Count > 0 && keys.All(v => Plot.KindOf(v) != ValueKind.Categorical)
                ? keys.OrderBy(Plot.ToDouble)
                : keys;
            plot.Facets.AddRange(ordered.Select(Plot.Key).Distinct());
        }
        else
        {
            Array.Fill(facets, "");
        }

        if (chart.Frames is { } framesBy && data.Schema.IndexOf(framesBy) >= 0)
        {
            var values = data.Column(framesBy);
            var present = values.Where(v => v is not MissingValue).ToList();
            IEnumerable<Value> ordered = present.Count > 0 && present.All(v => Plot.KindOf(v) != ValueKind.Categorical)
                ? present.OrderBy(Plot.ToDouble)
                : present;
            plot.Frames.AddRange(ordered.Select(ValueText.ToText).Distinct());
            plot.RowFrames = [.. values.Select(v => v is MissingValue ? -1 : plot.Frames.IndexOf(ValueText.ToText(v)))];
        }

        var layers = chart.Layers.IsEmpty ? [DefaultLayer(chart, data)] : ExpandPluginMarks(chart, data, facets);
        plot.Panel = layers.Any(l => l.Panel);
        plot.Square = layers.Any(l => l.Panel && l.Square);
        var seriesValues = new List<Value>();
        var missing = new HashSet<int>();
        var resolved = new List<(LayerValue Layer, Dictionary<string, ResolvedEncoding> Encodings)>();
        var ownData = new Dictionary<LayerValue, TableData>(ReferenceEqualityComparer.Instance);
        // A layer without color: takes the series colour of the layer that has one, so
        // line(color: region) + points() draws each region's points in its line's colour.
        var shared = chart.Get("color") is null
            ? layers.Select(l => l.Get("color")).FirstOrDefault(e => e is not null && !(e.Expr is StringExpr))
            : null;
        foreach (var layer in layers)
        {
            var encodings = new Dictionary<string, ResolvedEncoding>();
            var layerData = layer.Data?.Data ?? data;
            if (layer.Data is not null)
            {
                ownData[layer] = layerData;
            }

            foreach (string channel in new[] { "x", "y", "color", "size", "label", "fill", "ymin", "ymax", "stack", "x2", "y2", "width", "height", "group", "dx", "dy", "opacity" })
            {
                // A rule is placed only by its own x or y; it does not take the chart's. A layer with a table of its own
                // (from a plugin mark) takes nothing from the chart.
                var encoding = layer.Data is not null || (layer.Mark == Mark.Rule && channel is "x" or "y") ? layer.Get(channel) : chart.Get(channel, layer);
                if (encoding is null && channel == "color" && layer.Data is null && layer.Mark is not (Mark.Rule or Mark.Heat or Mark.Text))
                {
                    encoding = shared;
                }

                if (encoding is not null)
                {
                    encodings[channel] = chart.Resolve(encoding, layerData);
                }
            }

            resolved.Add((layer, encodings));
            if (encodings.TryGetValue("color", out var color) && !color.IsConstant && layer.Mark != Mark.Rule)
            {
                seriesValues.AddRange(color.Rows!.Where(v => v is not MissingValue && Plot.KindOf(v) != ValueKind.Numeric));
                plot.SeriesTitle ??= color.Title;
            }
        }

        // Series in order of first appearance; dates and numbers in their own order.
        IEnumerable<Value> seriesOrder = seriesValues.Count > 0 && seriesValues.All(v => Plot.KindOf(v) == ValueKind.Temporal)
            ? seriesValues.OrderBy(Plot.ToDouble)
            : seriesValues;
        plot.Series.AddRange(seriesOrder.Select(Plot.Key).Distinct());

        // Value kinds of x and y decide the scales.
        var xKinds = new HashSet<ValueKind>();
        var yKinds = new HashSet<ValueKind>();
        foreach (var (layer, enc) in resolved)
        {
            if (layer.Mark == Mark.Rule)
            {
                continue;
            }

            foreach (string channel in new[] { "x", "x2" })
            {
                if (enc.TryGetValue(channel, out var x))
                {
                    Collect(x, xKinds);
                }
            }

            foreach (string channel in new[] { "y", "y2" })
            {
                if (enc.TryGetValue(channel, out var y))
                {
                    Collect(y, yKinds);
                }
            }
        }

        bool anyBars = resolved.Any(r => r.Layer.Mark == Mark.Bars);
        bool anyHeat = resolved.Any(r => r.Layer.Mark == Mark.Heat);
        bool yBand = yKinds.Contains(ValueKind.Categorical) || anyHeat;
        bool xBand = xKinds.Contains(ValueKind.Categorical) || anyHeat || (anyBars && !yBand);
        bool horizontal = anyBars && yBand && !xBand;
        if (xBand && yBand && anyBars)
        {
            throw Error(chart, "bars need a number on one axis, but both x and y are categories");
        }

        CheckMixed(chart, xKinds, "x");
        CheckMixed(chart, yKinds, "y");

        if (plot.Panel)
        {
            xBand = yBand = horizontal = false;
            xKinds.Clear();
            yKinds.Clear();
        }

        plot.X.Kind = xBand ? ScaleKind.Band : xKinds.Contains(ValueKind.Temporal) ? ScaleKind.Time : chart.XScale == "log" ? ScaleKind.Log : ScaleKind.Linear;
        plot.Y.Kind = yBand ? ScaleKind.Band : yKinds.Contains(ValueKind.Temporal) ? ScaleKind.Time : chart.YScale == "log" ? ScaleKind.Log : ScaleKind.Linear;

        // Band categories: first appearance, or sorted for dates, periods and numbers.
        foreach (var (scale, channel) in new[] { (plot.X, "x"), (plot.Y, "y") })
        {
            if (!scale.IsBand)
            {
                continue;
            }

            var values = resolved.Where(r => r.Layer.Mark != Mark.Rule && r.Encodings.ContainsKey(channel))
                .SelectMany(r => r.Encodings[channel] is { IsConstant: true } c ? [c.Constant!] : r.Encodings[channel].Rows!)
                .Where(v => v is not MissingValue)
                .ToList();
            IEnumerable<Value> ordered = values.Count > 0 && values.All(v => Plot.KindOf(v) != ValueKind.Categorical)
                ? values.OrderBy(Plot.ToDouble)
                : values;
            scale.Categories.AddRange(ordered.Select(Plot.Key).Distinct());
        }

        ColorRangeFor(plot, resolved);

        foreach (var (layer, enc) in resolved)
        {
            var built = ownData.TryGetValue(layer, out var own)
                ? BuildLayer(plot, layer, enc, FacetsOf(own), [], horizontal, own.RowCount, null)
                : BuildLayer(plot, layer, enc, facets, missing, horizontal, data.RowCount, plot.RowFrames);
            built.OwnTable = own is not null;
            plot.Layers.Add(built);

            // values with an error margin get error bars, as if errorbar() had been added
            bool fits = built.Mark is Mark.Points or Mark.Line || (built.Mark == Mark.Bars && !built.Horizontal && !built.HasSeries);
            var uncertain = built.Data.Where(d => d.Y is UncertainValue).ToList();
            if (fits && uncertain.Count > 0)
            {
                plot.Layers.Add(new PlotLayer(Mark.ErrorBar, uncertain) { Color = built.Color });
            }
        }

        plot.MissingRows = missing.Count;
        plot.X.Title = chart.XLabel ?? TitleOf(resolved, "x", horizontal);
        plot.Y.Title = chart.YLabel ?? TitleOf(resolved, "y", horizontal);
        if (plot.Panel)
        {
            plot.X.Title = plot.Y.Title = "";
            plot.X.Min = plot.Y.Min = 0;
            plot.X.Max = plot.Y.Max = 1;
            return plot;
        }

        Domains(plot, anyBars || resolved.Any(r => r.Layer.Mark == Mark.Area));
        if (chart.Style is { } style)
        {
            Ticks.Relabel(plot.X, style.XFormat, style.XPrefix, style.XSuffix, style.XPlaces);
            Ticks.Relabel(plot.Y, style.YFormat, style.YPrefix, style.YSuffix, style.YPlaces);
        }

        return plot;
    }

    /// <summary>The facet of each row of a plugin layer's own table: its facet column, or every facet.</summary>
    private static string[] FacetsOf(TableData data)
    {
        if (data.Schema.IndexOf("facet") is int index and >= 0)
        {
            return [.. data.Column(index).Select(v => v is MissingValue ? "" : Plot.Key(v))];
        }

        var every = new string[data.RowCount];
        Array.Fill(every, Datum.EveryFacet);
        return every;
    }

    /// <summary>
    /// The chart's layers with each plugin mark replaced by the layers its plugin makes from the layer's rows: one
    /// column per channel the mark reads, named after the channel, and a facet column when the chart has facets.
    /// </summary>
    private static ImmutableArray<LayerValue> ExpandPluginMarks(ChartValue chart, TableData data, string[] facets)
    {
        if (!chart.Layers.Any(l => l.Mark == Mark.Plugin))
        {
            return chart.Layers;
        }

        var result = ImmutableArray.CreateBuilder<LayerValue>();
        foreach (var layer in chart.Layers)
        {
            if (layer.Plugin is not { } mark)
            {
                result.Add(layer);
                continue;
            }

            var names = new List<string>();
            var columns = new List<Value[]>();
            var titles = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string declared in mark.Channels)
            {
                string channel = declared.TrimEnd('?');
                if (chart.Get(channel, layer) is not { } encoding)
                {
                    if (declared.EndsWith('?'))
                    {
                        continue;
                    }

                    throw SinewException.Runtime($"{layer.MarkName}() needs {channel}:, in chart(…) or in the layer", SpanOf(layer),
                        $"write: chart(t, {channel}: …) + {layer.MarkName}()");
                }

                var resolved = chart.Resolve(encoding, data);
                names.Add(channel);
                columns.Add(resolved.IsConstant ? Enumerable.Repeat(resolved.Constant!, data.RowCount).ToArray() : resolved.Rows!);
                titles[channel] = resolved.Title;
            }

            if (chart.Facet is not null)
            {
                names.Add("facet");
                columns.Add([.. facets.Select(f => (Value)new TextValue(f))]);
            }

            var rows = TableData.FromColumns(names, columns, chart.Table.Data.Sources, rowCount: data.RowCount);
            foreach (var expanded in mark.Expand(rows, layer.Options ?? new RecordValue([]), chart.Table.Engine.Interpreter.Globals, layer.Span))
            {
                // the layers' axes and legends are titled after the columns the person chose: y2 after y, and a
                // column named after a channel after that channel
                result.Add(expanded with
                {
                    Encodings = [.. expanded.Encodings.Select(e => e.Label is null && e.Expr is NameExpr name
                        && (titles.TryGetValue(e.Channel.TrimEnd('2'), out var title) || titles.TryGetValue(name.Name, out title))
                        ? e with { Label = title }
                        : e)],
                });
            }
        }

        return result.ToImmutable();
    }

    private static string TitleOf(List<(LayerValue Layer, Dictionary<string, ResolvedEncoding> Encodings)> resolved, string channel, bool horizontal)
    {
        // the chart's own layers name the axes before the layers plugin marks make
        foreach (var (layer, enc) in resolved.OrderBy(r => r.Layer.Data is null ? 0 : 1))
        {
            if (layer.Mark != Mark.Rule && enc.TryGetValue(channel, out var e) && !e.IsConstant)
            {
                // a column in zl is titled "total (zl)"
                var unit = e.Rows?.Select(v => v is UncertainValue u ? u.Center : v).OfType<NumberValue>().FirstOrDefault()?.Unit;
                return unit is not null ? $"{e.Title} ({unit.Name})" : e.Title;
            }
        }

        return "";
    }

    private static LayerValue DefaultLayer(ChartValue chart, TableData data)
    {
        var x = chart.Get("x") is { } xe ? chart.Resolve(xe, data) : null;
        var y = chart.Get("y") is { } ye ? chart.Resolve(ye, data) : null;
        static ValueKind Kind(ResolvedEncoding? e) => e is null ? ValueKind.Numeric
            : e.IsConstant ? Plot.KindOf(e.Constant!)
            : e.Rows!.FirstOrDefault(v => v is not MissingValue) is { } v ? Plot.KindOf(v) : ValueKind.Numeric;

        var mark = (Kind(x), Kind(y)) switch
        {
            (ValueKind.Temporal, ValueKind.Numeric) => Mark.Line,
            (ValueKind.Categorical, _) or (_, ValueKind.Categorical) => Mark.Bars,
            _ => Mark.Points,
        };
        return new LayerValue(mark, [], default);
    }

    private static void Collect(ResolvedEncoding encoding, HashSet<ValueKind> kinds)
    {
        if (encoding.IsConstant)
        {
            kinds.Add(Plot.KindOf(encoding.Constant!));
            return;
        }

        foreach (var value in encoding.Rows!)
        {
            if (value is not MissingValue)
            {
                kinds.Add(Plot.KindOf(value));
            }
        }
    }

    private static void CheckMixed(ChartValue chart, HashSet<ValueKind> kinds, string channel)
    {
        if (kinds.Count > 1 && kinds.Contains(ValueKind.Numeric) && kinds.Contains(ValueKind.Temporal))
        {
            throw Error(chart, $"the {channel} axis mixes numbers and dates");
        }
    }

    private static SinewException Error(ChartValue chart, string message)
        => SinewException.Runtime(message, chart.Layers.IsEmpty ? null : SpanOf(chart.Layers[0]));

    private static TextSpan? SpanOf(LayerValue layer) => layer.Span.Source is null ? null : layer.Span;

    private static void ColorRangeFor(Plot plot, List<(LayerValue Layer, Dictionary<string, ResolvedEncoding> Encodings)> resolved)
    {
        var numbers = new List<double>();
        foreach (var (layer, enc) in resolved)
        {
            foreach (string channel in new[] { "color", "fill" })
            {
                if (enc.TryGetValue(channel, out var e) && !e.IsConstant && (channel == "fill" || layer.Mark != Mark.Rule))
                {
                    var values = e.Rows!.Where(v => v is NumberValue or FloatValue).Select(Plot.ToDouble).ToList();
                    if (values.Count > 0 && (channel == "fill" || e.Rows!.All(v => v is NumberValue or FloatValue or MissingValue)))
                    {
                        numbers.AddRange(values);
                        plot.ColorTitle ??= e.Title;
                    }
                }
            }
        }

        if (numbers.Count > 0)
        {
            plot.ColorRange = (numbers.Min(), numbers.Max());
        }

        var sizes = resolved.Where(r => r.Encodings.ContainsKey("size") && !r.Encodings["size"].IsConstant)
            .SelectMany(r => r.Encodings["size"].Rows!.Where(v => v is NumberValue or FloatValue).Select(Plot.ToDouble))
            .ToList();
        if (sizes.Count > 0)
        {
            plot.SizeRange = (sizes.Min(), sizes.Max());
        }
    }

    private static PlotLayer BuildLayer(Plot plot, LayerValue layer, Dictionary<string, ResolvedEncoding> enc, string[] facets, HashSet<int> missing, bool horizontal, int rows, int[]? frames)
    {
        bool stacked = enc.TryGetValue("stack", out var stack) && stack.IsConstant && stack.Constant is BoolValue { Value: true };
        Rgb? constantColor = null;
        if (enc.TryGetValue("color", out var colorEnc) && colorEnc.IsConstant)
        {
            if (colorEnc.Constant is not TextValue name || !plot.Theme.TryNamedColor(name.Value, out var named))
            {
                throw SinewException.Runtime(
                    $"unknown color {ValueText.Repr(colorEnc.Constant!)}",
                    SpanOf(layer),
                    "give a column, a colour name (" + string.Join(", ", Theme.ColorNames.Take(9)) + ") or \"#rrggbb\"");
            }

            constantColor = named;
        }

        var result = new PlotLayer(layer.Mark, []) { Stacked = stacked, Color = constantColor, Horizontal = layer.Mark == Mark.Bars && horizontal };

        if (layer.Mark == Mark.Rule)
        {
            enc.TryGetValue("label", out var label);
            foreach (var (channel, vertical, scale) in new[] { ("x", true, plot.X), ("y", false, plot.Y) })
            {
                if (!enc.TryGetValue(channel, out var position))
                {
                    continue;
                }

                var values = position.IsConstant ? [position.Constant!] : position.Rows!.Where(v => v is not MissingValue).Distinct().ToArray();
                foreach (var value in values)
                {
                    double d = scale.IsBand ? scale.Categories.IndexOf(Plot.Key(value)) : Plot.ToDouble(value);
                    if (double.IsNaN(d) || d < 0 && scale.IsBand)
                    {
                        throw SinewException.Runtime($"rule {channel}: {ValueText.Repr(value)} is not on the {channel} axis", SpanOf(layer));
                    }

                    string? text = label is null ? null : label.IsConstant ? ValueText.ToText(label.Constant!) : null;
                    result.Rules.Add((vertical, d, value, text));
                }
            }

            return result;
        }

        enc.TryGetValue("x", out var x);
        enc.TryGetValue("y", out var y);
        enc.TryGetValue("size", out var size);
        enc.TryGetValue("fill", out var fill);
        enc.TryGetValue("label", out var labelEnc);
        enc.TryGetValue("ymin", out var low);
        enc.TryGetValue("ymax", out var high);
        enc.TryGetValue("x2", out var x2);
        enc.TryGetValue("y2", out var y2);
        enc.TryGetValue("width", out var widthEnc);
        enc.TryGetValue("height", out var heightEnc);
        enc.TryGetValue("group", out var group);
        enc.TryGetValue("dx", out var dx);
        enc.TryGetValue("dy", out var dy);
        enc.TryGetValue("opacity", out var opacity);

        if (x is null || (y is null && layer.Mark != Mark.ErrorBar))
        {
            string missingChannel = x is null ? "x" : "y";
            throw SinewException.Runtime(
                $"{layer.MarkName}() needs {missingChannel}:, in chart(…) or in the layer",
                SpanOf(layer),
                "write: chart(t, x: month, y: total) + " + layer.MarkName + "()");
        }

        if (layer.Mark == Mark.ErrorBar && (low is null || high is null))
        {
            throw SinewException.Runtime("errorbar() needs ymin: and ymax:", SpanOf(layer));
        }

        bool colorIsSeries = colorEnc is { IsConstant: false } && plot.Series.Count > 0;
        bool colorIsNumber = colorEnc is { IsConstant: false } && !colorIsSeries && plot.ColorRange is not null;
        string[] tipChannels = ["x", "y", "color", "size", "fill", "label", "ymin", "ymax"];
        for (int r = 0; r < rows; r++)
        {
            var xv = x.At(r);
            var yv = y?.At(r) ?? MissingValue.Instance;
            if (xv is MissingValue || (y is not null && yv is MissingValue) || (layer.Mark == Mark.Heat && fill?.At(r) is MissingValue))
            {
                missing.Add(r);
                continue;
            }

            string series = colorIsSeries ? Plot.Key(colorEnc!.At(r)) : "";
            if (colorIsSeries && colorEnc!.At(r) is MissingValue)
            {
                missing.Add(r);
                continue;
            }

            var tip = new List<string>();
            foreach (string channel in tipChannels)
            {
                if (enc.TryGetValue(channel, out var e) && !e.IsConstant && !tip.Any(t => t.StartsWith(e.Title + ": ", StringComparison.Ordinal)))
                {
                    tip.Add($"{e.Title}: {Plot.Show(e.At(r))}");
                }
            }

            double? Num(ResolvedEncoding? e) => e is null ? null : e.At(r) is var v && v is NumberValue or FloatValue ? Plot.ToDouble(v) : null;

            var datum = new Datum
            {
                Row = r,
                X = xv,
                Y = yv,
                // on a category axis, dx and dy move a row within its band (in shares of the band), as violins need
                Xd = Position(plot.X, xv) + (plot.X.IsBand ? Num(dx) ?? 0 : 0),
                Yd = y is null ? 0 : Position(plot.Y, yv) + (plot.Y.IsBand ? Num(dy) ?? 0 : 0),
                Low = Num(low) ?? (yv is UncertainValue below ? (double)(below.Center.Value - below.Error) : null),
                High = Num(high) ?? (yv is UncertainValue above ? (double)(above.Center.Value + above.Error) : null),
                Series = series,
                SeriesIndex = colorIsSeries ? Math.Min(plot.Series.IndexOf(series), plot.Theme.Series.Count) : -1,
                Size = Num(size),
                Fill = Num(fill),
                FillValue = fill?.At(r),
                ColorValue = colorIsNumber ? Num(colorEnc) : null,
                Label = labelEnc is null ? null : Plot.Show(labelEnc.At(r)),
                Facet = facets[r],
                Frame = frames?[r] ?? -1,
                Tip = string.Join("\n", tip),
                X2d = x2?.At(r) is { } x2v && x2v is not MissingValue ? Position(plot.X, x2v) : null,
                Y2d = y2?.At(r) is { } y2v && y2v is not MissingValue ? Position(plot.Y, y2v) : null,
                Width = Num(widthEnc),
                Height = Num(heightEnc),
                Group = group is null ? "" : Plot.Key(group.At(r)),
                Opacity = Num(opacity) is double o ? Math.Clamp(o, 0, 1) : null,
            };

            if (plot.Y.Kind == ScaleKind.Log && !plot.Y.IsBand && datum.Yd <= 0 || plot.X.Kind == ScaleKind.Log && datum.Xd <= 0)
            {
                throw SinewException.Runtime("a log scale needs values above zero", SpanOf(layer),
                    $"row {r + 1} has {Plot.Show(datum.Yd <= 0 ? yv : xv)}");
            }

            result.Data.Add(datum);
        }

        if (layer.Mark is Mark.Bars or Mark.Area)
        {
            Stack(result);
        }

        return result;
    }

    private static double Position(Scale scale, Value value) => scale.IsBand ? scale.Categories.IndexOf(Plot.Key(value)) : Plot.ToDouble(value);

    /// <summary>Stacks or dodges bars and stacks areas, per facet and position along the category axis.</summary>
    private static void Stack(PlotLayer layer)
    {
        // A stacked area needs every series at every x: a series with no row there counts as zero.
        if (layer.Mark == Mark.Area && layer.Stacked)
        {
            var series = layer.Data.Select(d => (d.SeriesIndex, d.Series)).Distinct().ToList();
            foreach (var facet in layer.Data.GroupBy(d => (d.Facet, d.Frame)).ToList())
            {
                foreach (var at in facet.GroupBy(d => d.Xd).ToList())
                {
                    foreach (var (index, name) in series.Where(s => !at.Any(d => d.SeriesIndex == s.SeriesIndex)))
                    {
                        var first = at.First();
                        layer.Data.Add(new Datum
                        {
                            Row = -1,
                            X = first.X,
                            Y = new NumberValue(0),
                            Xd = first.Xd,
                            Yd = 0,
                            Series = name,
                            SeriesIndex = index,
                            Facet = facet.Key.Facet,
                            Frame = facet.Key.Frame,
                        });
                    }
                }
            }
        }

        foreach (var group in layer.Data.GroupBy(d => (d.Facet, d.Frame, layer.Horizontal ? d.Yd : d.Xd)))
        {
            var items = group.OrderBy(d => d.SeriesIndex).ToList();
            if (layer.Stacked)
            {
                double positive = 0, negative = 0;
                foreach (var d in items)
                {
                    double v = layer.Horizontal ? d.Xd : d.Yd;
                    double start = v >= 0 ? positive : negative;
                    d.Base = start;
                    if (layer.Horizontal)
                    {
                        d.Xd = start + v;
                    }
                    else
                    {
                        d.Yd = start + v;
                    }

                    if (v >= 0)
                    {
                        positive += v;
                    }
                    else
                    {
                        negative += v;
                    }
                }
            }
            else if (layer.Mark == Mark.Bars && layer.HasSeries)
            {
                var slots = items.Select(d => d.SeriesIndex).Distinct().ToList();
                foreach (var d in items)
                {
                    d.Slot = slots.IndexOf(d.SeriesIndex);
                    d.Slots = slots.Count;
                }
            }
        }
    }

    /// <summary>Sets the domains and ticks of continuous scales.</summary>
    private static void Domains(Plot plot, bool zeroBaseline)
    {
        foreach (var (scale, isX) in new[] { (plot.X, true), (plot.Y, false) })
        {
            if (scale.IsBand)
            {
                for (int i = 0; i < scale.Categories.Count; i++)
                {
                    scale.Ticks.Add((i, scale.Categories[i]));
                }

                continue;
            }

            var values = new List<double>();
            bool valueAxis = false;
            foreach (var layer in plot.Layers)
            {
                foreach (var d in layer.Data)
                {
                    values.Add(isX ? d.Xd : d.Yd);
                    if (layer.Mark is Mark.Bars or Mark.Area && isX == layer.Horizontal)
                    {
                        values.Add(d.Base);
                        valueAxis = true;
                    }

                    if (!isX && d.Low is double lo)
                    {
                        values.Add(lo);
                    }

                    if (!isX && d.High is double hi)
                    {
                        values.Add(hi);
                    }

                    if ((isX ? d.X2d : d.Y2d) is double far)
                    {
                        values.Add(far);
                    }
                }

                values.AddRange(layer.Rules.Where(r => r.Vertical == isX).Select(r => r.Position));
            }

            values.RemoveAll(double.IsNaN);
            if (scale.Kind == ScaleKind.Log)
            {
                // a log axis has no zero: bars and areas start at its bottom instead
                values.RemoveAll(v => v <= 0 || double.IsInfinity(v));
            }

            if (zeroBaseline && valueAxis && scale.Kind == ScaleKind.Linear)
            {
                values.Add(0);
            }

            if (values.Count == 0)
            {
                values.Add(0);
                values.Add(1);
            }

            double min = values.Min(), max = values.Max();
            var temporal = plot.Layers.SelectMany(l => l.Data).Select(d => isX ? d.X : d.Y).FirstOrDefault(v => v is PeriodValue or DateValue or DateTimeValue);
            switch (scale.Kind)
            {
                case ScaleKind.Time:
                    scale.Period = plot.Layers.SelectMany(l => l.Data).Select(d => isX ? d.X : d.Y).All(v => v is PeriodValue)
                        ? (temporal as PeriodValue)?.Kind
                        : null;
                    Ticks.Time(scale, min, max, temporal is DateTimeValue);
                    break;
                case ScaleKind.Log:
                    Ticks.Log(scale, min, max);
                    break;
                default:
                    Ticks.Linear(scale, min, max, isX ? plot.XTickCount : plot.YTickCount);
                    break;
            }
        }
    }
}
