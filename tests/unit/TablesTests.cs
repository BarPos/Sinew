using Apache.Arrow;
using BarPos.Sinew.Runtime;
using Sinew.Engine;
using Sinew.Engine.Tables;
using Sinew.Syntax;

namespace Sinew.Tests.Unit;

public sealed class TablesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sinew-tests-").FullName;

    public TablesTests()
    {
        File.WriteAllText(Path.Combine(_folder, "t.csv"), "a,b,c\n1,x,2026-01-05\n2,y,2026-02-10\n3,z,2026-02-11\n");
        File.WriteAllText(Path.Combine(_folder, "semi.csv"), "name;price\nTea;1,50\nCake;12,25\n");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Interpreter Run(string code)
    {
        var interpreter = new Interpreter(TextWriter.Null);
        interpreter.Tables.BaseDirectory = _folder;
        interpreter.Execute(Parser.ParseProgram(code));
        return interpreter;
    }

    private static TableValue Table(Interpreter interpreter, string name)
    {
        Assert.True(interpreter.Globals.TryGet(name, out var value));
        return Assert.IsType<TableValue>(value);
    }

    [Theory]
    [InlineData("12.5", false, true)]
    [InlineData("-3", false, true)]
    [InlineData("12,5", true, true)]
    [InlineData("12,5", false, false)]
    [InlineData("007", false, false)]
    [InlineData("0.5", false, true)]
    [InlineData("1e5", false, false)]
    [InlineData("12.", false, false)]
    public void Numbers_in_csv_cells(string text, bool decimalComma, bool isNumber)
    {
        Assert.Equal(isNumber, CsvSource.TryParseNumber(text, decimalComma, out _));
    }

    [Fact]
    public void Verbs_build_a_plan_that_runs_only_when_needed()
    {
        var interpreter = Run("t = read csv \"t.csv\" | where a > 1 | select b");
        var table = Table(interpreter, "t");
        Assert.Null(table.Plan.Result);
        Assert.Equal(["b"], table.Schema.Names);
        Assert.Equal(2, table.Data.RowCount);
        Assert.NotNull(table.Plan.Result);
    }

    [Fact]
    public void Filters_and_column_selection_move_into_the_reader()
    {
        var table = Table(Run("t = read csv \"t.csv\" | where a > 1 | select b"), "t");
        var optimized = Optimizer.Optimize(table.Plan);
        var compute = Assert.IsType<ComputeNode>(optimized);
        var scan = Assert.IsType<ScanNode>(compute.Inputs[0]);
        Assert.Equal(["b"], scan.Columns);
        Assert.Single(scan.Filters);
    }

    [Fact]
    public void Csv_types_are_inferred_and_separators_detected()
    {
        var interpreter = Run("t = read csv \"t.csv\"\ns = read csv \"semi.csv\"");
        var t = Table(interpreter, "t").Schema;
        Assert.Equal(["number", "text", "date"], t.Columns.Select(c => c.TypeLabel));
        var s = Table(interpreter, "s");
        Assert.Equal(13.75m, s.Data.Column("price").Cast<NumberValue>().Sum(n => n.Value));
    }

    [Fact]
    public void Tables_are_arrow_record_batches_with_exact_decimals()
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _folder });
        var result = engine.Run("read csv \"semi.csv\" | derive total: dec(2) = price * 3");
        Assert.True(result.Success, result.Error?.Formatted);
        var batch = Assert.IsType<RecordBatch>(result.AsTable());
        var total = Assert.IsType<Decimal128Array>(batch.Column("total"));
        Assert.Equal(4.50m, total.GetValue(0));
        Assert.Equal(36.75m, total.GetValue(1));
    }

    [Fact]
    public void Unknown_columns_fail_before_any_rows_are_converted()
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _folder });
        var result = engine.Run("t = read csv \"t.csv\" | where d > 1");
        Assert.False(result.Success);
        Assert.Equal("unknown column 'd'", result.Error!.Message);
        Assert.Contains("columns: a, b, c", result.Error.Hint);
    }

    [Fact]
    public void Verb_words_parse_into_named_arguments()
    {
        var program = Parser.ParseProgram("x | left join r on a == b expect one");
        var pipe = Assert.IsType<PipeExpr>(Assert.IsType<ExpressionStatement>(program.Statements[0]).Expr);
        Assert.Equal("join", pipe.Function.Name);
        Assert.Equal(["kind", null, "on", "expect"], pipe.Arguments.Select(a => a.Name));
    }

    [Fact]
    public void Assignments_and_sort_orders_parse_in_verbs()
    {
        var program = Parser.ParseProgram("x | window pct: dec(1) = v / sum(v), r = rank(v desc)");
        var pipe = Assert.IsType<PipeExpr>(Assert.IsType<ExpressionStatement>(program.Statements[0]).Expr);
        Assert.All(pipe.Arguments, a => Assert.Equal(ArgumentKind.Assign, a.Kind));
        Assert.Equal("dec(1)", pipe.Arguments[0].Type!.ToString());
        var rank = Assert.IsType<CallExpr>(pipe.Arguments[1].Value);
        Assert.True(Assert.IsType<OrderExpr>(rank.Arguments[0].Value).Descending);
    }

    [Fact]
    public void Group_by_month_gives_periods()
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _folder });
        var result = engine.Run("read csv \"t.csv\" | group by month(c) | summarize n = count() | sort month");
        Assert.True(result.Success, result.Error?.Formatted);
        var batch = result.AsTable()!;
        Assert.Equal(2, batch.Length);
        Assert.Equal("month", batch.Schema.GetFieldByName("month").Metadata["sinew.period"]);
    }
}
