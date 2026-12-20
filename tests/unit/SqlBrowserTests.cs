using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 35: sinew sql lists the [databases], their tables and the cached queries.</summary>
public sealed class SqlBrowserTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-sql-").FullName;

    public SqlBrowserTests()
    {
        File.WriteAllText(Path.Combine(_dir, "sinew.toml"), """
            [project]
            name = "shop"

            [databases]
            shop = "data/shop.db"
            warehouse = "postgres://app:${WH_PASSWORD}@db.local/wh"
            duck = "duckdb:data/w.duckdb"
            """);
        Directory.CreateDirectory(Path.Combine(_dir, "data"));
        Engine().Run("x = read sql \"sqlite::memory:\" \"select 1 as x\""); // loads the SQLite library the way sinew does
        using var db = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(_dir, "data", "shop.db"));
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "create table sales (id integer, region text, amount real); create view big as select id from sales where amount > 10; insert into sales values (1, 'N', 5), (2, 'S', 20);";
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private SinewEngine Engine() => SinewEngine.Create(new SinewOptions
    {
        BaseDirectory = _dir,
        Notes = TextWriter.Null,
        UseKeychain = false,
        Secrets = new Dictionary<string, string>(),
    });

    [Fact]
    public void Lists_the_databases_with_their_kind_and_missing_secrets()
    {
        using var engine = Engine();
        var databases = engine.Databases();
        Assert.Equal(["shop", "warehouse", "duck"], databases.Select(d => d.Name));
        Assert.Equal("sqlite", databases[0].Kind);
        Assert.Null(databases[0].Error);
        Assert.Equal("unknown", databases[1].Kind);
        Assert.Equal(["WH_PASSWORD"], databases[1].MissingSecrets);
        Assert.Contains("${WH_PASSWORD}", databases[1].Connection, StringComparison.Ordinal);
        Assert.Equal("duckdb", databases[2].Kind);
    }

    [Fact]
    public void Lists_the_tables_and_views_of_a_sqlite_database()
    {
        using var engine = Engine();
        var tables = engine.DatabaseSchema("shop");
        Assert.Equal(["big", "sales"], tables.Select(t => t.Name));
        Assert.Equal("view", tables[0].Kind);
        Assert.Equal(["id", "region", "amount"], tables[1].Columns.Select(c => c.Name));
        Assert.Equal("TEXT", tables[1].Columns[1].Type);
        Assert.Null(tables[1].Schema);
    }

    [Fact]
    public void Explains_databases_whose_tables_cannot_be_listed()
    {
        using var engine = Engine();
        Assert.Contains("WH_PASSWORD", Assert.Throws<InvalidOperationException>(() => engine.DatabaseSchema("warehouse")).Message, StringComparison.Ordinal);
        Assert.Contains("duckdb plugin", Assert.Throws<InvalidOperationException>(() => engine.DatabaseSchema("duck")).Message, StringComparison.Ordinal);
        Assert.Contains("shop, warehouse, duck", Assert.Throws<InvalidOperationException>(() => engine.DatabaseSchema("nope")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_cache_lists_its_queries_and_clears()
    {
        using (var engine = Engine())
        {
            Assert.Null(engine.Run("rows = read sql shop \"select * from sales\" cache 1 h").Error);
        }

        var cached = Assert.Single(SinewEngine.CachedQueries(_dir));
        Assert.Equal("shop", cached.Database);
        Assert.Equal("select * from sales", cached.Query);
        Assert.Equal(2, cached.Rows);
        Assert.True(cached.Bytes > 0);

        var json = new StringWriter();
        Assert.Equal(0, Sinew.Cli.SqlCommands.Cache(_dir, json: true, json));
        using var document = System.Text.Json.JsonDocument.Parse(json.ToString());
        Assert.Equal("shop", document.RootElement.GetProperty("queries")[0].GetProperty("database").GetString());

        Assert.Equal(1, SinewEngine.ClearQueryCache(_dir));
        Assert.Empty(SinewEngine.CachedQueries(_dir));
        Assert.Empty(Directory.EnumerateFiles(SinewEngine.QueryCacheDirectory(_dir)));
    }

    [Fact]
    public void Sql_list_and_tables_write_json()
    {
        var list = new StringWriter();
        Assert.Equal(0, Sinew.Cli.SqlCommands.List(_dir, json: true, list));
        using (var document = System.Text.Json.JsonDocument.Parse(list.ToString()))
        {
            var databases = document.RootElement.GetProperty("databases");
            Assert.Equal(3, databases.GetArrayLength());
            Assert.Equal("sqlite", databases[0].GetProperty("kind").GetString());
        }

        var tables = new StringWriter();
        Assert.Equal(0, Sinew.Cli.SqlCommands.Tables(_dir, "shop", json: true, tables, TextWriter.Null));
        using (var document = System.Text.Json.JsonDocument.Parse(tables.ToString()))
        {
            Assert.Equal("sales", document.RootElement.GetProperty("tables")[1].GetProperty("name").GetString());
        }

        var errors = new StringWriter();
        Assert.Equal(1, Sinew.Cli.SqlCommands.Tables(_dir, "duck", json: true, new StringWriter(), errors));
        Assert.Contains("plugin", errors.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Runs only when SINEW_TEST_POSTGRES holds a connection, such as postgres://user:pw@localhost/test.</summary>
    [Fact]
    public void Lists_the_tables_of_a_postgresql_database()
    {
        if (System.Environment.GetEnvironmentVariable("SINEW_TEST_POSTGRES") is not { Length: > 0 })
        {
            return;
        }

        string table = "sinew_tables_" + Guid.NewGuid().ToString("N")[..8];
        File.AppendAllText(Path.Combine(_dir, "sinew.toml"), "\npg = \"${SINEW_TEST_POSTGRES}\"\n");
        using var engine = Engine();
        Assert.Equal("postgres", engine.Databases().Single(d => d.Name == "pg").Kind);
        Assert.Null(engine.Run($"t = read sql \"sqlite::memory:\" \"select 1 as id, 'a' as name\"\nt | write sql pg \"{table}\"").Error);
        var found = Assert.Single(engine.DatabaseSchema("pg"), t => t.Name == table);
        Assert.Equal("public", found.Schema);
        Assert.Equal(["id", "name"], found.Columns.Select(c => c.Name));
    }
}
