using System.Collections.Immutable;
using System.Text.Json.Nodes;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Engine.Charts;
using Sinew.Engine.Tables;
using Sinew.Syntax;
using Environment = Sinew.Engine.Environment;

namespace BarPos.Sinew.Runtime;

/// <summary>Plugin contract 4: charts sent to plugins as data, chart functions, and show names from plugins.</summary>
internal static class ChartBridge
{
    /// <summary>Channels a layer can read, in the order they are sent.</summary>
    private static readonly string[] LayerChannels =
        ["x", "y", "color", "size", "label", "fill", "ymin", "ymax", "stack", "x2", "y2", "width", "height", "group", "dx", "dy", "opacity"];

    /// <summary>A chart as a plugin that understands contract 4 gets it.</summary>
    public static SinewChart ToSinew(ChartValue chart, PluginProcess? target, Interpreter interpreter)
    {
        var data = chart.Table.Data;
        var names = new List<string>();
        var columns = new List<Value[]>();
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var encoding in chart.Encodings)
        {
            var resolved = chart.Resolve(encoding, data);
            names.Add(encoding.Channel);
            columns.Add(Rows(resolved, data.RowCount));
            titles[encoding.Channel] = resolved.Title;
        }

        // the axis titles as the chart shows them: labels(x: …, y: …) win over the column names
        if (chart.XLabel is { } xLabel)
        {
            titles["x"] = xLabel;
        }

        if (chart.YLabel is { } yLabel)
        {
            titles["y"] = yLabel;
        }

        if (chart.Facet is { } facet)
        {
            var resolved = chart.Resolve(facet, data);
            names.Add("facet");
            columns.Add(Rows(resolved, data.RowCount));
            titles["facet"] = resolved.Title;
        }

        var layers = new List<ChartLayer>();
        foreach (var layer in chart.Layers)
        {
            var layerData = layer.Data?.Data ?? data;
            var layerNames = new List<string>();
            var layerColumns = new List<Value[]>();
            IEnumerable<string> channels = layer.Plugin is { } mark ? mark.Channels.Select(c => c.TrimEnd('?')) : LayerChannels;
            foreach (string channel in channels)
            {
                var encoding = layer.Data is not null ? layer.Get(channel) : chart.Get(channel, layer);
                if (encoding is null)
                {
                    continue;
                }

                layerNames.Add(channel);
                layerColumns.Add(Rows(chart.Resolve(encoding, layerData), layerData.RowCount));
            }

            var rows = TableData.FromColumns(layerNames, layerColumns, data.Sources, rowCount: layerData.RowCount);
            var options = layer.Options is { } record
                ? record.Fields.ToDictionary(f => f.Key, f => PluginValues.ToClr(f.Value, target, interpreter), StringComparer.Ordinal)
                : new Dictionary<string, object?>();
            layers.Add(new ChartLayer(layer.MarkName, Table(rows), options));
        }

