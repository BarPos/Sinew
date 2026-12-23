using System.Collections.Immutable;
using System.Collections;
using Apache.Arrow;
using Sinew.Engine;
using Sinew.Engine.Input;
using Sinew.Engine.Tables;
using Sinew.Packages;
using Sinew.Render;
using Sinew.Syntax;

namespace BarPos.Sinew.Runtime;

/// <summary>A name bound at the top level of an engine, as <see cref="SinewEngine.Bindings"/> lists it.</summary>
/// <param name="Name">The name.</param>
/// <param name="Type">The kind of value: number, text, bool, date, table, list, record, function, chart and so on.</param>
/// <param name="Unit">For a number with a unit, such as 12 zl, the unit (zl); otherwise null.</param>
/// <param name="Preview">One line of at most 80 characters: the value as the REPL shows it, or a table's size and columns.</param>
/// <param name="Columns">For a table, its columns with their types; otherwise null.</param>
/// <param name="Rows">For a table that has already run, its number of rows; otherwise null.</param>
public sealed record SinewBinding(string Name, string Type, string? Unit, string Preview, IReadOnlyList<SinewBindingColumn>? Columns, long? Rows);

/// <summary>A column of a table binding: its name and its type as Sinew writes it, such as zl, text or date?.</summary>
public sealed record SinewBindingColumn(string Name, string Type);

/// <summary>
/// A database named under [databases] in sinew.toml: its name, what it is (postgres, sqlite or a plugin's scheme,
/// "unknown" while a secret is missing), the connection as written there (secrets stay ${NAME}), the secrets it
/// needs that are not set, and why it cannot be used, or null.
/// </summary>
public sealed record DatabaseInfo(string Name, string Kind, string Connection, IReadOnlyList<string> MissingSecrets, string? Error);

/// <summary>A table or view of a database: its schema (null for SQLite), name, kind ("table" or "view") and columns with the database's type names.</summary>
public sealed record DatabaseTable(string? Schema, string Name, string Kind, IReadOnlyList<SinewBindingColumn> Columns);

/// <summary>Rows kept by <c>read sql … cache</c>: the file, the database and query ("" when kept by an older Sinew), when, how many rows (-1 when unknown) and the size.</summary>
public sealed record CachedQueryInfo(string File, string Database, string Query, DateTime CachedAt, long Rows, long Bytes);

/// <summary>A snapshot kept by <c>sinew run --snapshot</c>: what ran, when, and the inputs it kept.</summary>
/// <param name="Directory">The snapshot's folder; pass it to <c>sinew run --replay</c>.</param>
/// <param name="Script">The script that ran, as it was named.</param>
/// <param name="TakenAt">When it ran; today() and now() return this during a replay.</param>
/// <param name="Arguments">The script's arguments.</param>
/// <param name="Files">The files it read, as the script named them.</param>
/// <param name="Queries">How many read sql queries it sent.</param>
/// <param name="PipedInputs">How many times it read piped input.</param>
/// <param name="Bytes">The size of the snapshot on disk.</param>
public sealed record SnapshotInfo(string Directory, string Script, DateTime TakenAt, IReadOnlyList<string> Arguments, IReadOnlyList<string> Files, int Queries, int PipedInputs, long Bytes);

/// <summary>Options for <see cref="SinewEngine.Create"/>.</summary>
public sealed class SinewOptions
{
    /// <summary>
    /// The folder of a Sinew project (or any folder inside one) whose settings, packages and secrets to use.
    /// Defaults to <see cref="BaseDirectory"/>; the nearest sinew.toml above it is used.
    /// </summary>
    public string? ProjectPath { get; init; }

    /// <summary>The environment whose .env.&lt;name&gt; file is read after .env and .env.local, such as "prod".</summary>
    public string? Environment { get; init; }

    /// <summary>
    /// Whether secret("NAME") may read the OS keychain (macOS Keychain, Windows Credential Manager, Secret Service)
    /// when a name is set neither in the environment nor in .env files. On by default; SINEW_KEYCHAIN=off also turns it off.
    /// </summary>
    public bool UseKeychain { get; init; } = true;

    /// <summary>Secrets for secret("NAME"). They win over environment variables and .env files.</summary>
    public IReadOnlyDictionary<string, string>? Secrets { get; init; }

    /// <summary>
    /// Answers questions asked with ask, confirm, choose and ask secret. Without one, the engine behaves as if
    /// there is no terminal: questions take their defaults.
    /// </summary>
    public IUserInput? UserInput { get; init; }

    /// <summary>Where print and show write. When null, output is captured into <see cref="SinewResult.Output"/>.</summary>
    public TextWriter? Output { get; init; }

    /// <summary>Lets top-level names be bound again, as in the REPL. Programs bind each name once.</summary>
    public bool AllowRebinding { get; init; }

    /// <summary>
    /// Type-check each program before it runs (the default), so unit and type errors stop it before any
    /// data is read. Only the first lines of CSV files are read, for their column names.
    /// </summary>
    public bool CheckTypes { get; init; } = true;

    /// <summary>The script's command-line arguments, as the words after <c>--</c> in <c>sinew run file -- …</c>.</summary>
    public IReadOnlyList<string>? Arguments { get; init; }

    /// <summary>The folder relative file paths are read from. Defaults to the current directory.</summary>
    public string? BaseDirectory { get; init; }

    /// <summary>
    /// Called for each value <c>show</c> draws, after its text is written, so that an editor can draw charts,
    /// pictures and styled tables itself. The text output is unchanged.
    /// </summary>
    public Action<SinewShown>? Shown { get; init; }

    /// <summary>Where readers report what they detected in a file. When null, notes go with the output.</summary>
    public TextWriter? Notes { get; init; }

    /// <summary>The width, in characters, of charts that show draws as text. Defaults to 80.</summary>
    public int TerminalWidth { get; init; } = 80;

    /// <summary>Colour terminal charts with ANSI escape codes.</summary>
    public bool TerminalColor { get; init; }

    /// <summary>
    /// How show draws charts: null or "blocks" as text; "kitty" or "sixel" as images in those terminal
    /// protocols; "auto" as <c>[settings] graphics</c> in sinew.toml says, or else as the terminal's
    /// environment variables suggest. Use an image mode only when the output is a terminal that shows it.
    /// </summary>
    public string? TerminalGraphics { get; init; }

    /// <summary>Answers to questions from the sinew command; embedding programs use <see cref="UserInput"/>.</summary>
    internal UserInput? Input { get; init; }

    /// <summary>Scripted answers to questions, echoed to the output with their prompts. Used by golden tests.</summary>
    internal IReadOnlyList<string>? Answers { get; init; }

