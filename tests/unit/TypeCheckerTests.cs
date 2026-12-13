using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

public class TypeCheckerTests
{
    private const string Units = """
        unit kg
        unit g = kg / 1000
        unit zl = currency "PLN"
        unit eur = currency "EUR"

        """;

    private static string? Check(string code)
        => SinewEngine.Check(Units + code, "check.snw")?.Message;

    [Theory]
    [InlineData("show 1 kg + 250 g")]
    [InlineData("x = 12 zl / 1 kg\nshow 250 g * x + 1 zl")]
    [InlineData("w: g = 1.5 kg")]
    [InlineData("total = 10 zl + 5 eur\nshow total | to zl using {EUR: 4.28}")]
    [InlineData("fn f(x) = x + 1 kg\nshow f(2 kg)")]
    [InlineData("fn later() = sooner() + 1\nfn sooner() = 1\nshow later()")]
    [InlineData("t = read csv \"missing.csv\"\nshow t | derive y = whatever + 1 kg")]
    [InlineData("show [1 kg, 500 g] | sum")]
    [InlineData("show today() - 30")]
    public void Accepts_correct_programs(string code)
        => Assert.Null(Check(code));

    [Theory]
    [InlineData("show 1 kg + 2 zl", "cannot add kg and zl: they measure different things")]
    [InlineData("show 1 kg > 2", "cannot compare kg and number")]
    [InlineData("w: kg = 5 zl", "'w' is kg but this is an amount in zl")]
    [InlineData("n: dec(2) = 5 kg", "'n' is dec(2) but this is an amount in kg")]
    [InlineData("show [1 kg, 2 kg] | sum + 1 zl", "cannot add kg and zl: they measure different things")]
    [InlineData("show 5 lb", "unknown unit 'lb'")]
    [InlineData("show 1.5 | to kg_", "unknown unit 'kg_'")]
    [InlineData("show nope + 1", "unknown name 'nope'")]
    [InlineData("fn f() = 1 kg + 1 zl", "cannot add kg and zl: they measure different things")]
    [InlineData("show float(1) + 1", "cannot mix float and number in one operation")]
    public void Reports_certain_errors(string code, string? message)
    {
        if (message is null)
        {
            Assert.NotNull(Check(code)); // mixed currencies compared with złoty: the run refuses that too
            return;
        }

        Assert.Equal(message, Check(code));
    }
}

public class TestCommandTests
{
    [Fact]
    public void Golden_and_expect_tests()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sinew-testcmd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string ok = Path.Combine(folder, "ok.snw");
            File.WriteAllText(ok, "unit kg\nunit g = kg / 1000\nexpect 1 kg > 500 g\n");
            Assert.Null(Sinew.Cli.TestCommand.RunOne(ok, update: false));

            string failing = Path.Combine(folder, "failing.snw");
            File.WriteAllText(failing, "expect 1 > 2\n");
            Assert.Contains("expect failed", Sinew.Cli.TestCommand.RunOne(failing, update: false));

            string golden = Path.Combine(folder, "golden.snw");
            File.WriteAllText(golden, "show 1 + 1\n");
            Assert.Null(Sinew.Cli.TestCommand.RunOne(golden, update: true));
            Assert.Equal("2\n", File.ReadAllText(Path.ChangeExtension(golden, ".out")));
            File.WriteAllText(golden, "show 1 + 2\n");
            Assert.Contains("expected: 2", Sinew.Cli.TestCommand.RunOne(golden, update: false));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
