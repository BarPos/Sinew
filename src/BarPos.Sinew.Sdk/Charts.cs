namespace BarPos.Sinew.Sdk;

/// <summary>
/// A chart as Sinew sends it to plugins that understand contract 4: the table it was made from, the value of each
/// channel for every row, the layers, the modifiers, and the chart drawn as SVG. Plugins built for contract 3 get
/// only the SVG picture.
/// </summary>
/// <param name="Table">The chart's table, every column, one row per row.</param>
/// <param name="Channels">
/// The chart's own encodings evaluated for every row of <paramref name="Table"/>: one column per channel, named after
/// it (x, y, color and so on), and a <c>facet</c> column when the chart has small multiples.
/// </param>
/// <param name="Titles">Each channel's title: the column it was drawn from, or the expression as written.</param>
/// <param name="Layers">The layers, in drawing order.</param>
/// <param name="Picture">The chart drawn as SVG, as <c>save "x.svg"</c> writes it.</param>
public sealed record SinewChart(
    SinewTable Table,
    SinewTable Channels,
    IReadOnlyDictionary<string, string> Titles,
    IReadOnlyList<ChartLayer> Layers,
    SinewPicture Picture)
{
    /// <summary>The title, or null.</summary>
    public string? Title { get; init; }

    /// <summary>The subtitle, or null.</summary>
    public string? Subtitle { get; init; }

    /// <summary>The width in pixels.</summary>
    public int Width { get; init; } = 640;

    /// <summary>The height in pixels.</summary>
    public int Height { get; init; } = 400;

    /// <summary>light or dark.</summary>
    public string Theme { get; init; } = "light";

    /// <summary>The style chart functions gave it, or null.</summary>
    public ChartStyle? Style { get; init; }

    /// <summary>The x scale: <c>linear</c> or <c>log</c>; null when the sinew that sent the chart did not say.</summary>
    public string? XScale { get; init; }

    /// <summary>The y scale: <c>linear</c> or <c>log</c>; null when the sinew that sent the chart did not say.</summary>
    public string? YScale { get; init; }

    /// <summary>The rows (counted from 0) a chart function highlighted, or null when none is.</summary>
    public IReadOnlyList<int>? Highlight { get; init; }

    /// <summary>The column the chart is animated by, one frame per value, or null.</summary>
    public string? Frames { get; init; }
}

/// <summary>A layer of a <see cref="SinewChart"/>.</summary>
/// <param name="Mark">The mark's name, such as <c>line</c>, or <c>charts.box</c> for a plugin's mark.</param>
/// <param name="Rows">
/// The layer's channels evaluated for every row it draws (its own and those it takes from the chart), one column per
/// channel. A layer with a table of its own, such as one a chart function added, has that table's rows.
/// </param>
/// <param name="Options">A plugin mark's other arguments, such as <c>method: "loess"</c>; empty otherwise.</param>
public sealed record ChartLayer(string Mark, SinewTable Rows, IReadOnlyDictionary<string, object?> Options);

/// <summary>
/// How a chart looks beyond the light and dark themes. Every field is optional: null keeps what the theme has.
/// Colours are names such as <c>"blue"</c> or codes such as <c>"#1f77b4"</c>.
/// </summary>
public sealed record ChartStyle
{
    /// <summary>The series colours, in order. Series past the last share the theme's "other" grey.</summary>
    public IReadOnlyList<string>? Palette { get; init; }

    /// <summary>The colours of number scales (heat maps, colour by a number), from least to most.</summary>
    public IReadOnlyList<string>? Ramp { get; init; }

    /// <summary>The background.</summary>
    public string? Background { get; init; }

    /// <summary>The colour of titles and marks' labels.</summary>
    public string? Ink { get; init; }

    /// <summary>The colour of axis labels, legends and notes.</summary>
    public string? Muted { get; init; }

    /// <summary>The colour of gridlines.</summary>
    public string? Grid { get; init; }

    /// <summary>Whether gridlines are drawn.</summary>
    public bool? GridLines { get; init; }

    /// <summary>The font family for SVG and HTML, such as <c>"Georgia, serif"</c>. PNG and terminals keep their own.</summary>
    public string? Font { get; init; }

    /// <summary>Where the legend goes: top (the default), bottom or none.</summary>
    public string? Legend { get; init; }

    /// <summary>How x axis numbers are written: number, plain, percent (0.31 is 31%), compact (1.2K) or currency.</summary>
    public string? XFormat { get; init; }

    /// <summary>How y axis numbers are written, as <see cref="XFormat"/>.</summary>
    public string? YFormat { get; init; }

    /// <summary>Text before x axis numbers, such as <c>"$"</c>.</summary>
    public string? XPrefix { get; init; }

