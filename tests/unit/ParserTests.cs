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
    public void Planned_keywords_name_their_milestone()
    {
        var ex = Assert.Throws<SinewException>(() => Parser.ParseProgram("live x = 1"));
        Assert.Contains("milestone 6", ex.Hint);
    }

    [Fact]
    public void Statements_on_one_line_are_rejected()
    {
        Assert.Throws<SinewException>(() => Parser.ParseProgram("a = 1 b = 2"));
    }
}
