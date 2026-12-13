using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

public class ArgumentsTests
{
    private const string Script = """
        args do
          file: path
          top: int = 10
          rate: dec(2) = 1
          verbose: bool = false
          note: text?
        end
        print(file, top, rate, verbose, note)
        """;

    private static SinewResult Run(params string[] arguments)
        => SinewEngine.Create(new SinewOptions { Arguments = arguments }).Run(Script, "script.snw");

    [Fact]
    public void Positional_named_and_equals_forms()
    {
        var result = Run("data.csv", "--top=3", "--rate", "1.005", "--verbose");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("data.csv 3 1.01 true missing\n", result.Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Defaults_and_optional_arguments()
    {
        var result = Run("--file", "x.csv", "--note", "hello");
        Assert.Equal("x.csv 10 1.00 false hello\n", result.Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Flags_are_never_filled_by_position()
    {
        var result = Run("x.csv", "5", "2", "true");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("x.csv 5 2.00 false true\n", result.Output.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(new[] { "x.csv", "--top", "2.5" }, "argument --top: '2.5' is not a whole number")]
    [InlineData(new[] { "x.csv", "--top" }, "--top needs a value")]
    [InlineData(new[] { "x.csv", "--top", "1", "--top", "2" }, "--top is given twice")]
    [InlineData(new string[0], "missing argument --file")]
    public void Bad_arguments_stop_the_run_with_a_message_naming_them(string[] arguments, string message)
    {
        var result = Run(arguments);
        Assert.False(result.Success);
        Assert.Equal(message, result.Error!.Message);
        Assert.Equal("", result.Output);
    }

    [Fact]
    public void Help_is_generated_and_nothing_runs()
    {
        var result = Run("--help");
        Assert.True(result.ShowedHelp);
        Assert.StartsWith("Usage: sinew run script.snw -- <file> [--top <int>]", result.Output);
        Assert.DoesNotContain("missing", result.Output);
    }

    [Fact]
    public void The_args_block_must_come_first()
    {
        var result = SinewEngine.Create().Run("x = 1\nargs do\n  a: int = 1\nend");
        Assert.Equal("the args block must come first", result.Error!.Message);
    }
}
