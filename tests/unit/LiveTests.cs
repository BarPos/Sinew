using BarPos.Sinew.Runtime;
using Sinew.Engine;
using Sinew.Engine.Tables;
using Sinew.Packages;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>watch, live bindings and the refresh rules that sinew watch relies on.</summary>
public sealed class LiveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-live-" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    private DateTime _fileTime = new(2026, 12, 13, 8, 0, 0, DateTimeKind.Utc);

    public LiveTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "logs"));
        Write("logs/a.csv", "level,message\nINFO,started\nERROR,disk full\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string name, string text)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        _fileTime = _fileTime.AddMinutes(1); // file systems with coarse times still see a change
        File.SetLastWriteTimeUtc(path, _fileTime);
    }

    private SinewLive Start(string code)
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Output = TextWriter.Null, Notes = TextWriter.Null });
        var live = engine.RunLive(code, "dashboard.snw");
        Assert.True(live.Result.Success, live.Result.Error?.Formatted);
        live.Now = () => _now;
        return live;
    }

    /// <summary>Checks twice, as the watch loop does: a change is read once the file looked the same twice.</summary>
    private SinewLiveUpdate? Settle(SinewLive live)
    {
        _now = _now.AddSeconds(2);
        Assert.Null(live.Poll());
        _now = _now.AddMilliseconds(250);
        return live.Poll();
    }

    private const string Dashboard = """
        watch "logs/*.csv" as logs
        started = len(logs)
        live errors = logs | where level == "ERROR"
        print("errors: {len(errors)}")
        print("rows when started: {started}")
        print("static line")
        """;

    [Fact]
    public void The_dashboard_redraws_when_a_file_changes()
    {
        var live = Start(Dashboard);
        Assert.Equal("errors: 1\nrows when started: 2\nstatic line\n", live.Output.ReplaceLineEndings("\n"));

        Write("logs/a.csv", "level,message\nINFO,started\nERROR,disk full\nERROR,timeout\n");
        var update = Settle(live);

        Assert.NotNull(update);
        Assert.Equal(["logs"], update.Changed);
        // = binds once; live recomputes; only the statements that use a changed name run again
        Assert.Equal("errors: 2\nrows when started: 2\nstatic line\n", live.Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_new_file_that_matches_the_glob_is_picked_up()
    {
        var live = Start(Dashboard);
        Write("logs/b.csv", "level,message\nERROR,crash\n");
        Assert.NotNull(Settle(live));
        Assert.StartsWith("errors: 2\n", live.Output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_changes_when_no_file_changed()
    {
        var live = Start(Dashboard);
        Assert.Null(Settle(live));
    }

    [Fact]
    public void Refreshes_happen_at_most_once_a_second()
    {
        var live = Start(Dashboard);
        Write("logs/a.csv", "level,message\nERROR,one\n");
        Assert.NotNull(Settle(live));

        Write("logs/a.csv", "level,message\nERROR,one\nERROR,two\n");
        _now = _now.AddMilliseconds(250);
        Assert.Null(live.Poll()); // seen once
        _now = _now.AddMilliseconds(250);
        Assert.Null(live.Poll()); // stable, but less than a second since the last refresh
        _now = _now.AddSeconds(1);
        Assert.NotNull(live.Poll());
        Assert.StartsWith("errors: 2\n", live.Output.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public void Statements_that_reach_a_live_value_through_a_function_run_again()
    {
        var live = Start("""
            watch "logs/a.csv" as logs
            live errors = logs | where level == "ERROR"
            fn summary() = "errors so far: {len(errors)}"
            print(summary())
            """);
        Write("logs/a.csv", "level,message\nERROR,a\nERROR,b\nERROR,c\n");
        Assert.NotNull(Settle(live));
        Assert.Equal("errors so far: 3\n", live.Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_broken_file_shows_an_error_and_keeps_the_old_rows()
    {
        var live = Start("""
            watch "logs/a.csv" as logs
            live errors = logs | where level == "ERROR"
            expect len(errors) < 3
            print("errors: {len(errors)}")
            """);
        Write("logs/a.csv", "level,message\nERROR,a\nERROR,b\nERROR,c\n");
        var update = Settle(live);
        Assert.NotNull(update);
        Assert.Equal(1, update.Errors);
        Assert.Contains(live.Blocks, b => b.Error is not null);
        Assert.Contains("errors: 3", live.Output, StringComparison.Ordinal);

        Write("logs/a.csv", "level,message\nERROR,a\n");
        Assert.NotNull(Settle(live));
        Assert.DoesNotContain(live.Blocks, b => b.Error is not null);
    }

    [Fact]
    public void A_report_saved_from_live_values_is_written_again()
    {
        var live = Start("""
            watch "logs/a.csv" as logs
            live errors = logs | where level == "ERROR"
            report "Errors" do
              text "There are {len(errors)} errors."
            end | save "out/errors.html"
            """);
        string html = Path.Combine(_dir, "out", "errors.html");
        Assert.Contains("There are 1 errors.", File.ReadAllText(html), StringComparison.Ordinal);
        Write("logs/a.csv", "level,message\nERROR,a\nERROR,b\n");
        var update = Settle(live);
        Assert.NotNull(update);
        Assert.Contains("There are 2 errors.", File.ReadAllText(html), StringComparison.Ordinal);
        Assert.Contains(update.Notes, n => n.Contains("saved out/errors.html", StringComparison.Ordinal));
    }

    [Fact]
    public void Under_sinew_run_watch_reads_once_and_live_binds_once()
    {
        var result = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null }).Run("""
            watch "logs/*.csv" as logs
            live errors = logs | where level == "ERROR"
            print(len(errors))
            """);
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("1\n", result.Output.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("watch \"nothing/*.csv\" as x", "no files match nothing/*.csv")]
    [InlineData("watch \"logs/*.csv\" as x every 5 parsecs", "'parsecs' is not a time unit for every")]
    [InlineData("watch \"logs/*.csv\" as x every 0.5 s", "every must be at least 1 s")]
    public void Watch_mistakes_are_explained(string code, string message)
    {
        var result = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null }).Run(code);
        Assert.False(result.Success);
        Assert.Equal(message, result.Error!.Message);
    }

    [Fact]
    public void Files_watched_together_need_the_same_columns()
    {
        Write("logs/b.csv", "when,what\n1,2\n");
        var result = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null }).Run("watch \"logs/*.csv\" as logs");
        Assert.False(result.Success);
        Assert.Contains("must have the same columns", result.Error!.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Describe_states_the_change_and_the_movers()
    {
        Write("sales.csv", "m,r,v\n1,N,10\n1,S,20\n2,N,15\n2,S,18\n");
        var result = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null }).Run("""
            t = read csv "sales.csv"
            describe(t.v, by: m)
            """);
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("V rose 10.0% to 33 in 2, from 30 in 1. By r, the largest rise was N (+5, +50.0%) and the largest fall was S (-2, -10.0%).", result.Value);
    }

    [Fact]
    public void The_interactive_session_refreshes_bindings_between_inputs()
    {
        var output = new StringWriter();
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Output = output, Notes = TextWriter.Null, AllowRebinding = true });
        var live = engine.StartInteractiveLive();
        Assert.True(engine.Run("watch \"logs/a.csv\" as logs").Success);
        Assert.True(engine.Run("live errors = logs | where level == \"ERROR\"").Success);
        Write("logs/a.csv", "level,message\nERROR,a\nERROR,b\n");
        Assert.NotNull(live.Poll());
        Assert.Equal(2m, engine.Run("len(errors)").Value);
    }
}

