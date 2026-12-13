using Sinew.Syntax;

namespace Sinew.Engine.Live;

/// <summary>One top-level statement of a live program, with what it printed the last time it ran.</summary>
public sealed class LiveEntry
{
    internal LiveEntry(Statement statement, HashSet<string> reads)
    {
        Statement = statement;
        Reads = reads;
    }

    public Statement Statement { get; }

    /// <summary>Every name the statement mentions (a superset: column names are included too).</summary>
    internal HashSet<string> Reads { get; }

    /// <summary>What the statement printed when it last ran.</summary>
    public string Output { get; internal set; } = "";

    /// <summary>The error of the last run, or null when it ran.</summary>
    public SinewException? Error { get; internal set; }
}

/// <summary>What one refresh did: the watched sources that changed and the statements that ran again.</summary>
public sealed record LiveRefresh(IReadOnlyList<string> Changed, int Rerun, int Errors, IReadOnlyList<string> Notes);

/// <summary>
/// Keeps a program's live parts up to date. <c>=</c> binds a value once; <c>live</c> binds a formula, so
/// when a watched source changes the session reads it again, recomputes the live bindings that use it
/// (directly, or through functions and other live bindings), and runs again the statements that show,
/// save or check them. Everything else keeps its value and its output. Refreshes happen at most once per
/// <see cref="Debounce"/>, and a file is read only once it stopped changing between two checks.
/// </summary>
public sealed class LiveSession
{
    private readonly Interpreter _interpreter;
    private readonly List<LiveEntry> _entries = [];
    private readonly Dictionary<string, WatchedSource> _sources = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private DateTime _lastRefresh = DateTime.MinValue;
    private bool _refreshing;

    public LiveSession(Interpreter interpreter)
    {
        _interpreter = interpreter;
        interpreter.Live = this;
    }

    /// <summary>The program's top-level statements in order, with their last output.</summary>
    public IReadOnlyList<LiveEntry> Entries => _entries;

    public IReadOnlyCollection<WatchedSource> Sources => _sources.Values;

