using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

/// <summary>SinewEngine.Bindings and GetTable, for an IDE's environment pane and data grid.</summary>
public sealed class BindingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-bindings-").FullName;

    public BindingsTests() => File.WriteAllText(Path.Combine(_dir, "sales.csv"), "region,amount\nNorth,10\nSouth,20\nNorth,5\n");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Lists_top_level_bindings_with_types_units_and_previews()
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null });
        var result = engine.Run(
            """
            unit kg
            price = 12.50 kg
            name = "Ada"
            fn net(x) = x * 0.77
            sales = read csv "sales.csv"
            """);
        Assert.Null(result.Error);

        var bindings = engine.Bindings;

        Assert.Equal(["name", "net", "price", "sales"], bindings.Select(b => b.Name));
        var price = bindings.Single(b => b.Name == "price");
        Assert.Equal("number", price.Type);
        Assert.Equal("kg", price.Unit);
        Assert.Contains("12.5", price.Preview, StringComparison.Ordinal);
        Assert.Equal("\"Ada\"", bindings.Single(b => b.Name == "name").Preview);
        Assert.Equal("function", bindings.Single(b => b.Name == "net").Type);

        var sales = bindings.Single(b => b.Name == "sales");
        Assert.Equal("table", sales.Type);
        Assert.Equal(["region", "amount"], sales.Columns!.Select(c => c.Name));
        Assert.Contains("region, amount", sales.Preview, StringComparison.Ordinal);
    }

    [Fact]
    public void Gets_a_tables_rows_and_then_knows_its_size()
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null });
        engine.Run("sales = read csv \"sales.csv\"\nn = 3");

        var batch = engine.GetTable("sales");

        Assert.NotNull(batch);
        Assert.Equal(3, batch.Length);
        Assert.Equal(3, engine.Bindings.Single(b => b.Name == "sales").Rows);
        Assert.Null(engine.GetTable("n"));
        Assert.Null(engine.GetTable("missing"));
    }

    [Fact]
    public void Long_values_are_cut_to_one_line()
    {
        var engine = SinewEngine.Create(new SinewOptions { Notes = TextWriter.Null });
        engine.Run($"long = \"{new string('x', 200)}\"");

        string preview = engine.Bindings.Single().Preview;

        Assert.Equal(80, preview.Length);
        Assert.EndsWith("…", preview, StringComparison.Ordinal);
    }
}
