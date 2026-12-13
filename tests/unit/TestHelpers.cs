using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

internal static class TestHelpers
{
    /// <summary>Runs code and returns the REPL display of its last value, failing the test on error.</summary>
    public static string Eval(string code)
    {
        var result = SinewEngine.Create().Run(code);
        Assert.True(result.Success, result.Error?.Formatted);
        return result.Display ?? "";
    }

    public static SinewError Error(string code)
    {
        var result = SinewEngine.Create().Run(code);
        Assert.False(result.Success, "expected an error");
        return result.Error!;
    }
}
