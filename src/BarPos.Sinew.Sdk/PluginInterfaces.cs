namespace BarPos.Sinew.Sdk;

/// <summary>
/// A Sinew plugin. A plugin is a small console program: its <c>Main</c> calls
/// <see cref="PluginHost.Run(ISinewPlugin, string[])"/>, and sinew starts it and talks to it over standard
/// input and output. Publish it once per platform into <c>bin/&lt;platform&gt;/</c>, for example
/// <c>dotnet publish -c Release -r osx-arm64 -o bin/osx-arm64</c>.
/// </summary>
public interface ISinewPlugin
{
    /// <summary>The name used in <c>use</c> statements, such as <c>pdf_export</c>.</summary>
    string Name { get; }

    /// <summary>Called once when the plugin starts.</summary>
    void Register(IPluginRegistry registry);
}

/// <summary>Where a plugin registers what it provides.</summary>
public interface IPluginRegistry
{
    /// <summary>Adds a reader for a new data source, used as <c>read &lt;format&gt; "source"</c>.</summary>
    void AddReader(IReader reader);

    /// <summary>Adds a function, called from Sinew code as <c>plugin_name.function(…)</c>.</summary>
    void AddFunction(IFunction function);

    /// <summary>Adds an output format, used by <c>save "file.&lt;extension&gt;"</c>.</summary>
    void AddRenderer(IRenderer renderer);

    /// <summary>
    /// Adds a database for <c>read sql</c>: connections that start with one of its schemes, such as
    /// <c>sqlserver://…</c>, are sent to it. Needs plugin contract 2.
    /// </summary>
    void AddDatabase(IDatabase database) => throw new NotSupportedException("this host does not support databases");

    /// <summary>
    /// Adds a presenter for the <see cref="SinewObject"/> values of one kind that the plugin's functions return:
    /// <c>show</c>, <c>save</c> and reports ask it for a picture of the value. Needs plugin contract 3.
    /// </summary>
    void AddPresenter(IPresenter presenter) => throw new NotSupportedException("this host does not support presenters");

    /// <summary>
    /// Adds a chart mark, used as <c>chart(t, x: …, y: …) + plugin_name.mark(…)</c>: the plugin turns the layer's
    /// rows into layers that Sinew draws. Needs plugin contract 3.
    /// </summary>
    void AddMark(IMark mark) => throw new NotSupportedException("this host does not support marks");

    /// <summary>
    /// Adds a function that changes a chart, used as <c>chart(…) + line() | plugin_name.function(…)</c>. Needs plugin
    /// contract 4.
    /// </summary>
    void AddChartFunction(IChartFunction function) => throw new NotSupportedException("this host does not support chart functions");

    /// <summary>Adds a name for <c>show … as &lt;name&gt;</c>. Needs plugin contract 4.</summary>
    void AddShow(ShowName show) => throw new NotSupportedException("this host does not support show names");
}

/// <summary>
/// A chart mark, such as a box plot. When the chart is drawn, Sinew evaluates the channels the mark reads and
/// calls <see cref="Expand"/> with one row per row of the chart's table (one column per channel, named after it,
/// and a <c>facet</c> column when the chart has small multiples). The mark returns ordinary layers, each with a
/// table of its own, and Sinew draws them with its scales, axes, colours, themes, SVG, PNG and terminal output.
/// </summary>
public interface IMark
{
    /// <summary>The name Sinew code calls it by, such as <c>box</c>.</summary>
    string Name { get; }

    /// <summary>
    /// The channels it reads, such as <c>x</c>, <c>y</c> and <c>color?</c>; a trailing ? marks an optional one.
    /// Channels Sinew does not know, such as <c>open</c>, become encodings <c>chart()</c> accepts too.
    /// </summary>
    IReadOnlyList<string> Channels { get; }

    /// <summary>
    /// The layers to draw. Options are the mark's other named arguments, such as <c>method: "loess"</c>.
    /// Throw <see cref="SinewPluginException"/> for a message the person running the script should read.
    /// </summary>
    IReadOnlyList<MarkLayer> Expand(SinewTable rows, IReadOnlyDictionary<string, object?> options);
}

/// <summary>
/// A layer a plugin mark makes: a Sinew mark, a table, and which columns of the table go to which channel.
/// </summary>
/// <param name="Mark">
/// line, points, area, bars, rule, text, errorbar, heat, or two marks only plugins make: <c>rect</c> (floating
/// rectangles: on a category axis centred on the category and <c>width</c> or <c>height</c> of the band wide, a
/// share from 0 to 1; on a value axis from <c>x</c> to <c>x2</c> or <c>y</c> to <c>y2</c>) and <c>shape</c> (a
/// filled polygon through the rows of each <c>group</c>, in order).
/// </param>
/// <param name="Data">The rows to draw. Keep a <c>facet</c> column to draw rows in their small multiple.</param>
/// <param name="Encodings">
/// Channel to column, such as x to <c>region</c>. Besides the usual channels: x2, y2, width, height, group, opacity (0 to 1), and
/// dx and dy, which move a row within its band on a category axis (in shares of the band, as violins need).
/// Axes and legends are titled after the columns the person chose: x and x2 after the mark's x, y and y2 after its y,
/// and so on for other channels.
/// </param>
/// <param name="Constants">Channels with one value for every row, such as color to <c>"gray"</c> or width to 0.8.</param>
/// <param name="Panel">Draw on a plain panel from 0 to 1 on both axes, without axes, as treemaps and flows are.</param>
public sealed record MarkLayer(
    string Mark,
    SinewTable Data,
    IReadOnlyDictionary<string, string> Encodings,
    IReadOnlyDictionary<string, object?>? Constants = null,
    bool Panel = false)
{
    /// <summary>On a panel: keep it square, centred in the chart, as round marks such as sunbursts and radar charts need.</summary>
    public bool Square { get; init; }
}

