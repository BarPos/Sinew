using System.Collections.Immutable;
using Sinew.Engine.Charts;
using Sinew.Engine.Input;
using Sinew.Engine.Live;
using Sinew.Engine.Reports;
using Sinew.Engine.Tables;
using Sinew.Syntax;
using Sinew.Types;

namespace Sinew.Engine;

/// <summary>An argument after evaluation.</summary>
public readonly record struct ArgumentValue(string? Name, Value Value, TextSpan Span);

/// <summary>
/// The tree-walking interpreter for scalar code: bindings, functions, the pipe and arithmetic.
/// Table verbs do not run here: they build lazy plans that <see cref="TableEngine"/> runs.
/// </summary>
public sealed class Interpreter
{
    private const int MaxCallDepth = 1000;
    private int _depth;

    public Interpreter(TextWriter output)
    {
        Output = output;
        Root = Builtins.CreateEnvironment();
        Verbs.Register(Root);
        Stats.Register(Root);
        Library.Register(Root);
        Questions.Register(Root);
        Charts.Charts.Register(Root);
        UnitArithmetic.Register(Root);
        Describe.Register(Root);
        Globals = new Environment(Root);
        Preview = (value, _) => ValueText.Repr(value);
        Tables = new TableEngine(this);
    }

    /// <summary>Runs table plans and reads files.</summary>
    public TableEngine Tables { get; }

    /// <summary>Answers to ask, confirm and choose. Without a terminal, questions take their defaults.</summary>
    public UserInput Input { get; set; } = UserInput.None;

    /// <summary>The script's command-line arguments: everything after <c>--</c>.</summary>
    public IReadOnlyList<string> Arguments { get; set; } = [];

    /// <summary>The name of the running script, for generated --help.</summary>
    public string ScriptName { get; set; } = "script.snw";

    /// <summary>True when the args block printed --help, so the rest of the program did not run.</summary>
    public bool StoppedForHelp { get; private set; }

    /// <summary>Built-in functions. User code can shadow them but not change them.</summary>
    public Environment Root { get; }

    /// <summary>Top-level bindings of the program or REPL session.</summary>
    public Environment Globals { get; }

    public TextWriter Output { get; set; }

    /// <summary>
    /// Stops the run when cancelled: checked before each statement, each function call and each table verb.
    /// A built-in that is already working on a table finishes that step first.
    /// </summary>
    public CancellationToken Cancellation { get; set; }

    private void ThrowIfCancelled()
    {
        if (Cancellation.IsCancellationRequested)
        {
            throw new OperationCanceledException("the run was cancelled", Cancellation);
        }
    }

    /// <summary>Lets top-level names be bound again, as the REPL needs. Programs bind each name once.</summary>
    public bool AllowRebinding { get; set; }

    /// <summary>
    /// How <c>show</c> turns a value into text. The second argument names what is shown (the variable
    /// a pipeline starts from), or is null. The renderer replaces this.
    /// </summary>
    public Func<Value, string?, string> Preview { get; set; }

    /// <summary>Draws and saves pictures: show with a representation, and save. The renderer sets this.</summary>
    public IPictures? Pictures { get; set; }

    /// <summary>The units declared with <c>unit</c>. Units have their own names, so <c>unit min</c> does not hide min().</summary>
    public UnitScope Units { get; } = new();

    /// <summary>The current time, for today(), now(), within and provenance. Tests fix it.</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

    /// <summary>The folder of the project around the script (its sinew.toml), or null outside a project. project_dir() returns it.</summary>
    public string? ProjectDirectory { get; set; }

    /// <summary>The folder of the solution around the script, or null when there is none. solution_dir() returns it.</summary>
    public string? SolutionDirectory { get; set; }

    /// <summary>A snapshot being recorded or replayed (sinew run --snapshot, --replay), or null.</summary>
    public Snapshots.InputStore? Inputs { get; set; }

    /// <summary>Where <c>read sql … cache 1 h</c> keeps rows, or null when there is no folder for it.</summary>
    public Snapshots.QueryCache? QueryCache { get; set; }

    /// <summary>
    /// The file to read for <paramref name="full"/>: the file itself, or its copy during a replay. Records a copy
    /// while a snapshot is taken.
    /// </summary>
    internal string InputFile(string full, TextSpan span)
    {
        if (Inputs is not { } inputs)
        {
            return full;
        }

        string key = Path.GetRelativePath(Tables.BaseDirectory, full).Replace('\\', '/');
        return inputs.File(full, key, span);
    }

    /// <summary>All of piped input, through the snapshot when one is recorded or replayed.</summary>
    internal string ReadStdin(TextReader stdin, TextSpan span)
        => Inputs is { } inputs ? inputs.Stdin(stdin.ReadToEnd, span) : stdin.ReadToEnd();

    /// <summary>The base currency from <c>[currency] base</c> in sinew.toml: its rate is 1.</summary>
    public string? CurrencyBase { get; set; }

    /// <summary>
    /// The decimal separator of CSV files when <c>with { decimal: … }</c> does not say: true for a comma, false
    /// for a point, null to detect it per file. From <c>[settings] decimal</c> or <c>locale</c> in sinew.toml.
    /// </summary>
    public bool? CsvDecimalComma { get; set; }

    /// <summary>The exchange-rate file from <c>[currency] rates</c> in sinew.toml, used by <c>to zl</c> without <c>using</c>.</summary>
    public string? CurrencyRatesFile { get; set; }

    /// <summary>The exchange rates from sinew.toml, read the first time they are needed.</summary>
    public Rates? ProjectRates { get; set; }

    /// <summary>Looks up secrets for secret("NAME"): .env files and environment variables. Null when not set.</summary>
    public Func<string, string?> Secrets { get; set; } = System.Environment.GetEnvironmentVariable;

    /// <summary>Finds the packages named in <c>use</c>. Without one, <c>use</c> reports that no packages are installed.</summary>
    public IModuleResolver? Modules { get; set; }

    /// <summary>Readers that plugins add: <c>read pdf "a.pdf"</c>. They receive the full path (or the text as written) and options.</summary>
    public Dictionary<string, Func<string, RecordValue?, TextSpan, TableData>> Readers { get; } = new(StringComparer.Ordinal);

