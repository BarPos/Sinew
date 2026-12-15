using BarPos.Sinew.Runtime;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 5: named schemas, type Sale = { … } and read … as Sale.</summary>
public sealed class SchemaTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-schemas-").FullName;

    public SchemaTests() => File.WriteAllText(Path.Combine(_dir, "s.csv"), "amount,day\n1.5,2026-01-02\n2.25,2026-01-03\n");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SinewResult Run(string code)
        => SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null }).Run(code);

    [Fact]
    public void A_schema_statement_parses_over_several_lines()
    {
        var program = Parser.ParseProgram(new SourceText("type Sale = {\n  amount: dec(2),\n  day: date,\n}\n", "x.snw"));
        var schema = Assert.IsType<SchemaStatement>(Assert.Single(program.Statements));
        Assert.Equal("Sale", schema.Name);
        Assert.Equal(["amount", "day"], schema.Columns.Select(c => c.Name));
    }

    [Fact]
    public void Type_is_still_a_name_for_bindings()
    {
        var result = Run("type = 3\ntype + 1");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("4", result.Display);
    }

    [Fact]
    public void Read_as_a_schema_applies_its_types()
    {
        var result = Run("type Sale = { amount: dec(1), day: date }\nt = read csv \"s.csv\" as Sale\nsum(t.amount)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("3.8", result.Display); // 1.5 + 2.3, each rounded to one place on read
    }

    [Fact]
    public void Types_in_braces_win_over_the_schema()
    {
        var result = Run("type Sale = { amount: dec(1) }\nt = read csv \"s.csv\" as Sale as { amount: dec(2) }\nsum(t.amount)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("3.75", result.Display);
    }

    [Fact]
    public void In_show_a_final_as_is_the_representation_unless_parenthesized()
    {
        Assert.True(Run("type Sale = { amount: dec(2) }\nshow read csv \"s.csv\" as Sale as table").Success);
        Assert.True(Run("type Sale = { amount: dec(2) }\nshow (read csv \"s.csv\" as Sale)").Success);
        Assert.True(Run("show read csv \"s.csv\" as table").Success);
    }

    [Fact]
    public void Watch_still_takes_its_name_after_a_schema()
    {
        var program = Parser.ParseProgram(new SourceText("type Sale = { amount: dec(2) }\nwatch read csv \"s.csv\" as Sale as sales\n", "x.snw"));
        var watch = Assert.IsType<WatchStatement>(program.Statements[1]);
        Assert.Equal("sales", watch.Name);
        Assert.IsType<NameExpr>(Assert.IsType<ReadExpr>(watch.Source).Schema);
    }

    [Fact]
    public void A_name_that_is_not_a_schema_is_refused_before_running()
    {
        var error = SinewEngine.Check("x = 3\nt = read csv \"s.csv\" as x\n", "x.snw", _dir);
        Assert.NotNull(error);
        Assert.Equal("'x' is a number, not a schema", error!.Message);
    }

    [Fact]
    public void A_misspelt_type_in_a_schema_stops_at_the_schema()
    {
        var error = SinewEngine.Check("type Sale = { amount: decimel }\n", "x.snw", _dir);
        Assert.NotNull(error);
        Assert.Equal(1, error!.Line);
    }
}