    /// <summary>The time for debouncing and query intervals. Tests replace it.</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    /// <summary>The shortest time between two refreshes.</summary>
    public TimeSpan Debounce { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Also write each statement's output to the interpreter's output as it runs (the REPL). Off for
    /// <c>sinew watch</c>, which draws the outputs itself.
    /// </summary>
    public bool Echo { get; set; }

    /// <summary>
    /// Re-run only the watched sources and live bindings, not the statements that print (the REPL, where old
    /// output stays on the screen and the user asks for values again).
    /// </summary>
    public bool BindingsOnly { get; set; }

    /// <summary>
    /// Read a changed file only once it looked the same at two checks in a row, so a file that is still being
    /// written is not read half-way. The REPL, which checks only between inputs, turns this off.
    /// </summary>
    public bool RequireStable { get; set; } = true;

    /// <summary>True when the program watches something, so there is a reason to keep running.</summary>
    public bool HasSources => _sources.Count > 0;

    internal void Register(WatchedSource source)
    {
        source.ReadAt = Now();
        _sources[source.Name] = source;
    }

    /// <summary>Runs a top-level statement for the interpreter and keeps its output.</summary>
    internal Value RunTopLevel(Statement statement, Func<Value> run)
    {
        if (_refreshing)
        {
            return run();
        }

        var entry = new LiveEntry(statement, Names(statement));
        _entries.Add(entry);
        var output = _interpreter.Output;
        var captured = new StringWriter();
        _interpreter.Output = captured;
        try
        {
            return run();
        }
        finally
        {
            _interpreter.Output = output;
            entry.Output = captured.ToString();
            if (Echo)
            {
                output.Write(entry.Output);
            }
        }
    }

    /// <summary>
    /// Checks the watched sources and refreshes when one changed and the debounce time has passed.
    /// Returns what the refresh did, or null when nothing ran.
    /// </summary>
    public LiveRefresh? Poll()
    {
        var now = Now();
        foreach (var source in _sources.Values)
        {
            if (source.Pattern is not null)
            {
                string? current = source.CurrentSignature();
                bool stable = current == source.Seen;
                source.Seen = current;
                if (current != source.Signature && (stable || !RequireStable))
                {
                    _pending.Add(source.Name);
                }
            }

            if (source.Interval is { } interval && now - source.ReadAt >= interval)
            {
                _pending.Add(source.Name);
            }
        }

        if (_pending.Count == 0 || now - _lastRefresh < Debounce)
        {
            return null;
        }

        var changed = _pending.ToList();
        _pending.Clear();
        return Refresh(changed);
    }

    /// <summary>Reads the named sources again and re-runs what depends on them, now.</summary>
    public LiveRefresh Refresh(IReadOnlyCollection<string> sources)
    {
        _lastRefresh = Now();
        var dirty = new HashSet<string>(sources, StringComparer.Ordinal);
        var functions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var notes = new StringWriter();
        var savedNotes = _interpreter.Tables.Notes;
        _interpreter.Tables.Notes = notes;
        _refreshing = true;
        int rerun = 0, errors = 0;
        try
        {
            foreach (var entry in _entries)
            {
                switch (entry.Statement)
                {
                    case FunctionStatement function:
                        functions[function.Name] = entry.Reads;
                        continue;
                    case WatchStatement watch:
                        if (dirty.Contains(watch.Name) && Run(entry, ref errors))
                        {
                            rerun++;
                        }
                        else if (dirty.Contains(watch.Name))
                        {
                            dirty.Remove(watch.Name); // keep the old rows; dependents stay as they are
                        }

                        if (_sources.TryGetValue(watch.Name, out var source))
                        {
                            source.ReadAt = Now();
                            source.Signature = source.Seen = source.CurrentSignature();
                        }

                        continue;
                    case BindingStatement { Live: true } binding:
                        if (Uses(entry.Reads, dirty, functions))
                        {
                            rerun++;
                            if (Run(entry, ref errors))
                            {
                                dirty.Add(binding.Name);
                            }
                        }

                        continue;
                    case BindingStatement or UnitStatement or UseStatement or ArgsStatement:
                        continue; // = binds once
                }

                if (!BindingsOnly && Uses(entry.Reads, dirty, functions))
                {
                    rerun++;
                    Run(entry, ref errors);
                }
            }
        }
        finally
        {
            _refreshing = false;
            _interpreter.Tables.Notes = savedNotes;
        }

        var lines = notes.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith("note: ", StringComparison.Ordinal) || l.StartsWith("note: saved", StringComparison.Ordinal))
            .ToList();
        return new LiveRefresh([.. sources], rerun, errors, lines);
    }

    /// <summary>Runs one entry again; its output replaces the old one. Returns false when it failed.</summary>
    private bool Run(LiveEntry entry, ref int errors)
    {
        var output = _interpreter.Output;
        var captured = new StringWriter();
        _interpreter.Output = captured;
        try
        {
            _interpreter.Rerun(entry.Statement);
            entry.Error = null;
            return true;
        }
        catch (SinewException ex)
        {
            entry.Error = ex;
            errors++;
            return false;
        }
        finally
        {
            _interpreter.Output = output;
            entry.Output = captured.ToString();
            if (Echo && entry.Output.Length > 0)
            {
                output.Write(entry.Output);
            }
        }
    }

    /// <summary>True when <paramref name="reads"/> mentions a changed name, directly or through a function.</summary>
    private static bool Uses(HashSet<string> reads, HashSet<string> dirty, Dictionary<string, HashSet<string>> functions)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<HashSet<string>>();
        stack.Push(reads);
        while (stack.Count > 0)
        {
            foreach (string name in stack.Pop())
            {
                if (dirty.Contains(name))
                {
                    return true;
                }

                if (functions.TryGetValue(name, out var body) && seen.Add(name))
                {
                    stack.Push(body);
                }
            }
        }

        return false;
    }

    /// <summary>The names a statement mentions: variables, functions it calls or pipes into, and (as a harmless extra) columns.</summary>
    private static HashSet<string> Names(Statement statement)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var expr in AstWalker.AllExpressions([statement]))
        {
            switch (expr)
            {
                case NameExpr name:
                    names.Add(name.Name);
                    break;
                case VariableExpr variable:
                    names.Add(variable.Name);
                    break;
                case PipeExpr pipe:
                    names.Add(pipe.Function.Name);
                    break;
            }
        }

        if (statement is BindingStatement binding)
        {
            names.Remove(binding.Name); // its own name is what it writes, not what it reads
        }

        return names;
    }
}
