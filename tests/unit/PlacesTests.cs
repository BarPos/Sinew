using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

/// <summary>project_dir(), solution_dir() and SinewEngine.BaseDirectory, for scripts and editors that run them from elsewhere.</summary>
public sealed class PlacesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-places-").FullName;

    public PlacesTests()
    {
        File.WriteAllText(Path.Combine(_dir, "sinew.toml"), "[solution]\nname = \"sales\"\nmembers = [\"reports\"]\n");
        Directory.CreateDirectory(Path.Combine(_dir, "reports", "src", "monthly"));
        File.WriteAllText(Path.Combine(_dir, "reports", "sinew.toml"), "[project]\nname = \"reports\"\n");
        Directory.CreateDirectory(Path.Combine(_dir, "reports", "data"));
        File.WriteAllText(Path.Combine(_dir, "reports", "data", "sales.csv"), "region,amount\nNorth,10\nSouth,20\n");
        File.WriteAllText(Path.Combine(_dir, "reports", "src", "monthly", "local.csv"), "x\n1\n2\n3\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private readonly StringWriter _output = new();

    private SinewEngine Create(string baseDirectory)
        => SinewEngine.Create(new SinewOptions { BaseDirectory = baseDirectory, Output = _output, Notes = TextWriter.Null });

    private string Printed()
    {
        string text = _output.ToString().Trim();
        _output.GetStringBuilder().Clear();
        return text;
    }

    [Fact]
    public void Project_and_solution_folders_are_found_from_inside_the_project()
    {
        var engine = Create(Path.Combine(_dir, "reports", "src", "monthly"));

        Assert.Equal(Path.Combine(_dir, "reports"), engine.ProjectDirectory);
        Assert.Equal(_dir, engine.SolutionDirectory);
        var result = engine.Run("""
            sales = read csv "{project_dir()}/data/sales.csv"
            print(len(sales))
            print(project_dir())
            print(solution_dir())
            """);
        Assert.Null(result.Error);
        Assert.Equal(["2", Path.Combine(_dir, "reports"), _dir], Printed().Split('\n').Select(l => l.TrimEnd('\r')));
    }

    [Fact]
    public void Outside_a_project_the_functions_say_what_is_missing()
    {
        string lone = Directory.CreateTempSubdirectory("sinew-lone-").FullName;
        try
        {
            var engine = Create(lone);
            Assert.Null(engine.ProjectDirectory);
            var result = engine.Run("x = project_dir()");
            Assert.NotNull(result.Error);
            Assert.Contains("needs a project", result.Error.Message);
            Assert.Contains("needs a solution", engine.Run("y = solution_dir()").Error!.Message);
        }
        finally
        {
            Directory.Delete(lone, recursive: true);
        }
    }

    [Fact]
    public void Changing_the_base_directory_moves_relative_paths_and_keeps_bindings()
    {
        var engine = Create(Path.Combine(_dir, "reports"));
        Assert.Null(engine.Run("""sales = read csv "data/sales.csv" """).Error);

        engine.BaseDirectory = Path.Combine(_dir, "reports", "src", "monthly");

        Assert.Equal(Path.Combine(_dir, "reports", "src", "monthly"), engine.BaseDirectory);
        var result = engine.Run("""
            local = read csv "local.csv"
            print(len(sales), len(local))
            """);
        Assert.Null(result.Error);
        Assert.Equal("2 3", Printed());
        Assert.Equal(Path.Combine(_dir, "reports"), engine.ProjectDirectory);
    }
}
