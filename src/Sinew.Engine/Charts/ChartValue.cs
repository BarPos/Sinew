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
}

/// <summary>
/// An encoding as written, such as <c>x: month</c> or <c>color: "gray"</c>. It is evaluated for every row
/// of the chart's table when the chart is drawn; an expression that uses no column is a constant.
/// </summary>
public sealed record Encoding(string Channel, Expr Expr, Environment Env)
{
    /// <summary>The axis or legend title: the column name, or the expression as written.</summary>
    public string Title => Expr switch
    {
        NameExpr name => name.Name,
        _ => Expr.Span.Text,
    };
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

    public string MarkName => Charts.MarkName(Mark);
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
