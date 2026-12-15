using BarPos.Sinew.Runtime;
using static Sinew.Tests.Unit.TestHelpers;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 1 and 2: bindings never hide built-in functions, and count by.</summary>
public sealed class ShadowingTests
{
    [Fact]
    public void A_binding_does_not_hide_a_builtin_function_when_called()
    {
        Assert.Equal("3", Eval("count = 10\ncount([1, 2, 3])"));
        Assert.Equal("6", Eval("sum = 0\n[1, 2, 3] | sum"));
    }

    [Fact]
    public void Inside_summarize_an_aggregate_name_is_always_the_aggregate()
    {
        string code = """
            mean = 1
            fn sum(x) = 0
            t = read csv stdin
            t | summarize s = sum(v), m = mean(v), n = count()
            """;
        var result = SinewEngine.Create(new SinewOptions { Stdin = new StringReader("v\n1\n2\n3\n"), Notes = TextWriter.Null }).Run(code);
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Contains("6", result.Display);
        Assert.Contains("2", result.Display);
    }

    [Fact]
    public void Check_warns_when_a_binding_takes_a_builtins_name()
    {
        var error = SinewEngine.Check("count = 3\ntop = 1\ntotal = 2\n", "x.snw", null, out var warnings);
        Assert.Null(error);
        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, w => Assert.Equal("warning", w.Kind));
        Assert.StartsWith("warning: 'count' is also a built-in function", warnings[0].Formatted);
        Assert.Equal(2, warnings[1].Line);
    }

    [Fact]
    public void Count_by_counts_rows_per_group()
    {
        var result = SinewEngine.Create(new SinewOptions { Stdin = new StringReader("k\na\nb\na\n"), Notes = TextWriter.Null })
            .Run("t = read csv stdin\nt | count by k | sort k | select k, n");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Matches(@"a\D+2", result.Display);
        Assert.Matches(@"b\D+1", result.Display);
    }

    [Fact]
    public void Count_by_checks_its_columns_before_running()
    {
        string dir = Directory.CreateTempSubdirectory("sinew-countby-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "t.csv"), "k,v\na,1\n");
            var error = SinewEngine.Check("t = read csv \"t.csv\"\nt | count by nope\n", "x.snw", dir, out _);
            Assert.NotNull(error);
            Assert.Contains("nope", error!.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