public sealed class SqlSourceTests
{
    private static readonly TextSpan Span = new(new SourceText("x", "test"), 0, 1);

    [Fact]
    public void Postgres_urls_become_npgsql_connection_strings()
    {
        var connection = SqlSource.Parse("postgres://app:p%40ss@db.local:5433/clinic?sslmode=require", ".", Span);
        Assert.Equal(SqlSource.Provider.PostgreSql, connection.Provider);
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connection.ConnectionString);
        Assert.Equal("db.local", builder.Host);
        Assert.Equal(5433, builder.Port);
        Assert.Equal("app", builder.Username);
        Assert.Equal("p@ss", builder.Password);
        Assert.Equal("clinic", builder.Database);
        Assert.Equal(Npgsql.SslMode.Require, builder.SslMode);
    }

    [Fact]
    public void Key_value_strings_with_host_are_postgres()
        => Assert.Equal(SqlSource.Provider.PostgreSql, SqlSource.Parse("Host=db;Database=clinic;Username=app", ".", Span).Provider);

    [Fact]
    public void A_missing_sqlite_file_is_an_error_not_a_new_database()
    {
        var ex = Assert.Throws<SinewException>(() => SqlSource.Parse("sqlite:nowhere/clinic.db", Path.GetTempPath(), Span));
        Assert.StartsWith("database file not found", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("postgres://app:secret@db/clinic", true)]
    [InlineData("Host=db;Password=secret", true)]
    [InlineData("postgres://app@db/clinic", false)]
    [InlineData("sqlite:data/clinic.db", false)]
    public void Passwords_in_scripts_are_noticed(string text, bool expected) => Assert.Equal(expected, SqlSource.HoldsPassword(text));

    [Fact]
    public void Databases_in_sinew_toml_are_read_and_passwords_refused()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sinew-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "sinew.toml"), """
                [project]
                name = "reports"

                [databases]
                clinic = "${CLINIC_URL}"
                local = "data/local.db"
                """);
            var workspace = Workspace.Find(dir)!;
            Assert.Equal("${CLINIC_URL}", workspace.Settings.Databases["clinic"]);
            Assert.Equal("sqlite:" + Path.Combine(dir, "data", "local.db"), workspace.Settings.Databases["local"]);

            File.WriteAllText(Path.Combine(dir, "sinew.toml"), """
                [project]
                name = "reports"

                [databases]
                clinic = "postgres://app:hunter2@db/clinic"
                """);
            var ex = Assert.Throws<FormatException>(() => Workspace.Find(dir));
            Assert.Contains("holds a password", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_named_database_fills_secrets_into_its_connection()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sinew-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "sinew.toml"), "[project]\nname = \"reports\"\n\n[databases]\nclinic = \"sqlite:${CLINIC_FILE}\"\n");
            var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = dir, Notes = TextWriter.Null, CheckTypes = true });
            var result = engine.Run("t = read sql clinic \"select 1\"");
            Assert.False(result.Success);
            Assert.Equal("secret CLINIC_FILE is not set", result.Error!.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public sealed class XlsxTests
{
    [Theory]
    [InlineData("yyyy-mm-dd", true)]
    [InlineData("d/m/yy h:mm", true)]
    [InlineData("#,##0.00\\ \"zl\"", false)]
    [InlineData("[Red]0.00", false)]
    [InlineData("General", false)]
    [InlineData("0.00\"d\"", false)]
    public void Date_formats_are_told_apart_from_number_formats(string code, bool expected)
        => Assert.Equal(expected, XlsxSource.IsDateFormat(code));

    [Theory]
    [InlineData("A1", 0, 0)]
    [InlineData("B3", 2, 1)]
    [InlineData("AA10", 9, 26)]
    public void Cell_references_parse(string reference, int row, int column)
    {
        Assert.True(XlsxSource.TryParseCell(reference, out int r, out int c));
        Assert.Equal((row, column), (r, c));
        Assert.Equal(reference[..^((row + 1).ToString(System.Globalization.CultureInfo.InvariantCulture).Length)], XlsxSource.ColumnName(c));
    }

    [Fact]
    public void A_backwards_range_is_refused()
        => Assert.Throws<SinewException>(() => XlsxSource.ParseRange("F40:B3", new TextSpan(new SourceText("x", "t"), 0, 1)));
}
