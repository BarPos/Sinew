using Sinew.Syntax;

namespace Sinew.Tests.Unit;

public class ParserTests
{
    private static Expr ParseExpr(string text)
    {
        var program = Parser.ParseProgram(text);
        return Assert.IsType<ExpressionStatement>(Assert.Single(program.Statements)).Expr;
    }

    [Fact]
    public void Multiplication_binds_tighter_than_addition()
    {
        var expr = Assert.IsType<BinaryExpr>(ParseExpr("1 + 2 * 3"));
        Assert.Equal(BinaryOp.Add, expr.Op);
        Assert.Equal(BinaryOp.Multiply, Assert.IsType<BinaryExpr>(expr.Right).Op);
    }

    [Fact]
    public void Pipe_has_the_lowest_precedence()
    {
        var pipe = Assert.IsType<PipeExpr>(ParseExpr("a + 1 | f(2)"));
        Assert.IsType<BinaryExpr>(pipe.Input);
        Assert.Equal("f", pipe.Function.Name);
        Assert.Single(pipe.Arguments);
    }

    [Fact]
    public void Pipe_accepts_loose_arguments()
    {
        var pipe = Assert.IsType<PipeExpr>(ParseExpr("x | round 2, mode: \"up\""));
        Assert.Equal(2, pipe.Arguments.Count);
        Assert.Equal("mode", pipe.Arguments[1].Name);
    }

    [Fact]
    public void Not_binds_looser_than_comparison()
    {
        var expr = Assert.IsType<UnaryExpr>(ParseExpr("not a == b"));
        Assert.IsType<BinaryExpr>(expr.Operand);
    }

    [Fact]
    public void Bindings_can_carry_a_type()
    {
        var binding = Assert.IsType<BindingStatement>(Assert.Single(Parser.ParseProgram("price: dec(2, round: up) = 1").Statements));
        Assert.Equal("dec", binding.Type!.Name);
        Assert.Equal(2, binding.Type.Arguments.Count);
    }

    [Fact]
    public void Functions_have_expression_or_block_bodies()
    {
        var program = Parser.ParseProgram("fn a(x) = x\nfn b(x, y = 1) do\n  z = x + y\n  z\nend\n");
        Assert.IsType<NameExpr>(Assert.IsType<FunctionStatement>(program.Statements[0]).Body);
        var b = Assert.IsType<FunctionStatement>(program.Statements[1]);
        Assert.Equal(2, Assert.IsType<BlockExpr>(b.Body).Statements.Count);
        Assert.NotNull(b.Parameters[1].Default);
    }

    [Fact]
    public void Chained_comparisons_are_rejected()
    {
        var ex = Assert.Throws<SinewException>(() => Parser.ParseProgram("1 < 2 < 3"));
        Assert.Contains("chained", ex.Message);
    }

    [Fact]
    public void Unclosed_block_is_reported_as_incomplete_input()
    {
        var ex = Assert.Throws<SinewException>(() => Parser.ParseProgram("fn f(x) do\n  x\n"));
        Assert.True(ex.IsIncompleteInput);
    }

    [Fact]
    public void Live_watch_and_report_parse()
    {
        var program = Parser.ParseProgram("""
            watch "logs/*.csv" as logs
            watch sql db "select * from visits" as visits every 5 min
            live errors = logs | where level == "ERROR"
            r = report "Errors" do
              text "Errors by hour"
              section "Detail" do
                show errors
              end
            end
            """);
        Assert.IsType<WatchStatement>(program.Statements[0]);
        var query = Assert.IsType<WatchStatement>(program.Statements[1]);
        Assert.IsType<ReadExpr>(query.Source);
        Assert.NotNull(query.Every);
        Assert.True(Assert.IsType<BindingStatement>(program.Statements[2]).Live);
        Assert.IsType<ReportExpr>(Assert.IsType<BindingStatement>(program.Statements[3]).Value);
    }

    [Fact]
    public void Read_xlsx_and_sql_take_their_clauses()
    {
        var program = Parser.ParseProgram("""
            a = read xlsx "book.xlsx" sheet "March" range "B3:F40"
            b = read sql db "select 1" with { since: 2026-11-01 }
            c = read csv "a.csv" as { amount: dec(2) }
            """);
        var xlsx = Assert.IsType<ReadExpr>(Assert.IsType<BindingStatement>(program.Statements[0]).Value);
        Assert.NotNull(xlsx.Sheet);
        Assert.NotNull(xlsx.Range);
        var sql = Assert.IsType<ReadExpr>(Assert.IsType<BindingStatement>(program.Statements[1]).Value);
        Assert.NotNull(sql.Query);
        Assert.NotNull(sql.Options);
        Assert.Single(Assert.IsType<ReadExpr>(Assert.IsType<BindingStatement>(program.Statements[2]).Value).Types);
    }

    [Fact]
    public void Statements_on_one_line_are_rejected()
    {
        Assert.Throws<SinewException>(() => Parser.ParseProgram("a = 1 b = 2"));
    }
}
