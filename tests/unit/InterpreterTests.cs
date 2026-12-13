using BarPos.Sinew.Runtime;
using static Sinew.Tests.Unit.TestHelpers;

namespace Sinew.Tests.Unit;

public class InterpreterTests
{
    [Fact]
    public void Gate_point_one_plus_point_two_equals_point_three()
    {
        Assert.Equal("true", Eval("0.1 + 0.2 == 0.3"));
    }

    [Theory]
    [InlineData("price: dec(2) = 10.005\nprice", "10.01")]
    [InlineData("fee: dec(2, round: up) = 3.141\nfee", "3.15")]
    [InlineData("units: dec(0, round: down) = 7.9\nunits", "7")]
    [InlineData("rate: dec(4, round: even) = 0.12345\nrate", "0.1234")]
    [InlineData("x: dec(2) = 10\nx", "10.00")]
    public void Dec_bindings_round_once_when_stored(string code, string expected)
    {
        Assert.Equal(expected, Eval(code));
    }

    [Fact]
    public void Rounding_happens_after_full_precision_arithmetic()
    {
        Assert.Equal("1.00", Eval("x: dec(2) = 1 / 3 * 3\nx"));
    }

    [Fact]
    public void Division_that_never_ends_gives_28_digits()
    {
        Assert.Equal("0.3333333333333333333333333333", Eval("1 / 3"));
    }

    [Fact]
    public void Float_is_opt_in_and_never_mixes_with_decimals()
    {
        Assert.Equal("0.30000000000000004", Eval("a: float = 0.1\nb: float = 0.2\na + b"));
        var error = Error("a: float = 0.1\na + 0.2");
        Assert.Contains("cannot mix float and number", error.Message);
    }

    [Fact]
    public void Overflow_is_an_error_not_a_wrap()
    {
        Assert.Contains("overflow", Error("79228162514264337593543950335 + 1").Message);
    }

    [Fact]
    public void Pipe_passes_the_left_value_as_the_first_argument()
    {
        Assert.Equal("77.00", Eval("fn net(x) = x * 0.77\n100 | net"));
        Assert.Equal("12", Eval("fn add(a, b) = a + b\n5 | add(7)"));
        Assert.Equal("2.35", Eval("2.345 | round 2"));
    }

    [Fact]
    public void Functions_close_over_their_scope_and_recurse()
    {
        Assert.Equal("120", Eval("fn fact(n) = if n <= 1 do 1 else n * fact(n - 1) end\nfact(5)"));
        Assert.Equal("15", Eval("base = 10\nfn plus(x) = x + base\nplus(5)"));
    }

    [Fact]
    public void Named_and_default_arguments()
    {
        Assert.Equal("\"a-b\"", Eval("fn j(x, y, sep = \"-\") = \"{x}{sep}{y}\"\nj(\"a\", \"b\")"));
        Assert.Equal("\"a+b\"", Eval("fn j(x, y, sep = \"-\") = \"{x}{sep}{y}\"\nj(\"a\", \"b\", sep: \"+\")"));
    }

    [Fact]
    public void Dollar_names_always_mean_the_variable()
    {
        Assert.Equal("true", Eval("threshold = 5\n7 > $threshold"));
    }

    [Fact]
    public void Lists_are_one_based_and_records_have_fields()
    {
        Assert.Equal("1", Eval("[1, 2, 3][1]"));
        Assert.Equal("3", Eval("[1, 2, 3][-1]"));
        Assert.Equal("\"Anna\"", Eval("{ name: \"Anna\", age: 31 }.name"));
        Assert.Contains("start at 1", Error("[1][0]").Message);
    }

    [Fact]
    public void Bindings_are_immutable_in_programs()
    {
        Assert.Contains("already bound", Error("x = 1\nx = 2").Message);
    }

    [Fact]
    public void Unknown_names_suggest_the_closest_one()
    {
        var error = Error("amount = 5\namout + 1");
        Assert.Equal("did you mean 'amount'?", error.Hint);
        Assert.Equal(2, error.Line);
        Assert.Equal(1, error.Column);
    }

    [Fact]
    public void Errors_point_at_the_failing_token()
    {
        var error = Error("x = 1 + \"a\"");
        Assert.Equal(7, error.Column);
        Assert.Contains("^", error.Formatted);
    }

    [Fact]
    public void Show_writes_a_preview()
    {
        var result = SinewEngine.Create().Run("show [1, \"a\"]\nprint(\"plain\", 2)");
        Assert.True(result.Success);
        Assert.Equal("[1, \"a\"]\nplain 2\n", result.Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Embedding_api_exchanges_values_with_dotnet()
    {
        var engine = SinewEngine.Create();
        engine.SetVariable("since", new DateOnly(2026, 1, 1));
        engine.SetVariable("limit", 10m);
        var result = engine.Run("$since > @2025-12-31 and $limit * 2 == 20");
        Assert.Equal(true, result.Value);
        Assert.Equal(0.3m, engine.Run("0.1 + 0.2").Value);
    }

    [Fact]
    public void Repl_sessions_may_rebind_names()
    {
        var engine = SinewEngine.Create(new SinewOptions { AllowRebinding = true });
        Assert.True(engine.Run("x = 1").Success);
        Assert.True(engine.Run("x = 2").Success);
        Assert.Equal(2m, engine.Run("x").Value);
    }
}