    /// <summary>The folder relative paths in save start from. Defaults to <see cref="BaseDirectory"/>. Used by golden tests.</summary>
    internal string? OutputDirectory { get; init; }

    /// <summary>What <c>read csv stdin</c> reads.</summary>
    internal TextReader? Stdin { get; init; }

    /// <summary>The time today() and now() return, and files are read at. Golden tests fix it.</summary>
    internal Func<DateTime>? Clock { get; init; }

    /// <summary>
    /// A folder to record a snapshot into: a copy of every file the run reads, the rows of its queries, piped
    /// input, the arguments and the time (<c>sinew run --snapshot</c>). The folder must not hold one yet.
    /// </summary>
    public string? Snapshot { get; init; }

    /// <summary>
    /// A snapshot folder to replay (<c>sinew run --replay</c>): reads come from its copies, no query is sent,
    /// today() and now() return the time it was taken, and without <see cref="Arguments"/> the run gets its arguments.
    /// </summary>
    public string? Replay { get; init; }

    /// <summary>Run every <c>read sql … cache</c> query again instead of using kept rows (<c>sinew run --refresh</c>).</summary>
    public bool RefreshCache { get; init; }
}

/// <summary>The formats <see cref="SinewEngine.Render"/> can produce.</summary>
public enum OutputFormat
{
    /// <summary>What show prints: a table, a sparkline, or a chart drawn with Unicode characters.</summary>
    Text,

    /// <summary>An SVG document (charts, and tables that show draws as charts).</summary>
    Svg,

    /// <summary>A PNG image at twice the chart's size.</summary>
    Png,

    /// <summary>A self-contained HTML page with the chart and its data.</summary>
    Html,

    /// <summary>A table as CSV.</summary>
    Csv,

    /// <summary>A table as a Markdown table.</summary>
    Markdown,

    /// <summary>A table as an Excel workbook with one sheet.</summary>
    Xlsx,
}

/// <summary>An error from a Sinew program, with its position.</summary>
public sealed class SinewError
{
    internal SinewError(SinewException exception, bool warning = false)
    {
        Message = exception.Message;
        Hint = exception.Hint;
        Kind = warning ? "warning" : exception.Kind.ToString().ToLowerInvariant();
        IsIncompleteInput = exception.IsIncompleteInput;
        Formatted = DiagnosticFormatter.Format(exception, warning ? "warning" : null);
        if (exception.Span is { } span)
        {
            (Line, Column) = span.Source.GetPosition(span.Start);
            SourceName = span.Source.Name;
            Offset = span.Start;
            Length = span.Length;
        }
    }

    /// <summary>How many characters the error points at.</summary>
    internal int Length { get; }

    /// <summary>Where the error points, counted in characters from the start of the source.</summary>
    internal int? Offset { get; }

    /// <summary>"syntax", "type", "runtime", "check", or "warning" for a problem that does not stop the run.</summary>
    public string Kind { get; }

    /// <summary>What went wrong.</summary>
    public string Message { get; }

    /// <summary>A suggested fix, when there is one.</summary>
    public string? Hint { get; }

    /// <summary>The file or input name the error points into.</summary>
    public string? SourceName { get; }

    /// <summary>1-based line, or 0 when the error has no position.</summary>
    public int Line { get; }

    /// <summary>1-based column, or 0 when the error has no position.</summary>
    public int Column { get; }

    /// <summary>True when the input stopped in the middle of an expression or block.</summary>
    public bool IsIncompleteInput { get; }

    /// <summary>The full message with the source line and a caret under the failing token.</summary>
    public string Formatted { get; }

    /// <inheritdoc/>
    public override string ToString() => Formatted;
}

/// <summary>The outcome of running Sinew code.</summary>
public sealed class SinewResult
{
    internal SinewResult(Value? value, string output, SinewError? error, Pictures? pictures = null)
    {
        RawValue = value;
        Output = output;
        Error = error;
        _pictures = pictures;
    }

    private readonly Pictures? _pictures;

    /// <summary>True when the code ran without an error.</summary>
    public bool Success => Error is null;

    /// <summary>Text written by print and show, when no output writer was given.</summary>
    public string Output { get; }

    /// <summary>The error that stopped the run, or null.</summary>
    public SinewError? Error { get; }

    /// <summary>
    /// The value of the last expression, converted to .NET: decimal, double, string, bool, DateOnly,
    /// DateTime, lists, dictionaries, and Arrow record batches for tables.
    /// </summary>
    public object? Value => RawValue is null ? null : ToClr(RawValue);

    /// <summary>True when the script printed its generated --help instead of running.</summary>
    public bool ShowedHelp { get; internal init; }

    /// <summary>The code the script passed to exit(code), or null when it ran to its end.</summary>
    public int? ExitCode { get; internal init; }

    /// <summary>The last value as an Arrow record batch, or null when it is not a table.</summary>
    public RecordBatch? AsTable() => RawValue is TableValue table ? table.Data.Batch : null;

    /// <summary>The value of the last expression as the REPL shows it, or null when there is nothing to show.</summary>
    public string? Display => RawValue is null ? null : _pictures?.Echo(RawValue) ?? ShowRenderer.Echo(RawValue);

    internal Value? RawValue { get; }

    private static object? ToClr(Value value) => value switch
    {
        NumberValue n => n.Value,
        FloatValue f => f.Value,
        TextValue t => t.Value,
        BoolValue b => b.Value,
        DateValue d => d.Value,
        DateTimeValue dt => dt.Value,
        ListValue l => l.Items.Select(ToClr).ToList(),
        RecordValue r => r.Fields.ToDictionary(f => f.Key, f => ToClr(f.Value)),
        NothingValue or MissingValue => null,
        PeriodValue p => p.ToString(),
        TableValue t => t.Data.Batch,
        _ => ValueText.Repr(value),
    };
}

/// <summary>
/// Runs Sinew code from a .NET program. One engine keeps its bindings between runs, like a REPL session.
/// </summary>
public sealed class SinewEngine : IDisposable
{
    private readonly Interpreter _interpreter;

    /// <summary>The interpreter, for tests.</summary>
    internal Interpreter Interpreter => _interpreter;
    private readonly SinewOptions _options;
    private readonly Pictures _pictures;
    private readonly List<PluginProcess> _plugins = [];
    private string? _projectError;

    /// <summary>The project's installed packages, for formats that plugins write.</summary>
    private IReadOnlyList<InstalledPackage> _available = [];

    /// <summary>The packages a script of this project can load with <c>use</c>: their module names and kinds (sinew or plugin).</summary>
    public IReadOnlyList<(string Name, string Kind)> AvailablePackages => [.. _available.Select(p => (p.ModuleName, p.Kind))];