    /// <summary>Output formats that plugins add for save, by file extension without the dot.</summary>
    /// <summary>
    /// Databases that plugins add, by connection scheme: <c>read sql db "…"</c> whose connection starts with
    /// <c>sqlserver:</c> goes to the plugin that registered <c>sqlserver</c>.
    /// </summary>
    public Dictionary<string, SqlProvider> SqlProviders { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, Action<Value, string, RecordValue?, TextSpan>> Renderers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Channels that marks from plugins read, such as open and close, which chart() accepts too.</summary>
    public HashSet<string> PluginChannels { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Names plugins add for <c>show … as</c>, such as treemap: each makes the value to show from the shown value and
    /// its label.
    /// </summary>
    public Dictionary<string, PluginShow> PluginShows { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Databases named in <c>[databases]</c> of sinew.toml: <c>read sql db "…"</c> looks <c>db</c> up here.
    /// Values are connection strings; <c>${NAME}</c> in them is filled from secrets (.env, environment).
    /// </summary>
    public Dictionary<string, string> Databases { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The live session when the program runs under <c>sinew watch</c> or in the REPL: it records watched
    /// sources and live bindings, and re-runs what depends on them. Null for a plain run, where watch reads
    /// once and live binds once.
    /// </summary>
    public LiveSession? Live { get; set; }

    /// <summary>The parts of the reports being built, innermost last; show and text add to the last one.</summary>
    private readonly Stack<List<ReportItem>> _reports = new();

    /// <summary>The rounding mode of dec(n) without round:, from <c>[numbers] round</c> in sinew.toml.</summary>
    public RoundingMode DefaultRounding { get; set; } = RoundingMode.Nearest;

    /// <summary>Resolves a written type, with the units declared so far.</summary>
    public SinewType ResolveType(TypeExpr type) => TypeResolver.Resolve(type, Units, DefaultRounding);

    /// <summary>Runs a program and returns the value of its last expression statement.</summary>
    public Value Execute(ProgramSyntax program)
    {
        _depth = 0;
        StoppedForHelp = false;
        var statements = program.Statements;
        for (int i = 0; i < statements.Count; i++)
        {
            if (statements[i] is ArgsStatement misplaced && i > 0)
            {
                throw SinewException.Syntax(
                    statements.Take(i).Any(s => s is ArgsStatement) ? "a script has one args block" : "the args block must come first",
                    misplaced.Span.To(misplaced.Span) with { Length = 4 },
                    "declare all arguments in one args do … end block at the top of the script");
            }
        }

        if (!Globals.ContainsLocal("args") || AllowRebinding)
        {
            Globals.Define("args", ScriptArgumentParser.RawRecord(Arguments));
        }

        if (statements is [ArgsStatement args, ..])
        {
            if (!new ScriptArgumentParser(this, args).Bind(Globals))
            {
                StoppedForHelp = true;
                return NothingValue.Instance;
            }

            statements = [.. statements.Skip(1)];
        }
        else if (Arguments.Contains("--help"))
        {
            Output.WriteLine($"{ScriptName} declares no arguments (no args block); everything after -- is in args.raw.");
            StoppedForHelp = true;
            return NothingValue.Instance;
        }

        return ExecuteStatements(statements, Globals);
    }

    /// <summary>
    /// Runs a program as one report, for <c>sinew serve</c>: what it shows, prints and writes with text becomes the
    /// report's parts, in order. A program that shows a report of its own gives that report.
    /// </summary>
    public ReportValue ExecuteAsReport(ProgramSyntax program, string title)
    {
        _reports.Push([]);
        _printIntoReport = true;
        List<ReportItem> items;
        try
        {
            Execute(program);
        }
        finally
        {
            items = _reports.Pop();
            _printIntoReport = false;
            _lastPrint = null;
        }

        if (items is [ShowItem { Value: ReportValue only }])
        {
            return only;
        }

        return new ReportValue(
            title,
            [.. items.Select(i => i is ShowItem { Value: ReportValue inner } ? new SectionItem(inner.Title, inner.Items) : i)],
            Clock());
    }

    /// <summary>
    /// Runs a notebook cell: what it shows and prints goes into <paramref name="items"/>, as in a report,
    /// and its value comes back. The items stay in the list when the cell fails.
    /// </summary>
    public Value ExecuteCollecting(ProgramSyntax program, List<ReportItem> items)
    {
        _reports.Push(items);
        _printIntoReport = true;
        try
        {
            return Execute(program);
        }
        finally
        {
            _reports.Pop();
            _printIntoReport = false;
            _lastPrint = null;
        }
    }

    private bool _printIntoReport;
    private TextItem? _lastPrint;

    /// <summary>Under <c>sinew serve</c>, print adds its line to the report; lines printed one after another stay together.</summary>
    internal bool TryPrintIntoReport(string line)
    {
        if (!_printIntoReport || _reports.Count == 0)
        {
            return false;
        }

        var items = _reports.Peek();
        if (_lastPrint is not null && items.Count > 0 && ReferenceEquals(items[^1], _lastPrint))
        {
            _lastPrint = new TextItem(_lastPrint.Text + "\n" + line, Printed: true);
            items[^1] = _lastPrint;
        }
        else
        {
            _lastPrint = new TextItem(line, Printed: true);
            items.Add(_lastPrint);
        }

        return true;
    }

    /// <summary>Runs a package's file in <paramref name="scope"/>; its top-level names become the package's.</summary>
    public void ExecuteModule(ProgramSyntax program, Environment scope)
    {
        if (program.Statements.FirstOrDefault(s => s is ArgsStatement) is { } args)
        {
            throw SinewException.Syntax("a package cannot have an args block; only programs take arguments", args.Span with { Length = 4 });
        }

        ExecuteStatements(program.Statements, scope);
    }

    private readonly ModuleCache _modules = new();

    /// <summary>Loads the package <paramref name="name"/> once; later calls return the same names.</summary>
    public ModuleValue LoadModule(string name, TextSpan span) => _modules.Load(this, name, span);

    private Value ExecuteStatements(IReadOnlyList<Statement> statements, Environment env)
    {
        Value last = NothingValue.Instance;
        foreach (var statement in statements)
        {
            last = Live is { } live && env == Globals
                ? live.RunTopLevel(statement, () => ExecuteStatement(statement, env))
                : ExecuteStatement(statement, env);
        }

        return last;
    }

    /// <summary>Runs one top-level statement again, for a live refresh: names may be bound again.</summary>
    internal Value Rerun(Statement statement)
    {
        _rebinding = true;
        try
        {
            return ExecuteStatement(statement, Globals);
        }
        finally
        {
            _rebinding = false;
        }
    }

    private bool _rebinding;

    private Value ExecuteStatement(Statement statement, Environment env)
    {
        ThrowIfCancelled();
        switch (statement)
        {
            case BindingStatement binding:
            {
                if (binding.Live && env != Globals)
                {
                    throw SinewException.Runtime("live bindings belong at the top level of a program", binding.Span with { Length = 4 }, "move it out of the block or function, or bind it with =");
                }

                var value = Evaluate(binding.Value, env);
                if (binding.Type is not null)
                {
                    var type = ResolveType(binding.Type);
                    value = Coerce(value, type, binding.Value.Span, $"'{binding.Name}'");
                }

                Bind(env, binding.Name, binding.NameSpan, value);
                return NothingValue.Instance;
            }

            case WatchStatement watch:
            {
                if (env != Globals && !_rebinding)
                {
                    throw SinewException.Runtime("watch belongs at the top level of a program", watch.Span with { Length = 5 }, "move it out of the block or function");
                }

                var (table, source) = Watching.Open(this, watch, env);
                Bind(env, watch.Name, watch.NameSpan, table);
                Live?.Register(source);
                return NothingValue.Instance;
            }

            case TextStatement text:
            {
                if (_reports.Count == 0)
                {
                    throw SinewException.Runtime(
                        "text adds a paragraph to a report, and this line is not inside one",
                        text.Span with { Length = 4 },
                        "use print(…) to write a line, or put it in report \"Title\" do … end");
                }

                var value = Evaluate(text.Value, env);
                RefuseMixedMoney(value, text.Value.Span);
                _reports.Peek().Add(new TextItem(ValueText.ToText(value)));
                return NothingValue.Instance;
            }

            case SectionStatement section:
            {
                if (_reports.Count == 0)
                {
                    throw SinewException.Runtime(
                        "a section belongs inside a report",
                        section.Span with { Length = 7 },
                        "write: report \"Title\" do section \"Part\" do … end end");
                }

                string title = ValueText.ToText(Evaluate(section.Title, env));
                _reports.Push([]);
                List<ReportItem> items;
                try
                {
                    ExecuteStatements(section.Body.Statements, new Environment(env));
                }
                finally
                {
                    items = _reports.Pop();
                }

                _reports.Peek().Add(new SectionItem(title, [.. items]));
                return NothingValue.Instance;
            }

            case FunctionStatement function:
            {
                var types = function.Parameters
                    .Select(p => p.Type is null ? null : ResolveType(p.Type))
                    .ToList();
                Bind(env, function.Name, function.NameSpan, new UserFunction(function, env, types));
                return NothingValue.Instance;
            }

            case ShowStatement show:
                return Show(show.Value, show.As, env);

            case UnitStatement unit:
                UnitArithmetic.Declare(Units, unit, AllowRebinding);
                return NothingValue.Instance;

            case SchemaStatement schema:
                foreach (var column in schema.Columns)
                {
                    ResolveType(column.Type); // a misspelt type or unit stops here, not at the read
                }

                Bind(env, schema.Name, schema.NameSpan, new SchemaValue(schema.Name, schema.Columns));
                return NothingValue.Instance;

            case CheckStatement check:
                Checks.Run(this, check, env);
                return NothingValue.Instance;

            case ExpressionStatement { Expr: ExplainExpr explain }:
                // explain and why print what they found; piped on (why t[1] | show) they are values
                Output.WriteLine(ValueText.ToText(Evaluate(explain, env)));
                return NothingValue.Instance;

            case ArgsStatement args:
                throw SinewException.Syntax("the args block must come first", args.Span with { Length = 4 });

            case UseStatement use:
            {
                var module = LoadModule(use.Module, use.ModuleSpan);
                if (use.Imports is null)
                {
                    Bind(env, use.Alias ?? use.Module, use.ModuleSpan, module);
                }
                else
                {
                    foreach (var import in use.Imports)
                    {
                        Bind(env, import.BoundName, import.Span, ModuleMembers.Get(module, import.Name, import.Span));
                    }
                }

                return NothingValue.Instance;
            }

            case ExpressionStatement expression:
                return Evaluate(expression.Expr, env);

            default:
                throw new InvalidOperationException($"Unknown statement {statement.GetType().Name}");
        }
    }

    /// <summary>
    /// Shows a value. <c>as bars</c> names a representation; <c>as chart(x: …)</c> pipes the value into
    /// that call and shows the result.
    /// </summary>
    private NothingValue Show(Expr valueExpr, Expr? representation, Environment env)
    {
        string? label = LabelOf(valueExpr);
        if (_reports.Count > 0)
        {
            // inside a report, show adds the value to the report; it is drawn when the report is shown or saved
            Value shown;
            string? named = null;
            TextSpan? namedSpan = null;
            if (representation is CallExpr { Callee: NameExpr reportCallee } reportCall)
            {
                shown = EvaluatePipe(new PipeExpr(valueExpr.Span.To(reportCall.Span), valueExpr, reportCallee, reportCall.Arguments), env);
            }
            else
            {
                if (representation is not null and not NameExpr)
                {
                    throw SinewException.Runtime("expected a representation such as bars or histogram after 'as'", representation.Span);
                }

                shown = Shown(Evaluate(valueExpr, env), valueExpr.Span);
                named = (representation as NameExpr)?.Name;
                namedSpan = representation?.Span;
            }

            _reports.Peek().Add(new ShowItem(shown, label, named, namedSpan));
            return NothingValue.Instance;
        }

        string text;
        if (representation is CallExpr { Callee: NameExpr callee } call)
        {
            var value = EvaluatePipe(new PipeExpr(valueExpr.Span.To(call.Span), valueExpr, callee, call.Arguments), env);
            text = Pictures?.Show(value, label, null, null) ?? Preview(value, label);
        }
        else if (representation is not null)
        {
            if (representation is not NameExpr name)
            {
                throw SinewException.Runtime("expected a representation such as bars or histogram after 'as'", representation.Span);
            }

            var value = Shown(Evaluate(valueExpr, env), valueExpr.Span);
            text = Pictures is { } pictures ? pictures.Show(value, label, name.Name, name.Span) : Preview(value, label);
        }
        else
        {
            var value = Shown(Evaluate(valueExpr, env), valueExpr.Span);
            text = Pictures?.Show(value, label, null, null) ?? Preview(value, label);
        }

        Output.WriteLine(text);
        return NothingValue.Instance;
    }

    private Value Shown(Value value, TextSpan span)
    {
        RefuseMixedMoney(value, span);
        return value;
    }

    /// <summary>The name a shown pipeline starts from: <c>show monthly | top 5</c> is labelled "monthly".</summary>
    private static string? LabelOf(Expr expr) => expr switch
    {
        NameExpr name => name.Name,
        VariableExpr variable => variable.Name,
        PipeExpr pipe => LabelOf(pipe.Input),
        _ => null,
    };

    /// <summary>A sum of different currencies can only be converted; keeping or showing it would hide the mix.</summary>
    public static void RefuseMixedMoney(Value value, TextSpan span)
    {
        if (value is MixedMoneyValue mixed)
        {
            string target = mixed.Amounts[0].Unit!.Name;
            throw SinewException.Runtime(
                $"{ValueText.Repr(value)} adds different currencies, which never convert by themselves",
                span,
                $"convert it with exchange rates: (… | to {target} using rates)");
        }
    }

    private void Bind(Environment env, string name, TextSpan span, Value value)
    {
        RefuseMixedMoney(value, span);
        if (env.ContainsLocal(name) && !((AllowRebinding || _rebinding) && env == Globals))
        {
            throw SinewException.Runtime(
                $"'{name}' is already bound",
                span,
                "values are immutable: pick a new name");
        }

        env.Define(name, value);
    }

    // ----- Expressions -----

    public Value Evaluate(Expr expr, Environment env)
    {
        switch (expr)
        {
            case NumberExpr number when Durations.FromLiteral(number, Units) is { } duration:
                return duration;
            case NumberExpr number:
                return new NumberValue(number.Value, number.Unit is null ? null : TypeResolver.ResolveUnit(number.Unit, Units, inType: false));
            case BoolExpr boolean:
                return BoolValue.Of(boolean.Value);
            case StringExpr text:
                return EvaluateString(text, env);
            case DateExpr date:
                return new DateValue(date.Value);
            case DateTimeExpr dateTime:
                return new DateTimeValue(dateTime.Value);
            case NameExpr name:
                return Lookup(name.Name, name.Span, env);
            case VariableExpr variable:
                return Lookup(variable.Name, variable.Span, env);
            case ListExpr list:
                return new ListValue([.. list.Items.Select(item => Evaluate(item, env))]);
            case RecordExpr record:
                return new RecordValue([.. record.Fields.Select(f => new KeyValuePair<string, Value>(f.Name, Evaluate(f.Value, env)))]);
            case UnaryExpr unary:
                return EvaluateUnary(unary, env);
            case BinaryExpr binary:
                return EvaluateBinary(binary, env);
            case MemberExpr member:
                return EvaluateMember(member, env);
            case IndexExpr index:
                return EvaluateIndex(index, env);
            case CallExpr call:
            {
                var callee = Evaluate(call.Callee, env);
                if (callee is not FunctionValue && call.Callee is NameExpr { Name: var calleeName } && Root.TryGet(calleeName, out var builtin) && builtin is FunctionValue)
                {
                    // count = 3 does not hide count(): a binding that is not a function never hides a built-in one
                    callee = builtin;
                }

                if (callee is not FunctionValue function)
                {
                    throw SinewException.Runtime($"a {callee.TypeName} cannot be called like a function", call.Callee.Span);
                }

                if (function is SyntaxFunction syntax)
                {
                    return syntax.Body(new SyntaxCall(this, env, syntax, null, call.Span, call.Arguments, call.Span));
                }

                if (function is VerbFunction verb)
                {
                    // where(t, amount > 0): the first argument is the table
                    if (call.Arguments.Count == 0 || !call.Arguments[0].IsPositional)
                    {
                        if (verb.Fallback is { } fallback)
                        {
                            return Invoke(fallback, EvaluateArguments(fallback, null, call.Arguments, env), call.Span);
                        }

                        throw SinewException.Runtime($"{verb.VerbName} needs a table first, as in t | {verb.Usage}", call.Span);
                    }

                    var first = new ArgumentValue(null, Evaluate(call.Arguments[0].Value, env), call.Arguments[0].Span);
                    if (first.Value is not TableValue && verb.Fallback is { } scalar)
                    {
                        return Invoke(scalar, EvaluateArguments(scalar, first, [.. call.Arguments.Skip(1)], env), call.Span);
                    }

                    return InvokeVerb(verb, first.Value, first.Span, [.. call.Arguments.Skip(1)], env, call.Span, call.Callee.Span);
                }

                return Invoke(function, EvaluateArguments(function, null, call.Arguments, env), call.Span);
            }

            case ReadExpr read:
                return Read(read, env);
            case ShowExpr show:
                return Show(show.Value, show.As, env);

            case IsMissingExpr missing:
                return BoolValue.Of((Evaluate(missing.Value, env) is MissingValue) != missing.Negated);
            case IsUniqueExpr unique:
                return BoolValue.Of(Checks.IsUnique(Evaluate(unique.Value, env), unique.Value.Span));
            case NoMissingExpr noMissing:
                return Evaluate(noMissing.Value, env) switch
                {
                    ListValue list => BoolValue.Of(!list.Items.Any(v => v is MissingValue)),
                    MissingValue => BoolValue.False,
                    _ => BoolValue.True,
                };
            case WithinExpr within:
                return Checks.Within(this, Evaluate(within.Value, env), Evaluate(within.Amount, env), within);
            case ExplainExpr explain:
                return explain.Why
                    ? Provenance.Why(this, Evaluate(explain.Target, env), explain)
                    : Provenance.Explain(this, Evaluate(explain.Target, env), explain);
            case TypeLiteralExpr type:
                return new TypeValue(ResolveType(type.Type));
            case OrderExpr order:
                throw SinewException.Syntax("desc and asc only work in sort, top and rank", order.Span);

            case PipeExpr pipe:
                return EvaluatePipe(pipe, env);
            case IfExpr ifExpr:
                return EvaluateIf(ifExpr, env);
            case LambdaExpr lambda:
                return new UserFunction(lambda.Declaration, env, [.. lambda.Parameters.Select(_ => (SinewType?)null)]);
            case BlockExpr block:
                return ExecuteStatements(block.Statements, new Environment(env));
            case ReportExpr report:
                return Report(report, env);
            default:
                throw new InvalidOperationException($"Unknown expression {expr.GetType().Name}");
        }
    }

    /// <summary>A name after |, which may be a package's function: sales | charts_extra.waterfall.</summary>
    private static Value LookupFunction(string name, TextSpan span, Environment env)
    {
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            return Lookup(name, span, env);
        }

        var target = Lookup(name[..dot], span with { Length = dot }, env);
        return target is ModuleValue module
            ? ModuleMembers.Get(module, name[(dot + 1)..], span)
            : throw SinewException.Runtime($"'{name[..dot]}' is a {target.TypeName}, not a package", span with { Length = dot });
    }

    private static Value Lookup(string name, TextSpan span, Environment env)
    {
        if (env.TryGet(name, out var value))
        {
            return value;
        }

        throw SinewException.Runtime($"unknown name '{name}'", span, Suggestions.DidYouMean(name, env.AllNames()));
    }

    private ReportValue Report(ReportExpr report, Environment env)
    {
        string title = ValueText.ToText(Evaluate(report.Title, env));
        _reports.Push([]);
        List<ReportItem> items;
        try
        {
            ExecuteStatements(report.Body.Statements, new Environment(env));
        }
        finally
        {
            items = _reports.Pop();
        }

        return new ReportValue(title, [.. items], Clock());
    }

    private Value Read(ReadExpr read, Environment env)
    {
        if (read.Schema is not null)
        {
            read = read with { Types = SchemaTypes(read, Evaluate(read.Schema, env)), Schema = null };
        }

        if (read.Format == "xlsx")
        {
            return ReadXlsx(read, env);
        }

        if (read.Format == "sql")
        {
            return ReadSql(read, env);
        }

        if (read.Format is "json" or "ndjson" or "parquet" or "arrow")
        {
            return ReadFile(read, env);
        }

        if (read.Format != "csv" && Readers.TryGetValue(read.Format, out var reader))
        {
            if (read.Source is null)
            {
                throw SinewException.Runtime($"read {read.Format} needs a source after the format", read.Span);
            }

            var sourceValue = Evaluate(read.Source, env);
            string pluginSource = sourceValue switch
            {
                TextValue t when !t.Value.Contains("://", StringComparison.Ordinal) && !Path.IsPathRooted(t.Value) &&
                                 (File.Exists(Path.Combine(Tables.BaseDirectory, t.Value)) || Inputs is { IsReplay: true }) =>
                    InputFile(Path.GetFullPath(Path.Combine(Tables.BaseDirectory, t.Value)), read.Source.Span),
                TextValue t => t.Value,
                SecretValue secret => secret.Secret,
                _ => throw SinewException.Runtime($"read {read.Format} needs text after the format, got a {sourceValue.TypeName}", read.Source.Span),
            };
            var optionValue = read.Options is null ? null : Evaluate(read.Options, env);
            if (optionValue is not (null or RecordValue))
            {
                throw SinewException.Runtime("the options after 'with' must be a record, as in with { pages: 2 }", read.Options!.Span);
            }

            var data = reader(pluginSource, optionValue as RecordValue, read.Span);
            if (read.Types.Count > 0)
            {
                var names = data.Schema.Names.ToList();
                data = TableData.FromColumns(names, Declare(names, [.. Enumerable.Range(0, names.Count).Select(data.Column)], read.Types), data.Sources);
            }

            return new TableValue(new DataNode(read.Span, data), Tables);
        }

        if (read.Format != "csv")
        {
            string when = Readers.Count == 0
                ? "is not a format Sinew knows"
                : "is not a format Sinew or its plugins know (plugins read: " + string.Join(", ", Readers.Keys) + ")";
            throw SinewException.Runtime($"read {read.Format} {when}", read.FormatSpan,
                Suggestions.DidYouMean(read.Format, ["csv", "xlsx", "sql", "json", "ndjson", "parquet", "arrow"]) ??
                "Sinew reads csv, xlsx, sql, json, ndjson, parquet and arrow: read csv \"file.csv\"");
        }

        var declared = read.Types.Select(t => new DeclaredColumn(t.Name, ResolveType(t.Type), t.Span)).ToList();
        var options = CsvOptionsFrom(read.Options is null ? null : Evaluate(read.Options, env), read.Options?.Span ?? read.Span);
        options = options with { DecimalComma = options.DecimalComma ?? CsvDecimalComma };
        CsvSource source;
        if (read.Source is null)
        {
            if (Tables.Stdin is not { } stdin)
            {
                throw SinewException.Runtime("nothing was piped into this script", read.Span, "pipe a file in: sinew run script.snw < data.csv");
            }

            source = CsvSource.FromText(ReadStdin(stdin, read.Span), "stdin", options, declared, read.Span, Tables.Notes);
            source.ReadAt = Clock();
            Tables.Stdin = null;
            return new TableValue(new DataNode(read.Span, Tables.Execute(new ScanNode(read.Span, source))) { Source = source }, Tables);
        }

        var pathValue = Evaluate(read.Source, env);
        if (pathValue is not TextValue path)
        {
            throw SinewException.Runtime($"read csv needs a file name, got a {pathValue.TypeName}", read.Source.Span);
        }

        string full = Path.GetFullPath(Path.Combine(Tables.BaseDirectory, path.Value));
        if (!File.Exists(full) && Inputs is not { IsReplay: true })
        {
            throw SinewException.Runtime($"file not found: {path.Value}", read.Source.Span, "relative paths start from the folder sinew runs in");
        }

        source = CsvSource.FromFile(InputFile(full, read.Source.Span), Path.GetFileName(full), options, declared, read.Span, Tables.Notes);
        source.ReadAt = Clock();
        _ = source.Schema; // detect and report the file's shape now, before anything else runs
        return new TableValue(new ScanNode(read.Span, source), Tables);
    }

    /// <summary>
    /// <c>read json "orders.json"</c>, <c>read ndjson</c>, <c>read parquet</c> and <c>read arrow</c>: files read
    /// whole into memory. JSON also reads stdin and takes <c>with { path: "data.items" }</c>.
    /// </summary>
    /// <summary>The column types of <c>read … as Sale</c>: the schema's, with the ones in <c>as { … }</c> winning.</summary>
    internal static IReadOnlyList<ColumnTypeDecl> SchemaTypes(ReadExpr read, Value schema)
    {
        if (schema is not SchemaValue named)
        {
            throw SinewException.Runtime(
                $"'{read.Schema!.Span.Text}' is a {schema.TypeName}, not a schema",
                read.Schema.Span,
                "declare one with: type Sale = { amount: dec(2), date: date }");
        }

        return [.. named.Columns.Where(c => !read.Types.Any(t => t.Name == c.Name)), .. read.Types];
    }

    private TableValue ReadFile(ReadExpr read, Environment env)
    {
        bool json = read.Format is "json" or "ndjson";
        string? jsonPath = null;
        if (read.Options is not null)
        {
            if (Evaluate(read.Options, env) is not RecordValue options)
            {
                throw SinewException.Runtime("the options after 'with' must be a record, as in with { path: \"data.items\" }", read.Options.Span);
            }

            foreach (var (key, field) in options.Fields)
            {
                if (json && key == "path")
                {
                    jsonPath = RequireText(field, read.Options.Span, "path");
                    continue;
                }

                throw SinewException.Runtime($"read {read.Format} has no option '{key}'", read.Options.Span,
                    json ? "options: path, the part of the document that holds the rows, as in with { path: \"data.items\" }" : $"read {read.Format} takes no options");
            }
        }

        byte[] bytes;
        string name;
        if (read.Source is null)
        {
            if (!json)
            {
                throw SinewException.Runtime($"read {read.Format} needs a file name", read.Span, $"write: read {read.Format} \"data.{read.Format}\"");
            }

            if (Tables.Stdin is not { } stdin)
            {
                throw SinewException.Runtime("nothing was piped into this script", read.Span, "pipe a file in: sinew run script.snw < data.json");
            }

            bytes = System.Text.Encoding.UTF8.GetBytes(ReadStdin(stdin, read.Span));
            Tables.Stdin = null;
            name = "stdin";
        }
        else
        {
            var pathValue = Evaluate(read.Source, env);
            if (pathValue is not TextValue path)
            {
                throw SinewException.Runtime($"read {read.Format} needs a file name, got a {pathValue.TypeName}", read.Source.Span);
            }

            string full = Path.GetFullPath(Path.Combine(Tables.BaseDirectory, path.Value));
            if (!File.Exists(full) && Inputs is not { IsReplay: true })
            {
                throw SinewException.Runtime($"file not found: {path.Value}", read.Source.Span, "relative paths start from the folder sinew runs in");
            }

            bytes = File.ReadAllBytes(InputFile(full, read.Source.Span));
            name = Path.GetFileName(full);
        }

        IReadOnlyList<string> names;
        IReadOnlyList<Value[]> columns;
        int rows;
        switch (read.Format)
        {
            case "parquet":
                (names, columns, rows) = Formats.ParquetSource.Read(bytes, name, read.Span);
                break;
            case "arrow":
                (names, columns, rows) = Formats.ArrowSource.Read(bytes, name, read.Span);
                break;
            default:
            {
                bool lines = read.Format == "ndjson" || name.EndsWith(".ndjson", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase);
                var result = Formats.JsonSource.Read(Formats.JsonSource.Decode(bytes), lines, jsonPath, name, read.Span);
                (names, columns, rows) = (result.Names, result.Columns, result.Rows);
                break;
            }
        }

        var info = new SourceInfo(name, SourceInfo.Hash(bytes), Clock(), rows);
        Tables.Notes.WriteLine($"note: read {name}: {Schema.Plural(rows, "row")}, {Schema.Plural(names.Count, "column")}");
        var declared = Declare(names, columns, read.Types);
        TableData data;
        try
        {
            data = TableData.FromColumns(names, declared, [name], rowCount: rows);
        }
        catch (SinewException ex) when (ex.Span is null)
        {
            throw new SinewException(ex.Kind, ex.Message, read.Span, ex.Hint);
        }

        return new TableValue(new DataNode(read.Span, data) { Origins = [info] }, Tables);
    }

    /// <summary><c>read xlsx "book.xlsx" [sheet "March"] [range "B3:F40"]</c>, or the same with { sheet:, range: }.</summary>
    private TableValue ReadXlsx(ReadExpr read, Environment env)
    {
        if (read.Source is null)
        {
            throw SinewException.Runtime("read xlsx needs a file name", read.Span, "write: read xlsx \"sales.xlsx\" sheet \"March\"");
        }

        var pathValue = Evaluate(read.Source, env);
        if (pathValue is not TextValue path)
        {
            throw SinewException.Runtime($"read xlsx needs a file name, got a {pathValue.TypeName}", read.Source.Span);
        }

        string? sheet = read.Sheet is null ? null : RequireText(Evaluate(read.Sheet, env), read.Sheet.Span, "sheet");
        string? range = read.Range is null ? null : RequireText(Evaluate(read.Range, env), read.Range.Span, "range");
        if (read.Options is not null)
        {
            if (Evaluate(read.Options, env) is not RecordValue options)
            {
                throw SinewException.Runtime("the options after 'with' must be a record, as in with { sheet: \"March\" }", read.Options.Span);
            }

            foreach (var (key, field) in options.Fields)
            {
                switch (key)
                {
                    case "sheet":
                        sheet = RequireText(field, read.Options.Span, "sheet");
                        break;
                    case "range":
                        range = RequireText(field, read.Options.Span, "range");
                        break;
                    default:
                        throw SinewException.Runtime($"read xlsx has no option '{key}'", read.Options.Span,
                            Suggestions.DidYouMean(key, ["sheet", "range"]) ?? "options: sheet, range");
                }
            }
        }

        string full = Path.GetFullPath(Path.Combine(Tables.BaseDirectory, path.Value));
        if (!File.Exists(full) && Inputs is not { IsReplay: true })
        {
            throw SinewException.Runtime($"file not found: {path.Value}", read.Source.Span, "relative paths start from the folder sinew runs in");
        }

        return ReadXlsxFile(InputFile(full, read.Source.Span), sheet, range, read.Types, read.Span);
    }

    internal TableValue ReadXlsxFile(string full, string? sheet, string? range, IReadOnlyList<ColumnTypeDecl> types, TextSpan span)
    {
        var result = XlsxSource.Read(full, Path.GetFileName(full), sheet, range, Clock(), span);
        Tables.Notes.WriteLine($"note: read {Path.GetFileName(full)} sheet \"{result.Name}\" {result.Range}: {Schema.Plural(result.Info.Rows, "row")}, {Schema.Plural(result.Names.Count, "column")}");
        var sheetData = Declare(result.Names, result.Columns, types);
        var node = new DataNode(span, TableData.FromColumns(result.Names, sheetData, [result.Info.Name])) { Origins = [result.Info] };
        return new TableValue(node, Tables);
    }

    /// <summary><c>as { col: type }</c> after a reader that does not take types while reading: each value is converted.</summary>
    private IReadOnlyList<Value[]> Declare(IReadOnlyList<string> names, IReadOnlyList<Value[]> columns, IReadOnlyList<ColumnTypeDecl> types)
    {
        if (types.Count == 0)
        {
            return columns;
        }

        var result = columns.ToList();
        foreach (var declared in types)
        {
            int index = names.ToList().IndexOf(declared.Name);
            if (index < 0)
            {
                throw SinewException.Runtime($"there is no column '{declared.Name}' to declare", declared.Span,
                    Suggestions.DidYouMean(declared.Name, names) ?? "columns: " + string.Join(", ", names));
            }

            var type = ResolveType(declared.Type);
            result[index] = [.. columns[index].Select(v => v is MissingValue ? v : Coerce(v, type, declared.Span, $"column '{declared.Name}'"))];
        }

        return result;
    }

    private static string RequireText(Value value, TextSpan span, string what)
        => value is TextValue t ? t.Value : throw SinewException.Runtime($"{what} must be text, got a {value.TypeName}", span);

    /// <summary>
    /// <c>read sql db "select …" [with { name: value }]</c>. The database is a name from [databases] in
    /// sinew.toml, a secret, or the path of a SQLite file. Options after with are query parameters (@name).
    /// </summary>
    private TableValue ReadSql(ReadExpr read, Environment env)
    {
        var queryValue = Evaluate(read.Query!, env);
        if (queryValue is not TextValue query)
        {
            throw SinewException.Runtime($"the query must be text, got a {queryValue.TypeName}", read.Query!.Span);
        }

        RecordValue? parameters = null;
        if (read.Options is not null)
        {
            parameters = Evaluate(read.Options, env) as RecordValue
                ?? throw SinewException.Runtime("the parameters after 'with' must be a record, as in with { since: @2026-11-01 }", read.Options.Span);
        }

        TimeSpan? cacheFor = null;
        if (read.Cache is not null)
        {
            cacheFor = Evaluate(read.Cache, env) is DurationValue { Value: var age } && age > TimeSpan.Zero
                ? age
                : throw SinewException.Runtime("cache needs how long rows may be reused, such as cache 1 h or cache 30 min", read.Cache.Span);
        }

        string oneLine = string.Join(' ', query.Value.Split((char[])['\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        string Name(string label) => $"{(label.Length > 0 ? label : "database")}: {(oneLine.Length > 60 ? oneLine[..57] + "…" : oneLine)}";

        // a query is known by the database as written in the script, the query and its parameters, never by
        // the connection's secrets, so a replay needs no connection
        string key = read.Source!.Span.Text + "\n" + query.Value + "\n" + (parameters is null ? "" : ValueText.Repr(parameters));
        string label;
        Func<TableData> run;
        DataNode? direct = null; // the rows as the database gave them, with their provenance, when they were not stored
        if (Inputs is { IsReplay: true })
        {
            label = read.Source switch
            {
                NameExpr databaseName when !env.TryGet(databaseName.Name, out _) => databaseName.Name,
                StringExpr { Segments: [TextSegment { Text: var literal }] } when !literal.Contains('=', StringComparison.Ordinal) =>
                    Path.GetFileName(literal.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase) ? literal[7..] : literal),
                _ => "database",
            };
            run = () => throw new InvalidOperationException("a replay sends no queries");
        }
        else
        {
            (string text, label, var connectionSpan) = SqlConnectionText(read.Source!, env);
            if (SqlSource.Scheme(text) is { } scheme && SqlProviders.TryGetValue(scheme, out var provider))
            {
                run = () => provider.Query(text.Trim(), query.Value, parameters, read.Span);
            }
            else
            {
                var connection = SqlSource.Parse(text, Tables.BaseDirectory, connectionSpan, SqlProviders.Keys);
                if (label.Length == 0)
                {
                    label = connection.Provider == SqlSource.Provider.Sqlite && !text.Contains('=', StringComparison.Ordinal)
                        ? Path.GetFileName(text.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase) ? text[7..] : text)
                        : "database";
                }

                string queryName = Name(label);
                run = () =>
                {
                    direct = SqlSource.Read(connection, queryName, query.Value, parameters, Clock(), read.Span);
                    return direct.Result!;
                };
            }

            if (cacheFor is { } maxAge && QueryCache is { } cache)
            {
                var uncached = run;
                string cacheKey = text + "\n" + key; // the cache is per connection, which it stores only as part of a hash
                string cacheLabel = label;
                run = () =>
                {
                    var (rows, cachedAt) = cache.Get(cacheKey, maxAge, Clock(), Name(cacheLabel), uncached, read.Span, cacheLabel, query.Value);
                    if (cachedAt is { } at)
                    {
                        Tables.Notes.WriteLine($"note: {(cacheLabel.Length > 0 ? cacheLabel : "database")}: rows from the cache, {Snapshots.QueryCache.Age(at, Clock())} old");
                    }

                    return rows;
                };
            }
        }

        string name = Name(label);
        var rows = Inputs is { } inputs ? inputs.Query(key, name, run, read.Span) : run();
        DataNode node = direct is not null && ReferenceEquals(direct.Result, rows) ? direct : SqlSource.WithProvenance(rows, name, query.Value, Clock(), read.Span);
        var data = node.Result!;
        Tables.Notes.WriteLine($"note: read {(label.Length > 0 ? label : "database")}: {Schema.Plural(data.RowCount, "row")}, {Schema.Plural(data.Schema.Count, "column")}");
        if (read.Types.Count > 0)
        {
            var names = data.Schema.Names.ToList();
            var columns = Declare(names, [.. Enumerable.Range(0, names.Count).Select(data.Column)], read.Types);
            node = new DataNode(read.Span, TableData.FromColumns(names, columns, data.Sources)) { Origins = node.Origins };
        }

        return new TableValue(node, Tables);
    }

    /// <summary>The connection text behind <c>read sql db</c>, with secrets filled in, and a label for messages ("" when it comes from the text).</summary>
    internal (string Text, string Label, TextSpan Span) SqlConnectionText(Expr source, Environment env)
    {
        if (source is NameExpr name && !env.TryGet(name.Name, out _))
        {
            if (!Databases.TryGetValue(name.Name, out var template))
            {
                throw SinewException.Runtime(
                    $"unknown database '{name.Name}'",
                    name.Span,
                    Databases.Count > 0
                        ? Suggestions.DidYouMean(name.Name, Databases.Keys) ?? "databases in sinew.toml: " + string.Join(", ", Databases.Keys)
                        : $"name it in sinew.toml: [databases] {name.Name} = \"${{DB_URL}}\", with DB_URL in .env");
            }

            return (ExpandSecrets(template, name.Span), name.Name, name.Span);
        }

        var value = Evaluate(source, env);
        switch (value)
        {
            case SecretValue secret:
                return (secret.Secret, $"secret {secret.Name}", source.Span);
            case TextValue text:
                if (SqlSource.HoldsPassword(text.Value))
                {
                    throw SinewException.Runtime(
                        "a password must not be written in the script",
                        source.Span,
                        "put the connection in .env and use secret(\"DB_URL\"), or name it in sinew.toml under [databases]");
                }

                return (text.Value, "", source.Span);
            default:
                throw SinewException.Runtime(
                    $"read sql needs a database, got a {value.TypeName}",
                    source.Span,
                    "a name from [databases] in sinew.toml, secret(\"DB_URL\"), or \"sqlite:file.db\"");
        }
    }

    /// <summary>Fills <c>${NAME}</c> in a connection string from secrets; a missing one is an error.</summary>
    public string ExpandSecrets(string template, TextSpan span)
    {
        var sb = new System.Text.StringBuilder();
        int i = 0;
        while (i < template.Length)
        {
            int open = template.IndexOf("${", i, StringComparison.Ordinal);
            if (open < 0)
            {
                sb.Append(template, i, template.Length - i);
                break;
            }

            int close = template.IndexOf('}', open);
            if (close < 0)
            {
                throw SinewException.Runtime("a ${ in the database connection has no closing }", span);
            }

            sb.Append(template, i, open - i);
            string key = template[(open + 2)..close];
            string? secret = Secrets(key) ?? throw SinewException.Runtime(
                $"secret {key} is not set",
                span,
                $"add {key}=… to .env, or set the environment variable");
            sb.Append(secret);
            i = close + 1;
        }

        return sb.ToString();
    }

    internal static CsvOptions CsvOptionsFrom(Value? value, TextSpan span)
    {
        if (value is null)
        {
            return new CsvOptions();
        }

        if (value is not RecordValue record)
        {
            throw SinewException.Runtime("the options after 'with' must be a record, as in with { sep: \";\" }", span);
        }

        var options = new CsvOptions();
        foreach (var (key, field) in record.Fields)
        {
            options = (key, field) switch
            {
                ("sep", TextValue { Value: [var c] }) => options with { Separator = c },
                ("sep", TextValue { Value: "tab" or "\t" }) => options with { Separator = '\t' },
                ("decimal", TextValue { Value: "," or "." } d) => options with { DecimalComma = d.Value == "," },
                ("header", BoolValue b) => options with { Header = b.Value },
                ("encoding", TextValue e) => options with { Encoding = EncodingFor(e.Value, span) },
                ("sep" or "decimal" or "header" or "encoding", _) => throw SinewException.Runtime(
                    $"option '{key}' cannot be {ValueText.Repr(field)}",
                    span,
                    "sep: one character or \"tab\"; decimal: \",\" or \".\"; header: true or false; encoding: a name such as \"windows-1250\""),
                _ => throw SinewException.Runtime($"read csv has no option '{key}'", span,
                    Suggestions.DidYouMean(key, ["sep", "decimal", "header", "encoding"]) ?? "options: sep, decimal, header, encoding"),
            };
        }

        return options;
    }

    private static System.Text.Encoding EncodingFor(string name, TextSpan span)
    {
        try
        {
            return CsvSource.EncodingByName(name);
        }
        catch (ArgumentException)
        {
            throw SinewException.Runtime($"unknown encoding '{name}'", span, "try \"utf-8\" or \"windows-1250\"");
        }
    }

    private TextValue EvaluateString(StringExpr text, Environment env)
    {
        if (text.Segments is [TextSegment only])
        {
            return new TextValue(only.Text);
        }

        var sb = new System.Text.StringBuilder();
        foreach (var segment in text.Segments)
        {
            switch (segment)
            {
                case TextSegment literal:
                    sb.Append(literal.Text);
                    break;
                case ExprSegment embedded:
                    sb.Append(ValueText.ToText(Evaluate(embedded.Expr, env)));
                    break;
            }
        }

        return new TextValue(sb.ToString());
    }

    private Value EvaluateUnary(UnaryExpr unary, Environment env)
    {
        var operand = Evaluate(unary.Operand, env);
        return operand is MissingValue ? operand : ApplyUnary(unary, operand);
    }

    public static Value ApplyUnary(UnaryExpr unary, Value operand)
    {
        return (unary.Op, operand) switch
        {
            (UnaryOp.Negate, NumberValue n) => n.With(-n.Value),
            (UnaryOp.Negate, UncertainValue u) => Uncertainty.Negate(u),
            (UnaryOp.Negate, FloatValue f) => new FloatValue(-f.Value),
            (UnaryOp.Negate, DurationValue d) => new DurationValue(-d.Value),
            (UnaryOp.Not, BoolValue b) => BoolValue.Of(!b.Value),
            (UnaryOp.Negate, _) => throw SinewException.Runtime($"cannot negate a {operand.TypeName}", unary.Operand.Span),
            _ => throw SinewException.Runtime($"'not' needs a bool, got a {operand.TypeName}", unary.Operand.Span),
        };
    }

    private Value EvaluateBinary(BinaryExpr binary, Environment env)
    {
        if (binary.Op is BinaryOp.And or BinaryOp.Or)
        {
            bool left = RequireBool(Evaluate(binary.Left, env), binary.Left.Span, binary.Op);
            if (binary.Op == BinaryOp.And ? !left : left)
            {
                return BoolValue.Of(left);
            }

            return BoolValue.Of(RequireBool(Evaluate(binary.Right, env), binary.Right.Span, binary.Op));
        }

        var a = Evaluate(binary.Left, env);
        var b = Evaluate(binary.Right, env);
        return Operators.Apply(binary, a, b);
    }

    public static bool RequireBool(Value value, TextSpan span, BinaryOp op)
    {
        if (value is BoolValue b)
        {
            return b.Value;
        }

        string word = op == BinaryOp.And ? "and" : "or";
        throw SinewException.Runtime($"'{word}' needs bool values, got a {value.TypeName}", span);
    }

    private Value EvaluateMember(MemberExpr member, Environment env) => GetMember(Evaluate(member.Target, env), member);

    public static Value GetMember(Value target, MemberExpr member)
    {
        if (target is TableValue table)
        {
            if (!table.Schema.Has(member.Name))
            {
                throw new Binder(table.Engine.Interpreter, new Environment(), table.Schema).UnknownColumn(member.Name, member.NameSpan);
            }

            return new ListValue([.. table.Data.Column(member.Name)]) { Column = member.Name, Table = table };
        }

        if (target is ModuleValue module)
        {
            return ModuleMembers.Get(module, member.Name, member.NameSpan);
        }

        if (target is RecordValue record)
        {
            if (record.TryGet(member.Name, out var value))
            {
                return value;
            }

            throw SinewException.Runtime(
                $"this record has no field '{member.Name}'",
                member.NameSpan,
                Suggestions.DidYouMean(member.Name, record.Fields.Select(f => f.Key)) ??
                "fields: " + string.Join(", ", record.Fields.Select(f => f.Key)));
        }

        if (target is UncertainValue uncertain)
        {
            return member.Name switch
            {
                "value" => uncertain.Center,
                "error" => uncertain.ErrorValue,
                _ => throw SinewException.Runtime($"a value with an error margin has no field '{member.Name}'", member.NameSpan, "fields: value, error"),
            };
        }

        throw SinewException.Runtime($"a {target.TypeName} has no field '{member.Name}'", member.NameSpan);
    }

    private Value EvaluateIndex(IndexExpr index, Environment env) => GetIndex(Evaluate(index.Target, env), Evaluate(index.Index, env), index);

    public static Value GetIndex(Value target, Value key, IndexExpr index)
    {
        switch (target, key)
        {
            case (TableValue table, NumberValue n):
            {
                var data = table.Data;
                int row = Position(n.Value, data.RowCount, index, "table", "rows");
                return new RecordValue([.. data.Schema.Names.Select((name, c) => new KeyValuePair<string, Value>(name, data.Column(c)[row]))])
                {
                    Origin = (table, row),
                };
            }

            case (TableValue table, TextValue name):
                return GetMember(table, new MemberExpr(index.Span, index.Target, name.Value, index.Index.Span));

            case (ListValue list, NumberValue n):
                return list.Items[Position(n.Value, list.Items.Length, index, "list", "items")];

            case (RecordValue record, TextValue name):
                if (record.TryGet(name.Value, out var value))
                {
                    return value;
                }

                throw SinewException.Runtime($"this record has no field '{name.Value}'", index.Index.Span,
                    Suggestions.DidYouMean(name.Value, record.Fields.Select(f => f.Key)));

            default:
                throw SinewException.Runtime($"cannot index a {target.TypeName} with a {key.TypeName}", index.Span);
        }
    }

    private static int Position(decimal n, int count, IndexExpr index, string what, string items)
    {
        if (n != decimal.Truncate(n))
        {
            throw SinewException.Runtime("a position must be a whole number", index.Index.Span);
        }

        if (n == 0)
        {
            throw SinewException.Runtime("positions start at 1", index.Index.Span, "use [1] for the first item and [-1] for the last");
        }

        decimal position = n > 0 ? n - 1 : count + n;
        if (position < 0 || position >= count)
        {
            throw SinewException.Runtime(
                $"position {ValueText.FormatNumber(n)} is outside this {what} of {count} {items}",
                index.Index.Span);
        }

        return (int)position;
    }

    private Value EvaluatePipe(PipeExpr pipe, Environment env)
    {
        var input = Evaluate(pipe.Input, env);
        var callee = LookupFunction(pipe.Function.Name, pipe.Function.Span, env);
        if (callee is not FunctionValue && Root.TryGet(pipe.Function.Name, out var builtin) && builtin is FunctionValue)
        {
            // An argument named top or sort does not hide the verb: after | a name is a function.
            callee = builtin;
        }

        if (callee is not FunctionValue function)
        {
            throw SinewException.Runtime(
                $"'{pipe.Function.Name}' is a {callee.TypeName}, not a function, so it cannot follow |",
                pipe.Function.Span);
        }

        if (function is VerbFunction { Fallback: { } scalar } && input is not TableValue)
        {
            function = scalar;
        }

        if (function is VerbFunction verb)
        {
            return InvokeVerb(verb, input, pipe.Input.Span, pipe.Arguments, env, pipe.Span, pipe.Function.Span);
        }

        if (function is SyntaxFunction syntax)
        {
            return syntax.Body(new SyntaxCall(this, env, syntax, input, pipe.Input.Span, pipe.Arguments, pipe.Span));
        }

        return Invoke(function, EvaluateArguments(function, new ArgumentValue(null, input, pipe.Input.Span), pipe.Arguments, env), pipe.Span);
    }

    private Value InvokeVerb(VerbFunction verb, Value input, TextSpan inputSpan, IReadOnlyList<Argument> arguments, Environment env, TextSpan span, TextSpan nameSpan)
    {
        ThrowIfCancelled();
        if (input is not TableValue table)
        {
            throw SinewException.Runtime(
                $"{verb.VerbName} needs a table on the left of |, but this is a {input.TypeName}",
                inputSpan,
                "read one with: read csv \"file.csv\"");
        }

        return verb.Body(new VerbCall(this, env, verb, table, arguments, span, nameSpan));
    }

    /// <summary>
    /// Evaluates call arguments. An argument for a <c>column</c> parameter is not evaluated: a bare name
    /// becomes a reference to that column, and is checked against the table passed first.
    /// </summary>
    private List<ArgumentValue> EvaluateArguments(FunctionValue function, ArgumentValue? first, IReadOnlyList<Argument> arguments, Environment env)
    {
        var result = new List<ArgumentValue>(arguments.Count + 1);
        if (first is { } given)
        {
            result.Add(given);
        }

        var user = function as UserFunction;
        int position = result.Count;
        foreach (var argument in arguments)
        {
            if (argument.Kind == ArgumentKind.Assign)
            {
                throw SinewException.Runtime(
                    $"'{argument.Name} = …' names a new column; only table verbs take that",
                    argument.Span,
                    $"to pass a named argument write {argument.Name}: value");
            }

            int index = argument.Name is null ? position++ : user?.ParameterNames.ToList().IndexOf(argument.Name) ?? -1;
            if (user is not null && index >= 0 && index < user.ParameterTypes.Count && user.ParameterTypes[index] is ColumnParameterType)
            {
                result.Add(new ArgumentValue(argument.Name, ColumnReference(argument.Value, env, result.FirstOrDefault().Value), argument.Span));
                continue;
            }

            result.Add(new ArgumentValue(argument.Name, Evaluate(argument.Value, env), argument.Span));
        }

        return result;
    }

    private Value ColumnReference(Expr expr, Environment env, Value? table)
    {
        string name = expr switch
        {
            NameExpr n when env.TryGet(n.Name, out var v) && v is ColumnRefValue c && !(table is TableValue t0 && t0.Schema.Has(n.Name)) => c.Column,
            NameExpr n => n.Name,
            VariableExpr v when env.TryGet(v.Name, out var value) && value is ColumnRefValue c => c.Column,
            _ => Evaluate(expr, env) switch
            {
                TextValue text => text.Value,
                ColumnRefValue c => c.Column,
                var other => throw SinewException.Runtime($"a column parameter takes a column name, not a {other.TypeName}", expr.Span,
                    "write the name bare, as in top_share(amount)"),
            },
        };

        if (table is TableValue t && !t.Schema.Has(name))
        {
            throw new Binder(this, env, t.Schema).UnknownColumn(name, expr.Span);
        }

        return new ColumnRefValue(name);
    }

    private Value EvaluateIf(IfExpr ifExpr, Environment env)
    {
        var condition = Evaluate(ifExpr.Condition, env);
        if (condition is not BoolValue b)
        {
            throw SinewException.Runtime($"'{ifExpr.Keyword}' needs a bool condition, got a {condition.TypeName}", ifExpr.Condition.Span);
        }

        if (b.Value)
        {
            return Evaluate(ifExpr.Then, env);
        }

        return ifExpr.Else is null ? NothingValue.Instance : Evaluate(ifExpr.Else, env);
    }

    // ----- Calls -----

    public Value Invoke(FunctionValue function, IReadOnlyList<ArgumentValue> arguments, TextSpan span)
    {
        if (function is VerbFunction verb)
        {
            throw SinewException.Runtime($"{verb.VerbName} is a table verb; use it after | in a pipeline", span, $"usage: t | {verb.Usage}");
        }

        if (function is SyntaxFunction syntaxFunction)
        {
            throw SinewException.Runtime($"{syntaxFunction.Name} must be called where it is written", span, $"usage: {syntaxFunction.Usage}");
        }

        if (++_depth > MaxCallDepth)
        {
            _depth = 0;
            throw SinewException.Runtime($"calls are nested more than {MaxCallDepth} deep", span, "is a function calling itself without stopping?");
        }

        try
        {
            return function switch
            {
                UserFunction user => InvokeUser(user, arguments, span),
                BuiltinFunction builtin => InvokeBuiltin(builtin, arguments, span),
                _ => throw new InvalidOperationException("unknown function kind"),
            };
        }
        finally
        {
            if (_depth > 0)
            {
                _depth--;
            }
        }
    }

    private Value InvokeUser(UserFunction function, IReadOnlyList<ArgumentValue> arguments, TextSpan span)
    {
        ThrowIfCancelled();
        var parameters = function.Declaration.Parameters;
        var names = parameters.Select(p => p.Name).ToList();
        var (bound, spans, _) = BindArguments(function.Name, names, arguments, hasRest: false);

        var scope = new Environment(function.Closure);
        for (int i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            Value value;
            TextSpan valueSpan;
            if (bound[i] is { } given)
            {
                value = given;
                valueSpan = spans[i];
            }
            else if (parameter.Default is not null)
            {
                value = Evaluate(parameter.Default, scope);
                valueSpan = parameter.Default.Span;
            }
            else
            {
                throw SinewException.Runtime(
                    $"{function.Name}() is missing its argument '{parameter.Name}'",
                    span,
                    $"{function.Name} takes ({string.Join(", ", names)})");
            }

            if (function.ParameterTypes[i] is { } type)
            {
                value = Coerce(value, type, valueSpan, $"parameter '{parameter.Name}'");
            }

            scope.Define(parameter.Name, value);
        }

        return Evaluate(function.Declaration.Body, scope);
    }

    private Value InvokeBuiltin(BuiltinFunction function, IReadOnlyList<ArgumentValue> arguments, TextSpan span)
    {
        bool hasRest = function.Parameters.Count > 0 && function.Parameters[^1].StartsWith("...", StringComparison.Ordinal);
        var names = function.Parameters.Select(p => p.TrimStart('.').TrimEnd('?')).ToList();
        if (hasRest)
        {
            names.RemoveAt(names.Count - 1);
        }

        var (bound, spans, rest) = BindArguments(function.Name, names, arguments, hasRest);
        for (int i = 0; i < names.Count; i++)
        {
            if (bound[i] is null && !function.Parameters[i].EndsWith('?'))
            {
                throw SinewException.Runtime(
                    $"{function.Name}() is missing its argument '{names[i]}'",
                    span,
                    $"{function.Name} takes ({string.Join(", ", function.Parameters)})");
            }
        }

        try
        {
            return function.Body(new CallContext(this, span, bound, spans, rest));
        }
        catch (OverflowException)
        {
            throw SinewException.Runtime("number overflow: the result is beyond about ±7.9 × 10^28", span);
        }
    }

    private static (Value?[] Bound, TextSpan[] Spans, ImmutableArray<Value> Extra) BindArguments(
        string functionName, IReadOnlyList<string> names, IReadOnlyList<ArgumentValue> arguments, bool hasRest)
    {
        var bound = new Value?[names.Count];
        var spans = new TextSpan[names.Count];
        var rest = ImmutableArray.CreateBuilder<Value>();
        int position = 0;
        bool seenNamed = false;

        foreach (var argument in arguments)
        {
            if (argument.Name is null)
            {
                if (seenNamed)
                {
                    throw SinewException.Runtime("positional arguments must come before named ones", argument.Span);
                }

                if (position < names.Count)
                {
                    bound[position] = argument.Value;
                    spans[position] = argument.Span;
                    position++;
                }
                else if (hasRest)
                {
                    rest.Add(argument.Value);
                }
                else
                {
                    throw SinewException.Runtime(
                        $"{functionName}() takes {names.Count} argument{(names.Count == 1 ? "" : "s")} but got more",
                        argument.Span,
                        $"{functionName} takes ({string.Join(", ", names)})");
                }

                continue;
            }

            seenNamed = true;
            int index = -1;
            for (int i = 0; i < names.Count; i++)
            {
                if (names[i] == argument.Name)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                throw SinewException.Runtime(
                    $"{functionName}() has no parameter '{argument.Name}'",
                    argument.Span,
                    Suggestions.DidYouMean(argument.Name, names) ?? $"{functionName} takes ({string.Join(", ", names)})");
            }

            if (bound[index] is not null)
            {
                throw SinewException.Runtime($"'{argument.Name}' is given twice", argument.Span);
            }

            bound[index] = argument.Value;
            spans[index] = argument.Span;
        }

        return (bound, spans, rest.ToImmutable());
    }

    private static NumberValue CoerceQuantity(NumberValue n, QuantityType quantity, TextSpan span, string what)
    {
        if (n.Unit is null)
        {
            throw SinewException.Runtime($"{what} is {quantity.Name} but this is a plain number", span, $"write the unit, as in 5 {quantity.Unit.Name}");
        }

        if (!n.Unit.SameDimension(quantity.Unit))
        {
            throw SinewException.Runtime(
                $"{what} is {quantity.Name} but this is an amount in {n.Unit.Name}",
                span,
                n.Unit.Currency is not null && quantity.Unit.Currency is not null
                    ? $"convert it with exchange rates: x | to {quantity.Unit.Name} using rates"
                    : null);
        }

        decimal value = n.Unit.ConvertTo(n.Value, quantity.Unit);
        var number = (NumberValue)Coerce(new NumberValue(value), quantity.Number, span, what);
        return number with { Unit = quantity.Unit };
    }

    /// <summary>Checks a value against a declared type and applies dec() rounding.</summary>
    public static Value Coerce(Value value, SinewType type, TextSpan span, string what)
    {
        switch (type)
        {
            case AnyType:
                return value;
            case OptionalType when value is MissingValue:
                return value;
            case OptionalType optional:
                return Coerce(value, optional.Inner, span, what);
            case ColumnParameterType when value is ColumnRefValue:
                return value;
            case QuantityType quantity when value is NumberValue n:
                return CoerceQuantity(n, quantity, span, what);
            case DecimalType or IntType or FloatType when value is NumberValue { Unit: { } unit }:
                throw SinewException.Runtime(
                    $"{what} is {type.Name} but this is an amount in {unit.Name}",
                    span,
                    $"declare it as {unit.Name}{(type is DecimalType { Places: not null } ? " " + type.Name : "")}, or divide by 1 {unit.Name} for a plain number");
            case IntType when value is NumberValue n && n.Value == decimal.Truncate(n.Value):
                return new NumberValue(decimal.Truncate(n.Value));
            case IntType when value is NumberValue:
                throw SinewException.Runtime($"{what} is int but this has a fraction", span, "round it first: round(x)");
            case PathType when value is TextValue:
                return value;
            case not OptionalType when value is MissingValue:
                throw SinewException.Runtime($"{what} is {type.Name}, so it cannot be missing", span, $"declare it as {type.Name}? to allow that");
            case DecimalType dec when value is NumberValue n:
                return new NumberValue(dec.Apply(n.Value));
            case DecimalType when value is FloatValue:
                throw SinewException.Runtime(
                    $"{what} is {type.Name} but this is a float",
                    span,
                    "convert explicitly with decimal(x)");
            case FloatType when value is NumberValue n:
                return new FloatValue((double)n.Value);
            case FloatType when value is FloatValue:
                return value;
            case SimpleType simple when simple.TypeName == value.TypeName:
                return value;
            default:
                throw SinewException.Runtime($"{what} is {type.Name} but this is a {value.TypeName}", span);
        }
    }
}