/// <summary>
/// Presents a plugin's own values (<see cref="SinewObject"/>) in the formats sinew asks for. The formats are
/// <c>terminal</c> and <c>markdown</c> and <c>html</c> (return text), <c>svg</c> and <c>png</c> (return a
/// <see cref="SinewPicture"/>) and <c>sdm</c> (return a <see cref="DocBlock"/>, a list of blocks or a
/// <see cref="SinewDocument"/>, for other plugins such as document writers).
/// </summary>
public interface IPresenter
{
    /// <summary>The <see cref="SinewObject.Kind"/> this presenter handles, such as <c>styled_table</c>.</summary>
    string Kind { get; }

    /// <summary>The formats it can present, such as terminal, html, markdown and sdm.</summary>
    IReadOnlyList<string> Formats { get; }

    /// <summary>Presents <paramref name="value"/> as <paramref name="format"/>. Options come from <c>save … with { … }</c>.</summary>
    object? Present(SinewObject value, string format, IReadOnlyDictionary<string, object?> options);
}

/// <summary>
/// Reads a data source into a table, such as <c>read pdf "invoice.pdf"</c>. The source is the text after the
/// format (a path, a URL or a connection string); relative paths are already resolved to full paths.
/// </summary>
public interface IReader
{
    /// <summary>The word after <c>read</c>, such as <c>pdf</c>.</summary>
    string Format { get; }

    /// <summary>Reads the source. Options are the record after the source: <c>read pdf "a.pdf" with { pages: 2 }</c>.</summary>
    SinewTable Read(string source, IReadOnlyDictionary<string, object?> options);
}

/// <summary>A function callable from Sinew code.</summary>
public interface IFunction
{
    /// <summary>The name Sinew code calls it by.</summary>
    string Name { get; }

    /// <summary>Parameter names; a trailing '?' marks an optional one.</summary>
    IReadOnlyList<string> Parameters { get; }

    /// <summary>
    /// Runs the function. Arguments and the result use the types described in <see cref="SinewTable"/>.
    /// Throw <see cref="SinewPluginException"/> for a message the person running the script should see.
    /// </summary>
    object? Invoke(IReadOnlyList<object?> arguments);
}

/// <summary>
/// A database that <c>read sql</c> can query, such as SQL Server. A script writes
/// <c>read sql db "select …" with { since: @2026-01-01 }</c>; when the connection behind <c>db</c> starts with
/// one of <see cref="Schemes"/> followed by a colon, sinew sends the query here.
/// </summary>
public interface IDatabase
{
    /// <summary>The database's name for messages, such as <c>SQL Server</c>.</summary>
    string Name { get; }

    /// <summary>The connection schemes it handles, lower case and without the colon, such as <c>sqlserver</c> and <c>mssql</c>.</summary>
    IReadOnlyList<string> Schemes { get; }

    /// <summary>
    /// Runs <paramref name="query"/> and returns its rows. <paramref name="connection"/> is the whole connection
    /// text, scheme included, with secrets already filled in: never write it anywhere. Parameters are the record
    /// after <c>with</c>, used in the query as <c>@name</c> (or the form the database expects).
    /// </summary>
    SinewTable Query(string connection, string query, IReadOnlyDictionary<string, object?> parameters);
}

/// <summary>Writes a value to an output format, such as PDF.</summary>
public interface IRenderer
{
    /// <summary>The file extension this renderer handles, without the dot.</summary>
    string Extension { get; }

    /// <summary>
    /// Writes <paramref name="value"/> to <paramref name="path"/>. From plugin contract 3 the value can be any Sinew
    /// value, including a report (a <see cref="SinewDocument"/>), a picture or another plugin's
    /// <see cref="SinewObject"/>; options are the record after <c>save "file" with</c>.
    /// </summary>
    void Render(object? value, string path, IReadOnlyDictionary<string, object?> options);
}

/// <summary>An error with a message for the person running the Sinew script.</summary>
public sealed class SinewPluginException(string message) : Exception(message);

/// <summary>
/// A secret passed from Sinew, such as <c>secret("API_KEY")</c>. Use <see cref="Reveal"/> to read the value
/// where it is needed and never write it anywhere.
/// </summary>
public sealed class SinewSecret(string name, string value)
{
    /// <summary>The secret's name, such as API_KEY.</summary>
    public string Name { get; } = name;

