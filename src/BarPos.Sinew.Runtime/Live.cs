using Sinew.Engine.Live;
using Sinew.Syntax;

namespace BarPos.Sinew.Runtime;

/// <summary>One top-level statement of a live program: what it printed the last time it ran, or its error.</summary>
public sealed class SinewLiveBlock
{
    private readonly LiveEntry _entry;

    internal SinewLiveBlock(LiveEntry entry)
    {
        _entry = entry;
    }

    /// <summary>What the statement printed when it last ran.</summary>
    public string Output => _entry.Output;

    /// <summary>The error from its last run, or null.</summary>
    public SinewError? Error => _entry.Error is { } error ? new SinewError(error) : null;

    /// <summary>The 1-based line the statement starts on.</summary>
    public int Line => _entry.Statement.Span.Source.GetPosition(_entry.Statement.Span.Start).Line;
}

/// <summary>What a refresh did: the watched sources that changed, how many statements ran again, and notes such as saved files.</summary>
public sealed record SinewLiveUpdate(IReadOnlyList<string> Changed, int Rerun, int Errors, IReadOnlyList<string> Notes);

/// <summary>
/// A program run with live bindings: after <see cref="SinewEngine.RunLive"/>, call <see cref="Poll"/> now and
/// then; when a watched file or query changed it re-reads it and re-runs what depends on it.
/// </summary>
public sealed class SinewLive
{
    private readonly LiveSession _session;

    internal SinewLive(LiveSession session, SinewResult result)
    {
        _session = session;
        Result = result;
    }

    /// <summary>The first run.</summary>
    public SinewResult Result { get; }

    /// <summary>The program's statements and what each printed, in order.</summary>
    public IReadOnlyList<SinewLiveBlock> Blocks => [.. _session.Entries.Select(e => new SinewLiveBlock(e))];

    /// <summary>Everything the statements printed, in order, with errors where they failed.</summary>
    public string Output => string.Concat(_session.Entries.Select(e => e.Error is { } error ? DiagnosticFormatter.Format(error) + "\n" : e.Output));

    /// <summary>True when the program watches files or queries.</summary>
    public bool HasSources => _session.HasSources;

    /// <summary>The names of the watched tables.</summary>
    public IReadOnlyList<string> Sources => [.. _session.Sources.Select(s => s.Name)];

    /// <summary>The shortest time between refreshes; one second by default.</summary>
    public TimeSpan Debounce
    {
        get => _session.Debounce;
        set => _session.Debounce = value;
    }

    /// <summary>The clock for the debounce and query intervals. Tests replace it.</summary>
    public Func<DateTime> Now
    {
        get => _session.Now;
        set => _session.Now = value;
    }

    /// <summary>Checks the watched sources; refreshes and returns what changed, or null when nothing did.</summary>
    public SinewLiveUpdate? Poll() => _session.Poll() is { } refresh
        ? new SinewLiveUpdate(refresh.Changed, refresh.Rerun, refresh.Errors, refresh.Notes)
        : null;

    /// <summary>Reads every watched source again now and re-runs what depends on them.</summary>
    public SinewLiveUpdate Refresh()
    {
        var refresh = _session.Refresh([.. _session.Sources.Select(s => s.Name)]);
        return new SinewLiveUpdate(refresh.Changed, refresh.Rerun, refresh.Errors, refresh.Notes);
    }
}