        return new SinewChart(
            Table(data),
            Table(TableData.FromColumns(names, columns, data.Sources, rowCount: data.RowCount)),
            titles,
            layers,
            Documents.ChartPicture(chart))
        {
            Title = chart.Title,
            Subtitle = chart.Subtitle,
            Width = chart.Width,
            Height = chart.Height,
            Theme = chart.Theme,
            Style = chart.Style is { } style ? ToSinew(style) : null,
            XScale = chart.XScale,
            YScale = chart.YScale,
            Highlight = chart.Highlight is { } highlight ? [.. highlight.Order()] : null,
            Frames = chart.Frames,
        };
    }

    private static Value[] Rows(ResolvedEncoding resolved, int count)
        => resolved.IsConstant ? Enumerable.Repeat(resolved.Constant!, count).ToArray() : resolved.Rows!;

    /// <summary>A table as plugins get it, with units and places.</summary>
    private static SinewTable Table(TableData data) => PluginValues.ToTable(data, rich: true);

    /// <summary>A chart with the changes a chart function asked for.</summary>
    public static ChartValue Apply(ChartValue chart, JsonObject change, string plugin, string function, Interpreter interpreter, TextSpan span)
    {
        if (change["layers"] is JsonArray layers)
        {
            foreach (var layer in ReadLayers(layers, plugin, function, interpreter.Globals, span, interpreter))
            {
                chart = chart.WithLayer(layer);
            }
        }

        if ((string?)change["title"] is { } title)
        {
            chart = chart with { Title = title };
        }

        if ((string?)change["subtitle"] is { } subtitle)
        {
            chart = chart with { Subtitle = subtitle };
        }

        if (change["style"] is JsonObject styleJson)
        {
            var style = FromSinew(ChartJson.ReadStyle(styleJson));
            chart = chart with { Style = (chart.Style ?? new global::Sinew.Engine.Charts.ChartStyle()).Merge(style) };
        }

        if (change["highlight"] is JsonArray highlight)
        {
            var rows = highlight.Select(r => (int?)r ?? -1).Where(r => r >= 0 && r < chart.Table.Data.RowCount);
            chart = chart with { Highlight = [.. rows] };
        }

        if ((string?)change["frames"] is { } frames)
        {
            if (chart.Table.Data.Schema.IndexOf(frames) < 0)
            {
                throw SinewException.Runtime($"{plugin}.{function}: the chart's table has no column '{frames}' to animate by", span);
            }

            chart = chart with { Frames = frames, FrameSeconds = Math.Clamp((double?)change["frame_seconds"] ?? 1, 0.05, 60) };
        }

        return chart;
    }

    /// <summary>The layers a plugin returned for a mark or a chart function.</summary>
    public static List<LayerValue> ReadLayers(JsonArray? result, string plugin, string name, Environment env, TextSpan span, Interpreter interpreter)
    {
        var layers = new List<LayerValue>();
        foreach (var node in result ?? [])
        {
            string markName = (string?)node!["mark"] ?? "";
            var mark = MarkOf(markName)
                ?? throw SinewException.Runtime($"{plugin}.{name}: the plugin asked for a mark '{markName}' this sinew does not draw", span, "run sinew update");
            if (PluginProtocol.FromJson(node["data"]) is not SinewTable table)
            {
                throw SinewException.Runtime($"{plugin}.{name}: the plugin returned a layer without rows", span);
            }

            var data = new TableValue(new DataNode(span, PluginValues.ToTableData(table, $"{plugin}.{name}", interpreter)), interpreter.Tables);
            var encodings = ImmutableArray.CreateBuilder<Encoding>();
            foreach (var (channel, column) in node["encodings"] as JsonObject ?? [])
            {
                string columnName = (string?)column ?? "";
                if (!table.Columns.Any(c => c.Name == columnName))
                {
                    throw SinewException.Runtime($"{plugin}.{name}: the plugin drew {channel} from a column '{columnName}' its rows do not have", span);
                }

                encodings.Add(new Encoding(channel, new NameExpr(span, columnName), env));
            }

            foreach (var (channel, constant) in node["constants"] as JsonObject ?? [])
            {
                Expr? expr = PluginProtocol.FromJson(constant) switch
                {
                    string text => new StringExpr(span, [new TextSegment(text)]),
                    bool flag => new BoolExpr(span, flag),
                    long number => new NumberExpr(span, number),
                    double number => new NumberExpr(span, (decimal)number),
                    decimal number => new NumberExpr(span, number),
                    _ => null,
                };
                if (expr is not null && encodings.All(e => e.Channel != channel))
                {
                    encodings.Add(new Encoding(channel, expr, env));
                }
            }

            layers.Add(new LayerValue(mark, encodings.ToImmutable(), span) { Data = data, Panel = (bool?)node["panel"] ?? false, Square = (bool?)node["square"] ?? false });
        }

        return layers;
    }

    private static Mark? MarkOf(string name) => name switch
    {
        "line" => Mark.Line,
        "bars" => Mark.Bars,
        "points" => Mark.Points,
        "area" => Mark.Area,
        "rule" => Mark.Rule,
        "text" => Mark.Text,
        "errorbar" => Mark.ErrorBar,
        "heat" => Mark.Heat,
        "rect" => Mark.Rect,
        "shape" => Mark.Shape,
        _ => null,
    };

    public static BarPos.Sinew.Sdk.ChartStyle ToSinew(global::Sinew.Engine.Charts.ChartStyle style) => new()
    {
        Palette = style.Palette is { } palette ? [.. palette] : null,
        Ramp = style.Ramp is { } ramp ? [.. ramp] : null,
        Background = style.Background,
        Ink = style.Ink,
        Muted = style.Muted,
        Grid = style.Grid,
        GridLines = style.GridLines,
        Font = style.Font,
        Legend = style.Legend,
        XFormat = style.XFormat,
        YFormat = style.YFormat,
        XPrefix = style.XPrefix,
        XSuffix = style.XSuffix,
        YPrefix = style.YPrefix,
        YSuffix = style.YSuffix,
        XPlaces = style.XPlaces,
        YPlaces = style.YPlaces,
    };

    public static global::Sinew.Engine.Charts.ChartStyle FromSinew(BarPos.Sinew.Sdk.ChartStyle style) => new()
    {
        Palette = style.Palette is { } palette ? [.. palette] : null,
        Ramp = style.Ramp is { } ramp ? [.. ramp] : null,
        Background = style.Background,
        Ink = style.Ink,
        Muted = style.Muted,
        Grid = style.Grid,
        GridLines = style.GridLines,
        Font = style.Font,
        Legend = style.Legend,
        XFormat = style.XFormat,
        YFormat = style.YFormat,
        XPrefix = style.XPrefix,
        XSuffix = style.XSuffix,
        YPrefix = style.YPrefix,
        YSuffix = style.YSuffix,
        XPlaces = style.XPlaces,
        YPlaces = style.YPlaces,
    };

    /// <summary>
    /// A show name drawn by a plugin mark: the table's columns picked for the mark's channels by kind, in order, each
    /// column used once.
    /// </summary>
    public static Value ShowWithMark(Value value, string? label, TextSpan? span, string name, IPluginMark mark, IReadOnlyList<string> specs, Interpreter interpreter)
    {
        if (value is not TableValue table)
        {
            throw SinewException.Runtime($"show as {name} needs a table, but this is a {value.TypeName}", span);
        }

        var columns = table.Data.Schema.Columns.ToList();
        var used = new HashSet<string>(StringComparer.Ordinal);
        var encodings = ImmutableArray.CreateBuilder<Encoding>();
        var at = span ?? default;
        for (int index = 0; index < specs.Count; index++)
        {
            string spec = specs[index];
            int colon = spec.IndexOf(':', StringComparison.Ordinal);
            string channel = colon < 0 ? spec : spec[..colon];
            string kind = colon < 0 ? "any" : spec[(colon + 1)..];
            bool optional = kind.EndsWith('?') || channel.EndsWith('?');
            bool many = kind.EndsWith('*');
            channel = channel.TrimEnd('?', '*');
            kind = kind.TrimEnd('?', '*');
            var fits = columns.Where(c => !used.Contains(c.Name) && Fits(c, kind)).ToList();

            // an optional channel leaves a column to the channels after it that need one
            if (optional && fits.Count > 0)
            {
                int needed = specs.Skip(index + 1).Count(s => !s.Contains('?') && KindOf(s) is var k && (k == kind || k == "any"));
                if (fits.Count <= needed)
                {
                    continue;
                }
            }

            if (fits.Count == 0)
            {
                if (optional)
                {
                    continue;
                }

                string what = kind switch
                {
                    "category" => "a text column",
                    "number" => "a number column",
                    "date" => "a date column",
                    _ => "another column",
                };
                throw SinewException.Runtime(
                    $"show as {name} needs {what} for {channel}, but this is a table of {string.Join(", ", columns.Select(c => $"{c.Name} ({c.TypeLabel})"))}",
                    span);
            }

            var taken = many ? fits : [fits[0]];
            foreach (var column in taken)
            {
                used.Add(column.Name);
            }

            Expr expr = many && taken.Count > 1
                ? new ListExpr(at, [.. taken.Select(c => (Expr)new NameExpr(at, c.Name))])
                : new NameExpr(at, taken[0].Name);
            encodings.Add(new Encoding(channel, expr, interpreter.Globals) { Label = many && taken.Count > 1 ? string.Join(" / ", taken.Select(c => c.Name)) : null });
        }

        var layer = new LayerValue(Mark.Plugin, [], at) { Plugin = mark, Options = new RecordValue([]) };
        return new ChartValue(table, encodings.ToImmutable(), [layer]) { Source = label };
    }

    private static string KindOf(string spec) => spec.IndexOf(':', StringComparison.Ordinal) is int colon and >= 0 ? spec[(colon + 1)..].TrimEnd('?', '*') : "any";

    private static bool Fits(ColumnInfo column, string kind) => kind switch
    {
        "category" => column.Type.Kind is ColumnKind.Text or ColumnKind.Bool,
        "number" => column.Type.Kind is ColumnKind.Number or ColumnKind.Float or ColumnKind.Uncertain,
        "date" => column.Type.Kind is ColumnKind.Date or ColumnKind.DateTime or ColumnKind.Period,
        _ => true,
    };
}