    /// <summary>The value.</summary>
    public string Reveal() => value;

    /// <inheritdoc/>
    public override string ToString() => "****";
}

/// <summary>A column of a <see cref="SinewTable"/>.</summary>
/// <param name="Name">The column name.</param>
/// <param name="Type">number, float, text, bool, date or datetime.</param>
/// <param name="Unit">From contract 3: the unit of a number column, such as <c>zl</c>, or null.</param>
/// <param name="Places">From contract 3: the fixed decimal places of a number column, such as 2 for dec(2), or null.</param>
public sealed record SinewColumn(string Name, string Type, string? Unit = null, int? Places = null);

/// <summary>A number with a unit, such as <c>12.50 zl</c>. Sinew sends these from plugin contract 3; plugins may return them too.</summary>
public sealed record SinewQuantity(decimal Value, string Unit);

/// <summary>
/// A picture: SVG or PNG bytes. Plugin functions return one to draw something; <c>show</c> prints it in
/// terminals that show images, <c>save</c> writes it, and reports embed it. Needs plugin contract 3.
/// </summary>
/// <param name="Mime">image/svg+xml or image/png.</param>
/// <param name="Data">The file's bytes.</param>
/// <param name="Width">The width in pixels (CSS pixels for SVG).</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Alt">A text description for screen readers and terminals without images.</param>
public sealed record SinewPicture(string Mime, byte[] Data, double Width, double Height, string? Alt = null)
{
    /// <summary>The MIME type of SVG pictures.</summary>
    public const string Svg = "image/svg+xml";

    /// <summary>The MIME type of PNG pictures.</summary>
    public const string Png = "image/png";

    /// <summary>An SVG picture from its text.</summary>
    public static SinewPicture FromSvg(string svg, double width, double height, string? alt = null)
        => new(Svg, System.Text.Encoding.UTF8.GetBytes(svg), width, height, alt);
}

/// <summary>
/// A value that belongs to a plugin, such as a styled table: its kind and its data, which is plain Sinew data
/// (records, lists, tables, text, numbers). Sinew keeps it as it is, passes it back when it is given to the
/// plugin's functions, and asks the plugin's <see cref="IPresenter"/> for the kind when it has to be shown or
/// saved. The plugin keeps no state for it. Needs plugin contract 3.
/// </summary>
/// <param name="Kind">The kind, such as <c>styled_table</c>.</param>
/// <param name="Data">The data, as in <see cref="SinewTable"/>.</param>
/// <param name="Plugin">The plugin it belongs to; sinew fills it in.</param>
/// <param name="Document">
/// When sinew passes one plugin's value to another plugin, the value presented as <c>sdm</c> by its own plugin,
/// so that, for example, a document writer can typeset another plugin's table. Null otherwise.
/// </param>
public sealed record SinewObject(string Kind, object? Data, string? Plugin = null, IReadOnlyList<DocBlock>? Document = null);

/// <summary>
/// A table passed between Sinew and a plugin. Cells hold Sinew values as .NET values: <c>decimal</c> (number),
/// <c>double</c> (float), <c>string</c> (text), <c>bool</c>, <c>DateOnly</c> (date), <c>DateTime</c> (datetime) or
/// null (missing). Function arguments and results may also be lists (<c>IReadOnlyList&lt;object?&gt;</c>),
/// records (<c>IReadOnlyDictionary&lt;string, object?&gt;</c>), tables and <see cref="SinewSecret"/>.
/// </summary>
public sealed class SinewTable(IReadOnlyList<SinewColumn> columns, IReadOnlyList<IReadOnlyList<object?>> rows)
{
    /// <summary>The columns, in order.</summary>
    public IReadOnlyList<SinewColumn> Columns { get; } = columns;

    /// <summary>The rows; each has one cell per column.</summary>
    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; } = rows;
}

/// <summary>Information about the SDK a plugin was built against.</summary>
public static class SdkInfo
{
    /// <summary>
    /// The newest plugin contract this SDK knows. sinew refuses plugins that need a newer contract than it knows.
    /// A plugin reports the oldest contract that has everything it registers: 1 for functions, readers and
    /// renderers, 2 when it adds a database, 3 when it adds a presenter or a mark, 4 when it adds a chart function or
    /// a show name. Separately it reports this number, the newest contract it understands, so sinew sends it reports,
    /// pictures, units and other plugins' values (contract 3) and charts as <see cref="SinewChart"/> (contract 4) only
    /// when it can read them.
    /// </summary>
    public const int ContractVersion = 4;
}

/// <summary>A function made from a delegate, for <see cref="IPluginRegistry.AddFunction"/>.</summary>
public sealed class PluginFunction(string name, IReadOnlyList<string> parameters, Func<IReadOnlyList<object?>, object?> body) : IFunction
{
    /// <inheritdoc/>
    public string Name { get; } = name;

    /// <inheritdoc/>
    public IReadOnlyList<string> Parameters { get; } = parameters;

    /// <inheritdoc/>
    public object? Invoke(IReadOnlyList<object?> arguments) => body(arguments);
}