    private SinewEngine(SinewOptions options)
    {
        _options = options;
        _interpreter = new Interpreter(options.Output ?? TextWriter.Null)
        {
            AllowRebinding = options.AllowRebinding,
            Preview = ShowRenderer.Render,
            Arguments = options.Arguments ?? [],
            Input = options.Input ?? (options.UserInput is { } userInput ? new UserInputAdapter(userInput)
                : options.Answers is { } answers && options.Output is { } echo ? new ScriptedInput(answers, echo)
                : global::Sinew.Engine.Input.UserInput.None),
        };
        _pictures = new Pictures(_interpreter)
        {
            Width = options.TerminalWidth,
            Color = options.TerminalColor,
            Graphics = global::Sinew.Render.Terminal.TerminalGraphics.Parse(options.TerminalGraphics ?? "blocks", System.Environment.GetEnvironmentVariable)
                ?? throw new ArgumentException($"unknown graphics mode '{options.TerminalGraphics}'; use auto, blocks, kitty or sixel", nameof(options)),
        };
        _interpreter.Pictures = _pictures;
        if (options.Shown is { } onShown)
        {
            _pictures.Shown = shown => onShown(new SinewShown(shown));
        }

        _interpreter.Tables.BaseDirectory = options.BaseDirectory ?? Directory.GetCurrentDirectory();
        _interpreter.Tables.Stdin = options.Stdin;
        _interpreter.Tables.OutputDirectory = options.OutputDirectory;
        if (options.Clock is { } clock)
        {
            _interpreter.Clock = clock;
        }

        UseProject(options.ProjectPath ?? _interpreter.Tables.BaseDirectory);
        _interpreter.QueryCache = new global::Sinew.Engine.Snapshots.QueryCache(
            Path.Combine(Workspace?.SinewDirectory ?? Path.Combine(_interpreter.Tables.BaseDirectory, ".sinew"), "cache", "sql"))
        {
            Refresh = options.RefreshCache,
        };
        if (options.Replay is { } replay)
        {
            if (options.Snapshot is not null)
            {
                throw new ArgumentException("a run can take a snapshot or replay one, not both", nameof(options));
            }

            var store = global::Sinew.Engine.Snapshots.InputStore.Open(Path.GetFullPath(replay, _interpreter.Tables.BaseDirectory));
            _interpreter.Inputs = store;
            _interpreter.Clock = () => store.TakenAt;
            _interpreter.Tables.Stdin ??= TextReader.Null; // piped input comes from the snapshot
            if (options.Arguments is null or { Count: 0 })
            {
                _interpreter.Arguments = store.Arguments;
            }
        }
        else if (options.Snapshot is { } snapshot)
        {
            _interpreter.Inputs = global::Sinew.Engine.Snapshots.InputStore.Record(
                Path.GetFullPath(snapshot, _interpreter.Tables.BaseDirectory), "", options.Arguments ?? [], _interpreter.Clock());
        }
    }

    /// <summary>The script a snapshot was taken of, as it was named; throws <see cref="FileNotFoundException"/> when the folder holds none.</summary>
    public static string SnapshotScript(string directory) => global::Sinew.Engine.Snapshots.InputStore.Open(directory).Script;

    /// <summary>
    /// The snapshots of the project around <paramref name="directory"/> (or of that folder, outside a project),
    /// newest first: the ones <c>sinew run --snapshot</c> keeps in <c>.sinew/snapshots</c>. A folder whose
    /// snapshot.json cannot be read is left out.
    /// </summary>
    public static IReadOnlyList<SnapshotInfo> ListSnapshots(string directory)
    {
        string folder = SnapshotsDirectory(directory);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var list = new List<SnapshotInfo>();
        foreach (string snapshot in Directory.EnumerateDirectories(folder))
        {
            try
            {
                var store = global::Sinew.Engine.Snapshots.InputStore.Open(snapshot);
                long bytes = new DirectoryInfo(snapshot).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
                list.Add(new SnapshotInfo(snapshot, store.Script, store.TakenAt, store.Arguments, store.InputFiles, store.QueryCount, store.PipedInputCount, bytes));
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or KeyNotFoundException or FormatException or InvalidOperationException or UnauthorizedAccessException)
            {
                // Not a snapshot, or one written half-way: skip it.
            }
        }

        return [.. list.OrderByDescending(s => s.TakenAt).ThenByDescending(s => s.Directory, StringComparer.Ordinal)];
    }

    /// <summary>The folder <c>sinew run --snapshot</c> keeps snapshots in, for the project around <paramref name="directory"/>.</summary>
    public static string SnapshotsDirectory(string directory)
        => Path.Combine(Workspace.Find(directory)?.SinewDirectory ?? Path.Combine(directory, ".sinew"), "snapshots");

