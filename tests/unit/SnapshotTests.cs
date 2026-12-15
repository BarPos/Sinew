using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 13 and 14: sinew run --snapshot and --replay, and read sql … cache.</summary>
public sealed class SnapshotTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-snapshot-").FullName;

    public SnapshotTests() => File.WriteAllText(Path.Combine(_dir, "a.csv"), "id,amount\n1,10\n2,20\n");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private string Snap => Path.Combine(_dir, "snap");

    /// <summary>Adds the rows 10 and 20 to table a of t.db, creating both when needed.</summary>
    private void AddRows()
    {
        Value("read sql \"sqlite::memory:\" \"select 1 as x\""); // loads the SQLite library the way sinew does
        using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(_dir, "t.db"));
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "create table if not exists a (id integer, amount numeric); insert into a values (1, 10), (2, 20);";
        command.ExecuteNonQuery();
    }

    private (SinewResult Result, string Notes) Run(string code, string? snapshot = null, string? replay = null,
        IReadOnlyList<string>? arguments = null, TextReader? stdin = null, bool refresh = false, Func<DateTime>? clock = null)
    {
        var notes = new StringWriter();
        using var engine = SinewEngine.Create(new SinewOptions
        {
            BaseDirectory = _dir,
            Notes = notes,
            Snapshot = snapshot,
            Replay = replay,
            Arguments = arguments,
            Stdin = stdin,
            RefreshCache = refresh,
            Clock = clock,
        });
        return (engine.Run(code, "report.snw"), notes.ToString());
    }

    private string Value(string code, string? snapshot = null, string? replay = null, IReadOnlyList<string>? arguments = null,
        TextReader? stdin = null, bool refresh = false, Func<DateTime>? clock = null)
    {
        var (result, _) = Run(code, snapshot, replay, arguments, stdin, refresh, clock);
        Assert.True(result.Success, result.Error?.Formatted);
        return result.Display!;
    }

    [Fact]
    public void A_replay_reads_the_files_as_they_were()
    {
        const string code = "sum((read csv \"a.csv\").amount)";
        Assert.Equal("30", Value(code, snapshot: Snap));
        File.WriteAllText(Path.Combine(_dir, "a.csv"), "id,amount\n1,99\n");
        Assert.Equal("99", Value(code));
        Assert.Equal("30", Value(code, replay: Snap));
        File.Delete(Path.Combine(_dir, "a.csv"));
        Assert.Equal("30", Value(code, replay: Snap));
    }

    [Fact]
    public void A_replay_refuses_a_file_the_snapshot_did_not_read()
    {
        Value("1", snapshot: Snap);
        File.WriteAllText(Path.Combine(_dir, "b.csv"), "x\n1\n");
        var (result, _) = Run("read csv \"b.csv\"", replay: Snap);
        Assert.False(result.Success);
        Assert.Equal("the snapshot has no copy of b.csv", result.Error!.Message);
    }

    [Fact]
    public void A_replay_has_the_time_arguments_and_piped_input_of_the_snapshot()
    {
        const string code = "args do\n  n: int = 1\nend\nt = read csv stdin\n\"{n} {count(t)} {today()}\"";
        Assert.Equal("\"5 2 @2026-03-04\"", Value(code, snapshot: Snap, arguments: ["--n", "5"], stdin: new StringReader("x\n1\n2\n"),
            clock: () => new DateTime(2026, 3, 4, 10, 0, 0)));
        Assert.Equal("\"5 2 @2026-03-04\"", Value(code, replay: Snap));
        Assert.Equal("\"7 2 @2026-03-04\"", Value(code, replay: Snap, arguments: ["--n", "7"]));
    }

    [Fact]
    public void A_replay_sends_no_queries()
    {
        AddRows();
        const string code = "sum((read sql \"sqlite:t.db\" \"select amount from a\").amount)";
        Assert.Equal("30", Value(code, snapshot: Snap));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(Path.Combine(_dir, "t.db"));
        Assert.Equal("30", Value(code, replay: Snap));
        var (changed, _) = Run("read sql \"sqlite:t.db\" \"select id from a\"", replay: Snap);
        Assert.False(changed.Success);
        Assert.Equal("the snapshot has no rows for this query", changed.Error!.Message);
    }

    [Fact]
    public void A_folder_that_holds_a_snapshot_is_not_overwritten()
    {
        Value("1", snapshot: Snap);
        Assert.Throws<InvalidOperationException>(() => SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Snapshot = Snap }));
        Assert.Throws<FileNotFoundException>(() => SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Replay = Path.Combine(_dir, "none") }));
        Assert.Equal("report.snw", SinewEngine.SnapshotScript(Snap));
    }

    [Fact]
    public void Cached_rows_are_used_until_they_are_too_old()
    {
        AddRows();
        const string code = "sum((read sql \"sqlite:t.db\" \"select amount from a\" cache 1 h).amount)";
        Assert.Equal("30", Value(code));
        AddRows();
        var (cached, notes) = Run(code);
        Assert.Equal("30", cached.Display);
        Assert.Contains("rows from the cache", notes);
        Assert.Equal("60", Value(code, refresh: true));
        AddRows();
        Assert.Equal("60", Value(code));
        Assert.Equal("90", Value(code, clock: () => DateTime.Now.AddHours(2)));
        Assert.Equal(1, SinewEngine.ClearQueryCache(_dir));
    }

    [Fact]
    public void Cache_needs_a_duration()
    {
        var (result, _) = Run("read sql \"sqlite:t.db\" \"select 1\" cache 5");
        Assert.False(result.Success);
        Assert.StartsWith("cache needs how long", result.Error!.Message);
    }
}
