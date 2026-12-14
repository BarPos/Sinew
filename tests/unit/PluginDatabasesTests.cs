using System.Collections.Immutable;
using System.Text.Json.Nodes;
using BarPos.Sinew.Sdk;
using Sinew.Engine;
using Sinew.Engine.Tables;
using Sinew.Packages;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>Databases that plugins add for read sql (plugin contract 2).</summary>
public sealed class PluginDatabasesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-plugdb-" + Guid.NewGuid().ToString("N"));

    public PluginDatabasesTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void The_host_describes_databases_and_answers_queries()
    {
        string requests = """
            {"id":1,"method":"describe"}
            {"id":2,"method":"query","connection":"fake://db/sales","query":"select","parameters":{"since":{"$date":"2026-01-01"}}}
            {"id":3,"method":"query","connection":"other://x","query":"select","parameters":{}}
            {"method":"exit"}
            """;
        var output = new StringWriter();
        Assert.Equal(0, PluginHost.Serve(new FakeDatabasePlugin(), new StringReader(requests), output));
        var replies = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToList();
        Assert.Equal(2, (int)replies[0]["result"]!["contract"]!);
        Assert.Equal("Fake", (string?)replies[0]["result"]!["databases"]![0]!["name"]);
        Assert.Equal("fake", (string?)replies[0]["result"]!["databases"]![0]!["schemes"]![0]);
        var table = Assert.IsType<SinewTable>(PluginProtocol.FromJson(replies[1]["result"]));
        Assert.Equal("fake://db/sales|select|2026-01-01", table.Rows[0][0]);
        Assert.Contains("no database for 'other:'", (string?)replies[2]["error"], StringComparison.Ordinal);
    }

    [Fact]
    public void Plugins_without_databases_still_need_only_contract_1()
    {
        var output = new StringWriter();
        PluginHost.Serve(new ReaderOnlyPlugin(), new StringReader("{\"id\":1,\"method\":\"describe\"}\n"), output);
        Assert.Equal(1, (int)JsonNode.Parse(output.ToString())!["result"]!["contract"]!);
    }

    [Fact]
    public void Read_sql_sends_plugin_schemes_to_the_plugin()
    {
        var interpreter = new Interpreter(TextWriter.Null);
        interpreter.Tables.BaseDirectory = _dir;
        string? seen = null;
        interpreter.SqlProviders["fake"] = new SqlProvider("Fake", (connection, query, parameters, span) =>
        {
            seen = $"{connection}|{query}|{parameters?.Fields.Single().Key}";
            return TableData.FromColumns(["n"], [[new NumberValue(1), new NumberValue(2)]], ImmutableArray.Create("Fake"), rowCount: 2);
        });
        interpreter.Execute(Parser.ParseProgram("t = read sql \"FAKE://db/sales\" \"select n from t\" with { since: 2026-01-01 }\nn = sum(t.n)"));
        Assert.Equal("FAKE://db/sales|select n from t|since", seen);
        Assert.True(interpreter.Globals.TryGet("n", out var n));
        Assert.Equal(3m, Assert.IsType<NumberValue>(n).Value);
    }

    [Theory]
    [InlineData("mysql://app@db/shop", "sinew add mysql")]
    [InlineData("sqlserver://db/sales", "sinew add sqlserver")]
    [InlineData("duckdb:data/lake.duckdb", "sinew add duckdb")]
    [InlineData("Server=db;Database=sales;Integrated Security=true", "sinew add sqlserver")]
    public void Connections_for_registry_plugins_say_which_plugin_to_add(string connection, string hint)
    {
        var span = new TextSpan(new SourceText("x", "test"), 0, 1);
        var ex = Assert.Throws<SinewException>(() => SqlSource.Parse(connection, _dir, span));
        Assert.Contains(hint, ex.Hint, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sqlserver://db/sales", "sqlserver")]
    [InlineData("duckdb:lake.duckdb", "duckdb")]
    [InlineData("Host=db;Database=x", null)]
    [InlineData("C:\\data\\x.db", null)]
    [InlineData("data/x.db", null)]
    public void Schemes_are_read_from_the_start_of_a_connection(string connection, string? scheme)
        => Assert.Equal(scheme, SqlSource.Scheme(connection));

    [Fact]
    public void DuckDB_files_in_sinew_toml_are_made_absolute()
    {
        File.WriteAllText(Path.Combine(_dir, "sinew.toml"), "[project]\nname = \"r\"\n\n[databases]\nlake = \"duckdb:data/lake.duckdb\"\nmem = \"duckdb::memory:\"\n");
        var workspace = Workspace.Find(_dir)!;
        Assert.Equal("duckdb:" + Path.Combine(_dir, "data", "lake.duckdb"), workspace.Settings.Databases["lake"]);
        Assert.Equal("duckdb::memory:", workspace.Settings.Databases["mem"]);
    }

    [Fact]
    public void Pack_writes_the_plugin_contract_from_sinew_toml()
    {
        File.WriteAllText(Path.Combine(_dir, "sinew.toml"), "[plugin]\nname = \"fake-db\"\nversion = \"0.1.0\"\nsdk = 2\n");
        Directory.CreateDirectory(Path.Combine(_dir, "bin", "linux-x64"));
        File.WriteAllText(Path.Combine(_dir, "bin", "linux-x64", "fake-db"), "#!/bin/sh\n");
        var packed = Packer.Pack(Workspace.Find(_dir)!);
        Assert.Contains("sdk     = 2", packed.Entry, StringComparison.Ordinal);
    }

    private sealed class FakeDatabasePlugin : ISinewPlugin
    {
        public string Name => "fake";

        public void Register(IPluginRegistry registry) => registry.AddDatabase(new FakeDatabase());
    }

    private sealed class FakeDatabase : IDatabase
    {
        public string Name => "Fake";

        public IReadOnlyList<string> Schemes => ["fake"];

        public SinewTable Query(string connection, string query, IReadOnlyDictionary<string, object?> parameters)
            => new([new SinewColumn("echo", "text")], [[$"{connection}|{query}|{(DateOnly)parameters["since"]!:yyyy-MM-dd}"]]);
    }

    private sealed class ReaderOnlyPlugin : ISinewPlugin
    {
        public string Name => "readers";

        public void Register(IPluginRegistry registry)
            => registry.AddFunction(new PluginFunction("one", [], _ => 1m));
    }
}
