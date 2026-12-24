using System.Collections.Immutable;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Engine.Charts;

/// <summary>The kinds of mark a chart layer draws.</summary>
public enum Mark
{
    Line,
    Bars,
    Points,
    Area,
    Rule,
    Text,
    ErrorBar,
    Heat,

    /// <summary>Pie slices; made by <c>show … as pie</c>.</summary>
    Arc,

    /// <summary>Hexagonal bins; made by <c>show … as hexbin</c>.</summary>
    Hex,

    /// <summary>
    /// Rectangles that float: on a category axis centred on the category, <c>width</c> (or <c>height</c>) of the
    /// band wide; on a value axis from <c>x</c> to <c>x2</c> (or <c>y</c> to <c>y2</c>). Made by plugin marks.
    /// </summary>
    Rect,

    /// <summary>Filled polygons, one per <c>group</c>, through the rows' x and y in order. Made by plugin marks.</summary>
    Shape,

    /// <summary>A mark a plugin adds; it becomes core layers when the chart is drawn.</summary>
    Plugin,
}

/// <summary>
/// A mark a plugin adds, such as a box plot. When a chart is drawn, the plugin gets the layer's rows (one column per
/// channel, plus <c>facet</c>) and returns ordinary layers with tables of their own, which Sinew draws.
/// </summary>
public interface IPluginMark
{
    /// <summary>The mark's name, such as <c>box</c>.</summary>
    string Name { get; }

    /// <summary>The plugin that adds it.</summary>
    string Plugin { get; }

    /// <summary>The channels it reads, such as x and y; a trailing ? marks an optional one.</summary>
    IReadOnlyList<string> Channels { get; }

    /// <summary>Turns the rows into layers to draw.</summary>
    IReadOnlyList<LayerValue> Expand(TableData rows, RecordValue options, Environment env, TextSpan span);
}

/// <summary>
/// How a chart looks beyond the light and dark themes, set by plugins' chart functions. Null fields keep the theme's.
/// Colours are names or #rrggbb codes. Axis formats are number, plain, percent, compact or currency.
/// </summary>
public sealed record ChartStyle
{
    public ImmutableArray<string>? Palette { get; init; }

    public ImmutableArray<string>? Ramp { get; init; }

    public string? Background { get; init; }

    public string? Ink { get; init; }

    public string? Muted { get; init; }

    public string? Grid { get; init; }

    public bool? GridLines { get; init; }

    public string? Font { get; init; }

    /// <summary>top, bottom or none.</summary>
    public string? Legend { get; init; }

    public string? XFormat { get; init; }

    public string? YFormat { get; init; }

    public string? XPrefix { get; init; }

    public string? XSuffix { get; init; }

    public string? YPrefix { get; init; }

    public string? YSuffix { get; init; }

    public int? XPlaces { get; init; }

    public int? YPlaces { get; init; }

    /// <summary>This style with the fields <paramref name="other"/> sets laid over it.</summary>
    public ChartStyle Merge(ChartStyle? other) => other is null ? this : new ChartStyle
    {
        Palette = other.Palette ?? Palette,
        Ramp = other.Ramp ?? Ramp,
        Background = other.Background ?? Background,
        Ink = other.Ink ?? Ink,
        Muted = other.Muted ?? Muted,
        Grid = other.Grid ?? Grid,
        GridLines = other.GridLines ?? GridLines,
        Font = other.Font ?? Font,
        Legend = other.Legend ?? Legend,
        XFormat = other.XFormat ?? XFormat,
        YFormat = other.YFormat ?? YFormat,
        XPrefix = other.XPrefix ?? XPrefix,
        XSuffix = other.XSuffix ?? XSuffix,
        YPrefix = other.YPrefix ?? YPrefix,
        YSuffix = other.YSuffix ?? YSuffix,
        XPlaces = other.XPlaces ?? XPlaces,
        YPlaces = other.YPlaces ?? YPlaces,
    };
}

/// <summary>
/// An encoding as written, such as <c>x: month</c> or <c>color: "gray"</c>. It is evaluated for every row
/// of the chart's table when the chart is drawn; an expression that uses no column is a constant.
/// </summary>
public sealed record Encoding(string Channel, Expr Expr, Environment Env)
{
    /// <summary>The axis or legend title: the column name, or the expression as written.</summary>
    public string Title => Label ?? Expr switch
    {
        NameExpr name => name.Name,
        _ => Expr.Span.Text,
    };

    /// <summary>A title given in place of the column name, as plugin marks do.</summary>
    public string? Label { get; init; }
}

