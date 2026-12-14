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

    /// <summary>Writes <paramref name="value"/> (usually a <see cref="SinewTable"/>) to <paramref name="path"/>.</summary>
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
public sealed record SinewColumn(string Name, string Type);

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
    /// renderers, 2 when it adds a database.
    /// </summary>
    public const int ContractVersion = 2;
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