    /// <summary>Text after x axis numbers, such as <c>" zl"</c>.</summary>
    public string? XSuffix { get; init; }

    /// <summary>Text before y axis numbers.</summary>
    public string? YPrefix { get; init; }

    /// <summary>Text after y axis numbers.</summary>
    public string? YSuffix { get; init; }

    /// <summary>Decimal places on the x axis, or null to fit the ticks.</summary>
    public int? XPlaces { get; init; }

    /// <summary>Decimal places on the y axis, or null to fit the ticks.</summary>
    public int? YPlaces { get; init; }
}

/// <summary>What a chart function changes. Null fields leave the chart as it is.</summary>
public sealed record ChartChange
{
    /// <summary>Layers to add on top of the chart's, such as an annotation's text and rule.</summary>
    public IReadOnlyList<MarkLayer>? Layers { get; init; }

    /// <summary>A new title.</summary>
    public string? Title { get; init; }

    /// <summary>A new subtitle.</summary>
    public string? Subtitle { get; init; }

    /// <summary>Style fields to set; they are merged into the chart's style.</summary>
    public ChartStyle? Style { get; init; }

    /// <summary>
    /// Rows of the chart's table to stand out (row numbers from 0, as in <see cref="SinewChart.Table"/>); the
    /// other rows of layers drawn from the chart's table are drawn in muted grey.
    /// </summary>
    public IReadOnlyList<int>? Highlight { get; init; }

    /// <summary>
    /// A column of the chart's table to animate by: the chart is drawn once per value of the column, in order, on
    /// the same axes, and saved SVG and HTML play the frames in a loop. PNG and the terminal show the last frame.
    /// </summary>
    public string? Frames { get; init; }

    /// <summary>How long each frame shows, in seconds, when <see cref="Frames"/> is set; 1 when null.</summary>
    public double? FrameSeconds { get; init; }
}

/// <summary>
/// A function that changes a chart, used as <c>chart(…) + line() | plugin_name.function(…)</c>. Sinew passes the
/// chart and the function's arguments; the function says what to change. Needs plugin contract 4.
/// </summary>
public interface IChartFunction
{
    /// <summary>The name Sinew code calls it by, such as <c>annotate</c>.</summary>
    string Name { get; }

    /// <summary>The parameters after the chart; a trailing '?' marks an optional one.</summary>
    IReadOnlyList<string> Parameters { get; }

    /// <summary>
    /// Says what to change. Throw <see cref="SinewPluginException"/> for a message the person running the script
    /// should read.
    /// </summary>
    ChartChange Change(SinewChart chart, IReadOnlyList<object?> arguments);
}

/// <summary>A chart function made from a delegate, for <see cref="IPluginRegistry.AddChartFunction"/>.</summary>
public sealed class PluginChartFunction(string name, IReadOnlyList<string> parameters, Func<SinewChart, IReadOnlyList<object?>, ChartChange> body) : IChartFunction
{
    /// <inheritdoc/>
    public string Name { get; } = name;

    /// <inheritdoc/>
    public IReadOnlyList<string> Parameters { get; } = parameters;

    /// <inheritdoc/>
    public ChartChange Change(SinewChart chart, IReadOnlyList<object?> arguments) => body(chart, arguments);
}

/// <summary>
/// A name for <c>show … as &lt;name&gt;</c>, such as <c>show sales as treemap</c>. Either a mark of the plugin
/// draws it, with the table's columns picked for its channels, or a function of the plugin makes the value to show
/// from the table (and the shown name). Needs plugin contract 4.
/// </summary>
/// <param name="Name">The name after <c>as</c>.</param>
/// <param name="Description">One line for editors, such as <c>nested rectangles sized by a number</c>.</param>
public sealed record ShowName(string Name, string Description)
{
    /// <summary>The plugin's mark that draws it, such as <c>treemap</c>.</summary>
    public string? Mark { get; init; }

    /// <summary>
    /// For a mark: the channels to fill from the table's columns, in order, as <c>channel:kind</c>. Kinds are
    /// <c>category</c> (text or yes/no), <c>number</c>, <c>date</c> (dates, times and periods) and <c>any</c>; a
    /// trailing ? marks a channel that is left out when no column fits, and a trailing * takes every remaining
    /// column of the kind (for channels such as a treemap's path). Columns are taken left to right, each once.
    /// </summary>
    public IReadOnlyList<string> Channels { get; init; } = [];

    /// <summary>
    /// Instead of a mark: the plugin's function that makes the value to show. It gets the table, and the name the
    /// value was shown by (or null), and may return any value: a picture, one of the plugin's objects, a table.
    /// </summary>
    public string? Function { get; init; }
}
