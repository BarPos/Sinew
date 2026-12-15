using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 12: write sql, append and upsert.</summary>
public sealed class SqlWriteTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-sqlwrite-").FullName;

    public SqlWriteTests()
    {
        File.WriteAllText(Path.Combine(_dir, "a.csv"), "id,name,amount,day,ok\n1,Ada,10.5,2026-01-02,true\n2,Ben,20,2026-01-03,false\n");
        File.WriteAllText(Path.Combine(_dir, "b.csv"), "id,name,amount,day,ok\n2,Ben,25,2026-01-03,true\n3,Cy,30,2026-01-04,false\n");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private (SinewResult Result, string Notes) Run(string code, string? connection = null)
    {
        var notes = new StringWriter();
        var result = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = notes, Output = TextWriter.Null })
            .Run(code.Replace("DB", connection ?? "\"sqlite:out/t.db\"", StringComparison.Ordinal));
        return (result, notes.ToString());
    }

    private string Value(string code, string? connection = null)
    {
        var (result, _) = Run(code, connection);
        Assert.True(result.Success, result.Error?.Formatted);
        return result.Display!;
    }

    [Fact]
    public void Append_creates_the_file_and_the_table()
    {
        var (result, notes) = Run("read csv \"a.csv\" | write sql DB \"sales\"");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Contains("wrote 2 rows to sales in t.db, a new table", notes);
        Assert.True(File.Exists(Path.Combine(_dir, "out", "t.db")));
        Assert.Equal("[1, 2]", Value("(read sql DB \"select id from sales order by id\").id | map x => x"));
    }

    [Fact]
    public void Values_come_back_with_their_types()
    {
        Value("read csv \"a.csv\" | write sql DB \"sales\"");
        Assert.Equal("[10.5, 20.0]", Value("(read sql DB \"select amount from sales order by id\").amount | map x => x"));
        Assert.Equal("[@2026-01-02, @2026-01-03]", Value("(read sql DB \"select day from sales order by id\").day | map x => x"));
        Assert.Equal("[true, false]", Value("(read sql DB \"select ok from sales order by id\").ok | map x => x"));
    }

    [Fact]
    public void Append_adds_rows_to_an_existing_table()
    {
        Value("read csv \"a.csv\" | write sql DB \"sales\"");
        Value("read csv \"b.csv\" | write sql DB \"sales\" append");
        Assert.Equal("4", Value("count(read sql DB \"select * from sales\")"));
    }

    [Fact]
    public void Upsert_updates_rows_with_the_same_key_and_adds_the_rest()
    {
        Value("read csv \"a.csv\" | write sql DB \"sales\" upsert by id");
        var (result, notes) = Run("read csv \"b.csv\" | write sql DB \"sales\" upsert by id");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Contains("wrote 1 new row and 1 updated to sales", notes);
        Assert.Equal("[10.5, 25.0, 30.0]", Value("(read sql DB \"select amount from sales order by id\").amount | map x => x"));
    }

    [Fact]
    public void A_column_the_table_lacks_stops_the_write()
    {
        Value("read csv \"a.csv\" | select id | write sql DB \"sales\"");
        var (result, _) = Run("read csv \"a.csv\" | write sql DB \"sales\"");
        Assert.False(result.Success);
        Assert.Equal("the table sales has no column 'name'", result.Error!.Message);
    }

    [Fact]
    public void A_failed_write_leaves_nothing_behind()
    {
        Value("read csv \"a.csv\" | write sql DB \"sales\" upsert by id");
        var (result, _) = Run("read csv \"b.csv\" | union read csv \"b.csv\" | write sql DB \"other\" upsert by id");
        Assert.False(result.Success);
        Assert.StartsWith("the database refused the write", result.Error!.Message);
        Assert.Equal("1", Value("count(read sql DB \"select name from sqlite_master where name = 'other'\") + 1"));
    }

    [Fact]
    public void A_table_name_is_never_spliced_into_sql()
    {
        var (result, _) = Run("read csv \"a.csv\" | write sql DB \"sales; drop table x\"");
        Assert.False(result.Success);
        Assert.Equal("'sales; drop table x' is not a table name", result.Error!.Message);
    }

    [Fact]
    public void Upsert_keys_must_be_columns_and_have_values()
    {
        Assert.Contains("nope", SinewEngine.Check("t = read csv \"a.csv\"\nt | write sql \"sqlite:x.db\" \"s\" upsert by nope", "x.snw", _dir)!.Message);
        File.WriteAllText(Path.Combine(_dir, "gap.csv"), "id,name\n1,Ada\n,Ben\n");
        var (result, _) = Run("read csv \"gap.csv\" | write sql DB \"s\" upsert by id");
        Assert.False(result.Success);
        Assert.Equal("row 2 has no value in the key column 'id'", result.Error!.Message);
    }

    [Fact]
    public void Write_sql_needs_a_database_and_a_table()
    {
        var (result, _) = Run("read csv \"a.csv\" | write sql DB");
        Assert.False(result.Success);
        Assert.Contains("the name of the table", result.Error!.Message);
    }

    /// <summary>Runs only when SINEW_TEST_POSTGRES holds a connection, such as postgres://user:pw@localhost/test.</summary>
    [Fact]
    public void Upsert_works_on_postgresql()
    {
        if (System.Environment.GetEnvironmentVariable("SINEW_TEST_POSTGRES") is not { Length: > 0 } url)
        {
            return;
        }

        string table = "sinew_write_" + Guid.NewGuid().ToString("N")[..8];
        string db = "secret(\"SINEW_TEST_POSTGRES\")";
        Value($"read csv \"a.csv\" | write sql DB \"{table}\" upsert by id", db);
        Value($"read csv \"b.csv\" | write sql DB \"{table}\" upsert by id", db);
        Assert.Equal("[10.5, 25.0, 30.0]", Value($"(read sql DB \"select amount from {table} order by id\").amount | map x => x", db));
        Assert.Equal("[true, true, false]", Value($"(read sql DB \"select ok from {table} order by id\").ok | map x => x", db));
        Value($"read sql DB \"select 1 as x\"", db);
        _ = url;
    }
}