/// <summary>An encoding after evaluation: one value per row, or a single constant.</summary>
public sealed record ResolvedEncoding(string Channel, string Title, Value[]? Rows, Value? Constant)
{
    public bool IsConstant => Rows is null;

    public Value At(int row) => Rows is null ? Constant! : Rows[row];
}

/// <summary>One layer of a chart, such as <c>line(color: region)</c>. Layers become part of a chart with +.</summary>
public sealed record LayerValue(Mark Mark, ImmutableArray<Encoding> Encodings, TextSpan Span) : Value
{
    public override string TypeName => "layer";

    public Encoding? Get(string channel) => Encodings.FirstOrDefault(e => e.Channel == channel);

    public string MarkName => Plugin is { } plugin ? $"{plugin.Plugin}.{plugin.Name}" : Charts.MarkName(Mark);

    /// <summary>A table of the layer's own, as plugin marks make; null for layers drawn from the chart's table.</summary>
    public TableValue? Data { get; init; }

    /// <summary>Drawn on a plain panel from 0 to 1 on both axes, without axes, as treemaps and flows are.</summary>
    public bool Panel { get; init; }

    /// <summary>A panel layer that keeps the panel square, as round marks need.</summary>
    public bool Square { get; init; }

    /// <summary>For <see cref="Mark.Plugin"/>: the plugin's mark.</summary>
    public IPluginMark? Plugin { get; init; }

    /// <summary>For <see cref="Mark.Plugin"/>: the arguments that are not channels, such as <c>method: "loess"</c>.</summary>
    public RecordValue? Options { get; init; }
}

/// <summary>
/// A chart: a table, the encodings every layer shares, the layers, and modifiers such as title and size.
/// Charts are values: they are built, combined and passed around, and drawn only when shown or saved.
/// </summary>
public sealed record ChartValue(TableValue Table, ImmutableArray<Encoding> Encodings, ImmutableArray<LayerValue> Layers) : Value
{
    public override string TypeName => "chart";

    public string? Title { get; init; }

    public string? Subtitle { get; init; }

    public int Width { get; init; } = 640;

    public int Height { get; init; } = 400;

    public string Theme { get; init; } = "light";

    /// <summary>"linear" or "log".</summary>
    public string XScale { get; init; } = "linear";

    public string YScale { get; init; } = "linear";

    public string? XLabel { get; init; }

    public string? YLabel { get; init; }

    public Encoding? Facet { get; init; }

    /// <summary>Columns of small multiples; 0 picks a number from the facet count.</summary>
    public int FacetColumns { get; init; }

    /// <summary>The name of the table the chart was made from, for previews.</summary>
    public string? Source { get; init; }

    /// <summary>How it looks beyond its theme, as plugins' chart functions set it; null for the theme as it is.</summary>
    public ChartStyle? Style { get; init; }

    /// <summary>Rows of the table that stand out; the other rows of layers drawn from the table are muted. Null for none.</summary>
    public ImmutableHashSet<int>? Highlight { get; init; }

    /// <summary>A column of the table to animate by, one frame per value, as a plugin's chart function sets it; null when still.</summary>
    public string? Frames { get; init; }

    /// <summary>How long each frame shows, in seconds.</summary>
    public double FrameSeconds { get; init; } = 1;

    /// <summary>The encoding for <paramref name="channel"/> in <paramref name="layer"/>, falling back to the chart's.</summary>
    public Encoding? Get(string channel, LayerValue? layer = null)
        => layer?.Get(channel) ?? Encodings.FirstOrDefault(e => e.Channel == channel);

    public ChartValue WithLayer(LayerValue layer) => this with { Layers = Layers.Add(layer) };

    /// <summary>Evaluates an encoding against <paramref name="data"/> (the chart's table, or one facet of it).</summary>
    public ResolvedEncoding Resolve(Encoding encoding, TableData data)
    {
        var interpreter = Table.Engine.Interpreter;
        var bound = new Binder(interpreter, encoding.Env, data.Schema).Bind(encoding.Expr);
        if (Binder.IsConstant(bound))
        {
            return new ResolvedEncoding(encoding.Channel, encoding.Title, null, Evaluator.EvaluateConstant(interpreter, bound));
        }

        return new ResolvedEncoding(encoding.Channel, encoding.Title, Evaluator.EvaluateRows(interpreter, bound, Frame.All(data)), null);
    }
}

/// <summary>A name a plugin adds for <c>show … as</c>: it makes the value to show (a chart, a picture, a plugin's value) from the shown one.</summary>
public sealed record PluginShow(string Name, string Description, string Plugin, Func<Value, string?, TextSpan?, Value> Make);