    /// <summary>
    /// Deletes the snapshot in <paramref name="snapshot"/>. Refuses (with <see cref="InvalidOperationException"/>) a
    /// folder that holds no snapshot.json or is not directly in a <c>snapshots</c> folder, so nothing else is deleted.
    /// </summary>
    public static void RemoveSnapshot(string snapshot)
    {
        string full = Path.GetFullPath(snapshot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!global::Sinew.Engine.Snapshots.InputStore.IsSnapshot(full) || !string.Equals(Path.GetFileName(Path.GetDirectoryName(full)), "snapshots", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{snapshot} is not a snapshot folder in .sinew/snapshots, so nothing was deleted");
        }

        Directory.Delete(full, recursive: true);
    }

    /// <summary>Deletes the rows kept by <c>read sql … cache</c> for the project around <paramref name="directory"/>; returns how many queries there were.</summary>
    public static int ClearQueryCache(string directory)
    {
        using var engine = Create(new SinewOptions { BaseDirectory = directory, Output = TextWriter.Null, Notes = TextWriter.Null });
        return engine._interpreter.QueryCache!.Clear();
    }

    /// <summary>The queries <c>read sql … cache</c> keeps for the project around <paramref name="directory"/>, newest first.</summary>
    public static IReadOnlyList<CachedQueryInfo> CachedQueries(string directory)
    {
        using var engine = Create(new SinewOptions { BaseDirectory = directory, Output = TextWriter.Null, Notes = TextWriter.Null, UseKeychain = false });
        return [.. engine._interpreter.QueryCache!.List().Select(c => new CachedQueryInfo(c.File, c.Database, c.Query, c.CachedAt, c.Rows, c.Bytes))];
    }

    /// <summary>The folder <c>read sql … cache</c> keeps rows in, for the project around <paramref name="directory"/>.</summary>
    public static string QueryCacheDirectory(string directory)
        => Path.Combine(Workspace.Find(directory)?.SinewDirectory ?? Path.Combine(directory, ".sinew"), "cache", "sql");

    /// <summary>
    /// The databases named under [databases] in the project's sinew.toml, in the order written, with what each is
    /// and the secrets it still needs. Nothing is connected to.
    /// </summary>
    public IReadOnlyList<DatabaseInfo> Databases()
    {
        var list = new List<DatabaseInfo>();
        foreach (var (name, template) in Settings.Databases)
        {
            var missing = SecretNames(template).Where(key => _interpreter.Secrets(key) is null).Distinct(StringComparer.Ordinal).ToList();
            string kind = "unknown";
            string? error = missing.Count > 0 ? $"secret{(missing.Count == 1 ? "" : "s")} not set: {string.Join(", ", missing)}" : null;
            if (error is null)
            {
                try
                {
                    kind = Kind(Connection(name));
                }
                catch (SinewException ex)
                {
                    error = ex.Message;
                }
            }
            else if (PluginScheme(template) is { } scheme)
            {
                kind = scheme;
            }

            list.Add(new DatabaseInfo(name, kind, template, missing, error));
        }

        return list;
    }

    /// <summary>
    /// The tables and views of the database named <paramref name="name"/> under [databases], with their columns.
    /// Works for PostgreSQL and SQLite; a database a plugin reads, or one that cannot be reached, throws
    /// <see cref="InvalidOperationException"/> with the reason.
    /// </summary>
    public IReadOnlyList<DatabaseTable> DatabaseSchema(string name)
    {
        object target;
        try
        {
            target = Connection(name);
        }
        catch (SinewException ex)
        {
            throw new InvalidOperationException(ex.Message);
        }

        if (target is not global::Sinew.Engine.Tables.SqlSource.Connection connection)
        {
            throw new InvalidOperationException($"{name} is read by the {target} plugin, which does not list its tables; run a query with read sql {name} \"…\" instead");
        }

        var span = new TextSpan(new SourceText(name, "<sinew.toml>"), 0, name.Length);
        try
        {
            using var db = global::Sinew.Engine.Tables.SqlSource.Open(connection, span);
            return connection.Provider == global::Sinew.Engine.Tables.SqlSource.Provider.Sqlite ? SqliteSchema(db) : PostgresSchema(db);
        }
        catch (SinewException ex)
        {
            throw new InvalidOperationException(ex.Message);
        }
        catch (System.Data.Common.DbException ex)
        {
            throw new InvalidOperationException($"cannot read the tables of {name}: {ex.Message}");
        }
    }

    /// <summary>The parsed connection of a named database, or the plugin scheme (a string) that reads it.</summary>
    private object Connection(string name)
    {
        if (!Settings.Databases.TryGetValue(name, out var template))
        {
            throw new InvalidOperationException(Settings.Databases.Count > 0
                ? $"unknown database '{name}'; databases in sinew.toml: {string.Join(", ", Settings.Databases.Keys)}"
                : $"unknown database '{name}'; there is no [databases] table in sinew.toml");
        }

        var span = new TextSpan(new SourceText(template, "<sinew.toml>"), 0, template.Length);
        string text = _interpreter.ExpandSecrets(template, span);
        if (PluginScheme(text) is { } scheme)
        {
            return scheme;
        }

        return global::Sinew.Engine.Tables.SqlSource.Parse(text, _interpreter.Tables.BaseDirectory, span);
    }

    private static string Kind(object target) => target switch
    {
        global::Sinew.Engine.Tables.SqlSource.Connection { Provider: global::Sinew.Engine.Tables.SqlSource.Provider.Sqlite } => "sqlite",
        global::Sinew.Engine.Tables.SqlSource.Connection => "postgres",
        string scheme => scheme,
        _ => "unknown",
    };

    /// <summary>The scheme of a connection a plugin reads (duckdb:, mysql://, …), or null for PostgreSQL and SQLite.</summary>
    private static string? PluginScheme(string text)
        => global::Sinew.Engine.Tables.SqlSource.Scheme(text) is { } scheme && scheme is not ("postgres" or "postgresql" or "sqlite") ? scheme : null;

    private static IEnumerable<string> SecretNames(string template)
    {
        int i = 0;
        while ((i = template.IndexOf("${", i, StringComparison.Ordinal)) >= 0)
        {
            int close = template.IndexOf('}', i);
            if (close < 0)
            {
                yield break;
            }

            yield return template[(i + 2)..close];
            i = close + 1;
        }
    }

    private static List<DatabaseTable> SqliteSchema(System.Data.Common.DbConnection db)
    {
        var tables = new List<(string Name, string Kind)>();
        using (var command = db.CreateCommand())
        {
            command.CommandText = "select name, type from sqlite_master where type in ('table', 'view') and name not like 'sqlite_%' order by name";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                tables.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var list = new List<DatabaseTable>();
        foreach (var (table, kind) in tables)
        {
            var columns = new List<SinewBindingColumn>();
            using var command = db.CreateCommand();
            command.CommandText = "select name, type from pragma_table_info(@t)";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@t";
            parameter.Value = table;
            command.Parameters.Add(parameter);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                columns.Add(new SinewBindingColumn(reader.GetString(0), reader.IsDBNull(1) ? "" : reader.GetString(1)));
            }

            list.Add(new DatabaseTable(null, table, kind, columns));
        }

        return list;
    }

    private static List<DatabaseTable> PostgresSchema(System.Data.Common.DbConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            select c.table_schema, c.table_name, coalesce(t.table_type, 'BASE TABLE'), c.column_name, c.data_type
            from information_schema.columns c
            left join information_schema.tables t on t.table_schema = c.table_schema and t.table_name = c.table_name
            where c.table_schema not in ('pg_catalog', 'information_schema') and c.table_schema not like 'pg_toast%'
            order by c.table_schema, c.table_name, c.ordinal_position
            """;
        using var reader = command.ExecuteReader();
        var list = new List<DatabaseTable>();
        string? schema = null, table = null, kind = null;
        var columns = new List<SinewBindingColumn>();
        while (reader.Read())
        {
            string s = reader.GetString(0), t = reader.GetString(1);
            if (s != schema || t != table)
            {
                if (table is not null)
                {
                    list.Add(new DatabaseTable(schema, table, kind!, columns));
                }

                schema = s;
                table = t;
                kind = reader.GetString(2) == "VIEW" ? "view" : "table";
                columns = [];
            }

            columns.Add(new SinewBindingColumn(reader.GetString(3), reader.GetString(4)));
        }

        if (table is not null)
        {
            list.Add(new DatabaseTable(schema, table, kind!, columns));
        }

        return list;
    }

    /// <summary>The snapshot this engine records or replays, or null.</summary>
    public string? SnapshotDirectory => _interpreter.Inputs?.Directory;

    /// <summary>
    /// The folder relative file names are read from, as <see cref="SinewOptions.BaseDirectory"/> set it. An editor
    /// changes it to the folder of the file it runs, so a script reads the same files there as with sinew run. The
    /// project, its settings and its packages stay those the engine was created with.
    /// </summary>
    public string BaseDirectory
    {
        get => _interpreter.Tables.BaseDirectory;
        set => _interpreter.Tables.BaseDirectory = Path.GetFullPath(value);
    }

    /// <summary>The folder of the project the engine uses (the one with sinew.toml), or null outside a project; what project_dir() returns.</summary>
    public string? ProjectDirectory => _interpreter.ProjectDirectory;

    /// <summary>The folder of the solution the project belongs to, or null; what solution_dir() returns.</summary>
    public string? SolutionDirectory => _interpreter.SolutionDirectory;

    /// <summary>The project around the engine's folder: its settings, secrets and packages.</summary>
    internal Workspace? Workspace { get; private set; }

    /// <summary>Settings from sinew.toml, or Sinew's defaults outside a project.</summary>
    internal Settings Settings { get; private set; } = new();

    /// <summary>
    /// Applies the nearest project: [currency], [numbers] round, [settings] timezone and [rules]; reads the
    /// .env files; and makes the packages in sinew.lock and path dependencies available to use.
    /// </summary>
    private void UseProject(string directory)
    {
        Workspace? workspace = null;
        try
        {
            workspace = Directory.Exists(directory) ? Workspace.Find(Path.GetFullPath(directory)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            _projectError = ex.Message;
        }

        Secrets store;
        try
        {
            store = global::Sinew.Packages.Secrets.Load(
                workspace?.SecretDirectories ?? [],
                _options.Environment,
                keychain: _options.UseKeychain ? Keychain.Default : null,
                keychainService: workspace is null ? null : Keychain.ServiceFor(workspace.RootDirectory));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            _projectError ??= ex.Message;
            store = new Secrets();
        }

        var given = _options.Secrets;
        _interpreter.Secrets = name => given is not null && given.TryGetValue(name, out string? value) ? value : store.Get(name);
        if (workspace is null)
        {
            return;
        }

        Workspace = workspace;
        Settings = workspace.Settings;
        _interpreter.ProjectDirectory = workspace.Project?.Directory;
        _interpreter.SolutionDirectory = workspace.Solution?.Directory;
        _interpreter.CurrencyBase = Settings.CurrencyBase;
        _interpreter.CurrencyRatesFile = Settings.CurrencyRates;
        _interpreter.CsvDecimalComma = Settings.DecimalComma;
        if (_options.TerminalGraphics is "auto" && Settings.Graphics is { } graphics)
        {
            _pictures.Graphics = global::Sinew.Render.Terminal.TerminalGraphics.Parse(graphics, System.Environment.GetEnvironmentVariable) ?? global::Sinew.Render.Terminal.GraphicsMode.Blocks;
        }
        foreach (var (name, connection) in Settings.Databases)
        {
            _interpreter.Databases[name] = connection;
        }

        if (global::Sinew.Types.Rounding.TryParseMode(Settings.Round, out var mode))
        {
            _interpreter.DefaultRounding = mode;
        }

        if (_options.Clock is null && Settings.Timezone is not ("local" or ""))
        {
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(Settings.Timezone);
                _interpreter.Clock = () => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
            }
            catch (TimeZoneNotFoundException)
            {
                Settings.Warnings.Add($"[settings] timezone = \"{Settings.Timezone}\" is not a time zone this computer knows; using local time");
            }
        }

        try
        {
            var available = new PackageManager(workspace, new Registry(Registry.DefaultLocation), TextWriter.Null).Available();
            _available = available;
            _interpreter.Modules = new PackageModules(available, _plugins);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or PackageException)
        {
            _projectError ??= ex.Message;
        }
    }

    /// <summary>Loads and type-checks an installed package with the given packages available to it.</summary>
    internal SinewError? VerifyPackage(InstalledPackage package, IReadOnlyList<InstalledPackage> available)
    {
        _interpreter.Modules = new PackageModules(available, _plugins);
        string code = "use " + package.ModuleName;
        var source = new SourceText(code, "<install>");
        try
        {
            _interpreter.LoadModule(package.ModuleName, new TextSpan(source, 4, code.Length - 4));
            return null;
        }
        catch (SinewException ex)
        {
            return new SinewError(ex);
        }
    }

    /// <summary>Stops the plugin programs this engine started.</summary>
    public void Dispose()
    {
        foreach (var plugin in _plugins)
        {
            plugin.Dispose();
        }

        _plugins.Clear();
    }

    /// <summary>Creates an engine with its own set of bindings.</summary>
    public static SinewEngine Create(SinewOptions? options = null) => new(options ?? new SinewOptions());

    /// <summary>The engine version, year.month.day.build.commit.</summary>
    public static string Version { get; } =
        typeof(SinewEngine).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "0.0.0.0.dev";

    /// <summary>Makes a .NET value available to Sinew code as <c>$name</c> (or plain <c>name</c>).</summary>
    public void SetVariable(string name, object? value) => _interpreter.Globals.Define(name, FromClr(value));

    /// <summary>Parses and runs <paramref name="code"/>.</summary>
    public SinewResult Run(string code, string sourceName = "<input>") => Run(code, sourceName, asReport: null);

    /// <summary>
    /// Runs <paramref name="code"/> as one report, as <c>sinew serve</c> does: what it shows, prints and writes with
    /// text becomes the report. The result's value is the report; render it with <see cref="Render"/> as HTML.
    /// </summary>
    public SinewResult RunAsReport(string code, string title, string sourceName = "<input>") => Run(code, sourceName, asReport: title);

    private SinewResult Run(string code, string sourceName, string? asReport, List<global::Sinew.Engine.Reports.ReportItem>? collect = null)
    {
        var captured = _options.Output is null ? new StringWriter() : null;
        if (captured is not null)
        {
            _interpreter.Output = captured;
        }

        _interpreter.Tables.Notes = _options.Notes ?? _interpreter.Output;
        _interpreter.ScriptName = sourceName;

        try
        {
            if (_projectError is not null)
            {
                throw SinewException.Runtime(_projectError, null, "fix the project file, or run sinew install");
            }

            var program = Parser.ParseProgram(new SourceText(code, sourceName));
            if (Settings.RequireExpect)
            {
                RequireExpect(program);
            }

            if (_options.CheckTypes)
            {
                try
                {
                    // before any data is read
                    var warnings = global::Sinew.Engine.Checking.TypeChecker.Check(_interpreter, program);
                    Warnings = [.. warnings.Select(w => new SinewError(w, warning: true))];
                    foreach (var warning in warnings)
                    {
                        (_options.Notes ?? _interpreter.Output).WriteLine(DiagnosticFormatter.Format(warning, "warning"));
                    }
                }
                catch (SinewException ex) when (!Settings.Strict && ex.Kind != ErrorKind.Syntax)
                {
                    // [rules] strict = false: report the problem and run anyway
                    (_options.Notes ?? _interpreter.Output).WriteLine("warning: " + DiagnosticFormatter.Format(ex));
                }
            }

            _interpreter.Inputs?.SetScript(sourceName);
            Value value;
            try
            {
                value = collect is not null ? _interpreter.ExecuteCollecting(program, collect)
                    : asReport is { } title ? _interpreter.ExecuteAsReport(program, title)
                    : _interpreter.Execute(program);
            }
            finally
            {
                _interpreter.Inputs?.Save(); // a failed run's inputs are kept too, to find out why it failed
            }

            return new SinewResult(value, captured?.ToString() ?? "", null, _pictures) { ShowedHelp = _interpreter.StoppedForHelp };
        }
        catch (SinewException ex)
        {
            return new SinewResult(null, captured?.ToString() ?? "", new SinewError(ex));
        }
        catch (ScriptExitException exit)
        {
            return new SinewResult(null, captured?.ToString() ?? "", null, _pictures) { ExitCode = exit.Code };
        }
    }

    /// <summary>
    /// [rules] repl_partial: when a pipeline fails at a later step, runs it up to the step before and returns
    /// that result with the text of the failing step, or null when there is nothing earlier to show.
    /// </summary>
    internal (SinewResult Result, string FailingStep)? RunUpToFailure(string code, SinewError error, string sourceName)
    {
        if (!Settings.ReplPartial || error.Offset is not int offset || error.Kind == "syntax")
        {
            return null;
        }

        ProgramSyntax program;
        try
        {
            program = Parser.ParseProgram(new SourceText(code, sourceName));
        }
        catch (SinewException)
        {
            return null;
        }

        var expr = program.Statements switch
        {
            [ExpressionStatement e] => e.Expr,
            [BindingStatement b] => b.Value,
            [ShowStatement show] => show.Value,
            _ => null,
        };
        PipeExpr? failing = null;
        for (var current = expr as PipeExpr; current is not null; current = current.Input as PipeExpr)
        {
            if (current.Function.Span.Start <= offset && offset < current.Span.End)
            {
                failing = current;
                break;
            }
        }

        if (failing?.Input is not PipeExpr prefix)
        {
            return null;
        }

        var partial = Run(code.Substring(prefix.Span.Start, prefix.Span.Length), sourceName);
        return partial.Success
            ? (partial, code.Substring(failing.Function.Span.Start, failing.Span.End - failing.Function.Span.Start))
            : null;
    }

    /// <summary>[rules] require_expect: a program that saves a file needs at least one expect.</summary>
    private static void RequireExpect(ProgramSyntax program)
    {
        var all = AstWalker.AllExpressions(program.Statements).ToList();
        var save = all.FirstOrDefault(e => e is PipeExpr { Function.Name: "save" } or CallExpr { Callee: NameExpr { Name: "save" } });
        bool hasExpect = program.Statements.Any(s => s is CheckStatement { IsWarning: false });
        if (save is not null && !hasExpect)
        {
            throw SinewException.Runtime(
                "this program saves a file but has no expect",
                save.Span,
                "[rules] require_expect = true in sinew.toml: add a check such as expect sales.amount >= 0");
        }
    }

    /// <summary>
    /// Parses and runs <paramref name="code"/>. Cancelling <paramref name="cancellationToken"/> stops the run before its
    /// next statement, function call or table verb, and the task then fails with <see cref="OperationCanceledException"/>.
    /// Bindings made before that stay. The run happens on the calling thread; hosts that want to keep their UI
    /// responsive call this from a background task.
    /// </summary>
    public Task<SinewResult> RunAsync(string code, string sourceName = "<input>", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _interpreter.Cancellation = cancellationToken;
        try
        {
            return Task.FromResult(Run(code, sourceName));
        }
        catch (OperationCanceledException ex) when (ex.CancellationToken == cancellationToken)
        {
            return Task.FromCanceled<SinewResult>(cancellationToken);
        }
        finally
        {
            _interpreter.Cancellation = default;
        }
    }

    /// <summary>
    /// Runs <paramref name="code"/> with live bindings, as <c>sinew watch</c> does: <c>watch</c> sources are
    /// followed and <c>live</c> bindings recomputed when they change. Output is kept per statement in the
    /// returned <see cref="SinewLive"/>; call its Poll method to pick up changes.
    /// </summary>
    public SinewLive RunLive(string code, string sourceName = "<input>")
    {
        var session = new global::Sinew.Engine.Live.LiveSession(_interpreter);
        var result = Run(code, sourceName);
        return new SinewLive(session, result);
    }

    /// <summary>
    /// Follows watched sources across runs, as the REPL does: each later run's output is written as usual, and
    /// <see cref="SinewLive.Poll"/> recomputes watched tables and live bindings without printing old output again.
    /// </summary>
    internal SinewLive StartInteractiveLive()
    {
        var session = new global::Sinew.Engine.Live.LiveSession(_interpreter) { Echo = true, BindingsOnly = true, Debounce = TimeSpan.Zero, RequireStable = false };
        return new SinewLive(session, new SinewResult(null, "", null));
    }

    /// <summary>Reads and runs a .snw file. Error messages name the file as <paramref name="displayName"/> when given.</summary>
    public SinewResult RunFile(string path, string? displayName = null)
        => Run(ReadProgram(path), displayName ?? path);

    /// <summary>
    /// The program in a file: a .snw file as it is, or the code cells of a .snwnb notebook with every
    /// other line blank, so that errors point at the notebook's own lines.
    /// </summary>
    public static string ReadProgram(string path)
    {
        string text = File.ReadAllText(path);
        return Notebook.IsNotebookPath(path) ? Notebook.ToProgram(text) : text;
    }

    /// <summary>
    /// Runs a notebook cell by cell in this engine and saves it, with each cell's printed output and value
    /// under its code, as an .html page or .md file (by the extension of <paramref name="targetPath"/>).
    /// Charts in Markdown are written next to it as SVG files. A cell that fails shows its error, and the
    /// cells after it still run. Returns the errors, in order; an empty list means every cell ran.
    /// </summary>
    public IReadOnlyList<SinewError> SaveNotebook(string text, string sourceName, string targetPath)
    {
        var notebook = Notebook.Parse(text);
        var items = ImmutableArray.CreateBuilder<global::Sinew.Engine.Reports.ReportItem>();
        var errors = new List<SinewError>();
        foreach (var cell in notebook.Cells)
        {
            if (!cell.IsCode)
            {
                items.Add(new global::Sinew.Engine.Reports.MarkdownItem(cell.Source));
                continue;
            }

            items.Add(new global::Sinew.Engine.Reports.CodeItem(cell.Source));
            var shown = new List<global::Sinew.Engine.Reports.ReportItem>();
            var result = Run(Notebook.Positioned(cell), sourceName, asReport: null, collect: shown);
            items.AddRange(shown.Select(i => i is global::Sinew.Engine.Reports.ShowItem { Value: global::Sinew.Engine.Reports.ReportValue inner }
                ? new global::Sinew.Engine.Reports.SectionItem(inner.Title, inner.Items)
                : i));
            if (result.Error is { } error)
            {
                errors.Add(error);
                items.Add(new global::Sinew.Engine.Reports.TextItem(error.Formatted, Printed: true));
            }
            else if (result.RawValue is { } value and not NothingValue)
            {
                // the cell's last value, as a notebook shows it
                items.Add(value is global::Sinew.Engine.Reports.ReportValue cellReport
                    ? new global::Sinew.Engine.Reports.SectionItem(cellReport.Title, cellReport.Items)
                    : new global::Sinew.Engine.Reports.ShowItem(value, null, null, null));
            }
        }

        string title = notebook.Title ?? Path.GetFileNameWithoutExtension(sourceName);
        var report = new global::Sinew.Engine.Reports.ReportValue(title, items.ToImmutable(), DateTime.Now);
        string fullPath = Path.GetFullPath(targetPath);
        try
        {
            string extension = Path.GetExtension(fullPath).ToLowerInvariant();
            if (Pictures.Formats.Contains(extension))
            {
                _pictures.Save(report, fullPath, targetPath, default, default);
            }
            else
            {
                // the front matter's other keys are the plugin's save options, such as template: report
                RendererFor(extension[1..])(report, fullPath, notebook.FrontMatter.Count == 0 ? null : FrontMatterOptions(notebook), default);
            }
        }
        catch (SinewException ex)
        {
            errors.Add(new SinewError(ex));
        }

        return errors;
    }

    private static RecordValue FrontMatterOptions(Notebook notebook)
    {
        static Value ToValue(object? value) => value switch
        {
            null => MissingValue.Instance,
            string text => new TextValue(text),
            bool flag => new BoolValue(flag),
            decimal number => new NumberValue(number),
            DateOnly date => new DateValue(date),
            IEnumerable<object?> items => new ListValue([.. items.Select(ToValue)]),
            _ => new TextValue(value.ToString() ?? ""),
        };

        return new RecordValue([.. notebook.FrontMatter.Select(f => KeyValuePair.Create(f.Key, ToValue(f.Value)))]);
    }

    /// <summary>
    /// The renderer of a format a plugin writes, such as pdf: one a cell already loaded with use, or else the first
    /// installed plugin of the project that writes it.
    /// </summary>
    private Action<Value, string, RecordValue?, TextSpan> RendererFor(string format)
    {
        if (_interpreter.Renderers.TryGetValue(format, out var renderer))
        {
            return renderer;
        }

        foreach (var package in _available.Where(p => p.Kind == "plugin"))
        {
            string code = "use " + package.ModuleName;
            _interpreter.LoadModule(package.ModuleName, new TextSpan(new SourceText(code, "<render>"), 4, code.Length - 4));
            if (_interpreter.Renderers.TryGetValue(format, out renderer))
            {
                return renderer;
            }
        }

        throw SinewException.Runtime(
            $"no plugin of this project writes .{format} files",
            null,
            format is "pdf" or "docx" or "doc" or "rtf" ? "add one with: sinew add documents" : $"Sinew writes {string.Join(", ", Pictures.Formats)}");
    }

    /// <summary>
    /// Renders the value of a run: a chart, or a table, in <paramref name="format"/>. Text formats come
    /// back as UTF-8 bytes. Throws <see cref="InvalidOperationException"/> when the value has no such form.
    /// </summary>
    public byte[] Render(SinewResult result, OutputFormat format)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.RawValue is not { } value)
        {
            throw new InvalidOperationException("the run produced no value to render");
        }

        if (format == OutputFormat.Text)
        {
            return System.Text.Encoding.UTF8.GetBytes(_pictures.Echo(value) ?? "");
        }

        string extension = format switch
        {
            OutputFormat.Svg => ".svg",
            OutputFormat.Png => ".png",
            OutputFormat.Html => ".html",
            OutputFormat.Csv => ".csv",
            OutputFormat.Xlsx => ".xlsx",
            _ => ".md",
        };
        string file = Path.Combine(Path.GetTempPath(), $"sinew-{Guid.NewGuid():N}{extension}");
        try
        {
            _pictures.Save(value, file, "value" + extension, default, default);
            return File.ReadAllBytes(file);
        }
        catch (SinewException ex)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Renders the value of a run; see <see cref="Render"/>.</summary>
    public Task<byte[]> RenderAsync(SinewResult result, OutputFormat format, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Render(result, format));
    }

    /// <summary>
    /// Parses and type-checks without running: reports syntax errors and the type and unit errors that
    /// are certain before any data is read. Relative file names start from <paramref name="baseDirectory"/>.
    /// </summary>
    public static SinewError? Check(string code, string sourceName = "<input>", string? baseDirectory = null)
        => Check(code, sourceName, baseDirectory, out _);

    /// <summary>Like <see cref="Check(string, string, string?)"/>, and also gives the warnings, such as a binding that hides a built-in.</summary>
    public static SinewError? Check(string code, string sourceName, string? baseDirectory, out IReadOnlyList<SinewError> warnings)
    {
        using var engine = Create(new SinewOptions { BaseDirectory = baseDirectory, Output = TextWriter.Null, Notes = TextWriter.Null });
        var error = engine.CheckCode(code, sourceName);
        warnings = engine.Warnings;
        return error;
    }

    /// <summary>
    /// The names bound at the top level of this engine, sorted by name, with their types and a short preview, as an
    /// IDE's environment pane shows them. Listing never runs a table: a table that has not run yet has no row count.
    /// </summary>
    public IReadOnlyList<SinewBinding> Bindings
        => [.. _interpreter.Globals.LocalNames
            .Order(StringComparer.Ordinal)
            .Select(name => (Name: name, Value: _interpreter.Globals.TryGet(name, out var value) ? value : NothingValue.Instance))
            .Where(b => !(b.Name == "args" && b.Value is RecordValue { Fields: [{ Key: "raw" }] })) // the engine's own, when the script declares no arguments
            .Select(b => Describe(b.Name, b.Value))];

    /// <summary>
    /// Removes the top-level binding <paramref name="name"/>, as an IDE's environment pane does; built-in names are
    /// not touched. Returns false when the name was not bound.
    /// </summary>
    public bool Remove(string name) => _interpreter.Globals.Remove(name);

    /// <summary>Removes every top-level binding, as starting a new session would, but keeps the engine's options and project.</summary>
    public void ClearBindings() => _interpreter.Globals.Clear();

    /// <summary>
    /// The whole value bound to <paramref name="name"/> as the console would print it, over as many lines as it takes;
    /// a table shows its schema and first rows. Null when the name is not bound.
    /// </summary>
    public string? GetText(string name)
    {
        if (!_interpreter.Globals.ContainsLocal(name) || !_interpreter.Globals.TryGet(name, out var value))
        {
            return null;
        }

        return value is TableValue ? ShowRenderer.Echo(value) : ValueText.Repr(value);
    }

    /// <summary>The rows of the table bound to <paramref name="name"/>, running it first if needed; null when the name holds no table.</summary>
    public RecordBatch? GetTable(string name)
        => _interpreter.Globals.TryGet(name, out var value) && value is TableValue table ? table.Data.Batch : null;

    private static SinewBinding Describe(string name, Value value)
    {
        switch (value)
        {
            case TableValue table:
                var columns = table.Schema.Columns.Select(c => new SinewBindingColumn(c.Name, c.TypeLabel)).ToList();
                long? rows = table.Plan.Result?.RowCount;
                string size = (rows is { } n ? global::Sinew.Engine.Tables.Schema.Plural(n, "row") + ", " : "") + global::Sinew.Engine.Tables.Schema.Plural(columns.Count, "column");
                return new SinewBinding(name, "table", null, $"{size}: {table.Schema.Describe()}", columns, rows);
            case NumberValue number:
                return new SinewBinding(name, "number", number.Unit?.Name, OneLine(ValueText.Repr(value)), null, null);
            case FunctionValue:
                return new SinewBinding(name, "function", null, OneLine(ValueText.Repr(value)), null, null);
            default:
                string preview = value.TypeName is "chart" or "picture" ? value.TypeName : OneLine(ValueText.Repr(value));
                return new SinewBinding(name, value.TypeName, null, preview, null, null);
        }
    }

    private static string OneLine(string text)
    {
        text = text.ReplaceLineEndings(" ");
        return text.Length <= 80 ? text : string.Concat(text.AsSpan(0, 79), "…");
    }

    /// <summary>The warnings of the last check or run, such as a binding that takes a built-in function's name.</summary>
    public IReadOnlyList<SinewError> Warnings { get; private set; } = [];

    /// <summary>Parses and type-checks <paramref name="code"/> with this engine's project, packages and bindings, without running it.</summary>
    public SinewError? CheckCode(string code, string sourceName = "<input>") => CheckCode(code, sourceName, insight: null);

    /// <summary>Like <see cref="CheckCode(string, string)"/>, and records the names and tables the checker saw, for the language server.</summary>
    internal SinewError? CheckCode(string code, string sourceName, global::Sinew.Engine.Checking.CheckInsight? insight)
    {
        try
        {
            if (_projectError is not null)
            {
                throw SinewException.Runtime(_projectError, null, "fix the project file, or run sinew install");
            }

            var program = Parser.ParseProgram(new SourceText(code, sourceName));
            if (Settings.RequireExpect)
            {
                RequireExpect(program);
            }

            Warnings = [.. global::Sinew.Engine.Checking.TypeChecker.Check(_interpreter, program, includeGlobals: true, insight).Select(w => new SinewError(w, warning: true))];
            return null;
        }
        catch (SinewException ex)
        {
            return new SinewError(ex);
        }
        finally
        {
            insight?.ShowNames.AddRange(_interpreter.PluginShows.Values.Select(s => (s.Name, $"{s.Plugin}: {s.Description}")));
        }
    }

    private static Value FromClr(object? value) => value switch
    {
        null => NothingValue.Instance,
        Value v => v,
        decimal d => new NumberValue(d),
        int i => new NumberValue(i),
        long l => new NumberValue(l),
        double d => new FloatValue(d),
        float f => new FloatValue(f),
        string s => new TextValue(s),
        bool b => BoolValue.Of(b),
        DateOnly d => new DateValue(d),
        DateTime dt => new DateTimeValue(dt),
        IDictionary dict => new RecordValue([.. dict.Keys.Cast<object>().Select(k => new KeyValuePair<string, Value>(k.ToString()!, FromClr(dict[k])))]),
        IEnumerable items => new ListValue([.. items.Cast<object?>().Select(FromClr)]),
        _ => throw new ArgumentException($"cannot pass a {value.GetType().Name} to Sinew", nameof(value)),
    };
}

/// <summary>The formats <see cref="SinewShown.Render"/> makes.</summary>
public enum ShownFormat
{
    /// <summary>An SVG picture.</summary>
    Svg,

    /// <summary>A PNG picture.</summary>
    Png,

    /// <summary>A self-contained HTML page.</summary>
    Html,

    /// <summary>Markdown text.</summary>
    Markdown,
}

/// <summary>A value <c>show</c> drew, for <see cref="SinewOptions.Shown"/>.</summary>
public sealed class SinewShown
{
    private readonly ShownValue _shown;

    internal SinewShown(ShownValue shown) => _shown = shown;

    /// <summary>
    /// What was shown: chart, sparkline, picture, table, report, text, or the kind of a plugin's value, such as
    /// styled_table.
    /// </summary>
    public string Kind => _shown.Kind;

    /// <summary>The name the value was shown by, such as monthly in <c>show monthly | top 5</c>; null when it has none.</summary>
    public string? Label => _shown.Label;

    /// <summary>The text show wrote.</summary>
    public string Text => _shown.Text;

    /// <summary>The value as a file of <paramref name="format"/>; null when it has no such form (text has none).</summary>
    public byte[]? Render(ShownFormat format) => _shown.Render(format switch
    {
        ShownFormat.Svg => "svg",
        ShownFormat.Png => "png",
        ShownFormat.Html => "html",
        _ => "md",
    });
}
