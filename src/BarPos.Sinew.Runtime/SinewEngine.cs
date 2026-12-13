using System.Collections;
using Apache.Arrow;
using Sinew.Engine;
using Sinew.Engine.Input;
using Sinew.Engine.Tables;
using Sinew.Packages;
using Sinew.Render;
using Sinew.Syntax;

namespace BarPos.Sinew.Runtime;

/// <summary>Options for <see cref="SinewEngine.Create"/>.</summary>
public sealed class SinewOptions
{
    /// <summary>The folder of a Sinew project whose settings and packages to use (from milestone 5).</summary>
    public string? ProjectPath { get; init; }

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

    /// <summary>Where readers report what they detected in a file. When null, notes go with the output.</summary>
    public TextWriter? Notes { get; init; }

    /// <summary>The width, in characters, of charts that show draws as text. Defaults to 80.</summary>
    public int TerminalWidth { get; init; } = 80;

    /// <summary>Colour terminal charts with ANSI escape codes.</summary>
    public bool TerminalColor { get; init; }

    /// <summary>Answers to questions. Without one, the engine behaves as if there is no terminal (public in milestone 5).</summary>
    internal UserInput? Input { get; init; }

    /// <summary>Scripted answers to questions, echoed to the output with their prompts. Used by golden tests.</summary>
    internal IReadOnlyList<string>? Answers { get; init; }

    /// <summary>The folder relative paths in save start from. Defaults to <see cref="BaseDirectory"/>. Used by golden tests.</summary>
    internal string? OutputDirectory { get; init; }

    /// <summary>What <c>read csv stdin</c> reads.</summary>
    internal TextReader? Stdin { get; init; }

    /// <summary>The time today() and now() return, and files are read at. Golden tests fix it.</summary>
    internal Func<DateTime>? Clock { get; init; }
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
}

/// <summary>An error from a Sinew program, with its position.</summary>
public sealed class SinewError
{
    internal SinewError(SinewException exception)
    {
        Message = exception.Message;
        Hint = exception.Hint;
        Kind = exception.Kind.ToString().ToLowerInvariant();
        IsIncompleteInput = exception.IsIncompleteInput;
        Formatted = DiagnosticFormatter.Format(exception);
        if (exception.Span is { } span)
        {
            (Line, Column) = span.Source.GetPosition(span.Start);
            SourceName = span.Source.Name;
        }
    }

    /// <summary>"syntax", "type" or "runtime".</summary>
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
public sealed class SinewEngine
{
    private readonly Interpreter _interpreter;
    private readonly SinewOptions _options;
    private readonly Pictures _pictures;

    private SinewEngine(SinewOptions options)
    {
        _options = options;
        _interpreter = new Interpreter(options.Output ?? TextWriter.Null)
        {
            AllowRebinding = options.AllowRebinding,
            Preview = ShowRenderer.Render,
            Arguments = options.Arguments ?? [],
            Input = options.Input ?? (options.Answers is { } answers && options.Output is { } echo
                ? new ScriptedInput(answers, echo)
                : UserInput.None),
        };
        _pictures = new Pictures(_interpreter) { Width = options.TerminalWidth, Color = options.TerminalColor };
        _interpreter.Pictures = _pictures;
        _interpreter.Tables.BaseDirectory = options.BaseDirectory ?? Directory.GetCurrentDirectory();
        _interpreter.Tables.Stdin = options.Stdin;
        _interpreter.Tables.OutputDirectory = options.OutputDirectory;
        if (options.Clock is { } clock)
        {
            _interpreter.Clock = clock;
        }

        UseProjectSettings(options.ProjectPath ?? _interpreter.Tables.BaseDirectory);
    }

    /// <summary>Settings from the nearest sinew.toml: <c>[currency] base</c> and <c>rates</c>.</summary>
    private void UseProjectSettings(string directory)
    {
        ProjectFile? project;
        try
        {
            project = Directory.Exists(directory) ? ProjectFile.FindNearest(Path.GetFullPath(directory)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            return;
        }

        if (project is null)
        {
            return;
        }

        _interpreter.CurrencyBase = project.Get("currency", "base");
        if (project.Get("currency", "rates") is { } rates)
        {
            _interpreter.CurrencyRatesFile = Path.GetFullPath(Path.Combine(project.Directory, rates));
        }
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
    public SinewResult Run(string code, string sourceName = "<input>")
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
            var program = Parser.ParseProgram(new SourceText(code, sourceName));
            if (_options.CheckTypes)
            {
                global::Sinew.Engine.Checking.TypeChecker.Check(_interpreter, program); // before any data is read
            }

            var value = _interpreter.Execute(program);
            return new SinewResult(value, captured?.ToString() ?? "", null, _pictures) { ShowedHelp = _interpreter.StoppedForHelp };
        }
        catch (SinewException ex)
        {
            return new SinewResult(null, captured?.ToString() ?? "", new SinewError(ex));
        }
    }

    /// <summary>Parses and runs <paramref name="code"/>. Asynchronous readers arrive with tables.</summary>
    public Task<SinewResult> RunAsync(string code, string sourceName = "<input>", CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Run(code, sourceName));
    }

    /// <summary>Reads and runs a .snw file. Error messages name the file as <paramref name="displayName"/> when given.</summary>
    public SinewResult RunFile(string path, string? displayName = null)
        => Run(File.ReadAllText(path), displayName ?? path);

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
    {
        try
        {
            var program = Parser.ParseProgram(new SourceText(code, sourceName));
            var interpreter = new Interpreter(TextWriter.Null);
            if (baseDirectory is not null)
            {
                interpreter.Tables.BaseDirectory = baseDirectory;
            }

            global::Sinew.Engine.Checking.TypeChecker.Check(interpreter, program);
            return null;
        }
        catch (SinewException ex)
        {
            return new SinewError(ex);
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
