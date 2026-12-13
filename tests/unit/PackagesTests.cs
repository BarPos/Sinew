using Sinew.Packages;

namespace Sinew.Tests.Unit;

public sealed class PackagesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-tests-" + Guid.NewGuid().ToString("N"));

    public PackagesTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(ScaffoldKind.Solution, "solution")]
    [InlineData(ScaffoldKind.Project, "project")]
    [InlineData(ScaffoldKind.Package, "package")]
    [InlineData(ScaffoldKind.Plugin, "plugin")]
    public void New_creates_a_sinew_toml_of_the_right_kind(ScaffoldKind kind, string table)
    {
        Scaffolder.Create(kind, "demo", _dir);
        var file = ProjectFile.Load(Path.Combine(_dir, "demo", "sinew.toml"));
        Assert.Equal(table, file.Kind);
        Assert.True(File.Exists(Path.Combine(_dir, "demo", ".env.example")));
    }

    [Fact]
    public void New_keeps_secrets_and_cache_out_of_git()
    {
        string folder = Path.Combine(_dir, "demo");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, ".gitignore"), "bin/\n");
        Scaffolder.EnsureGitIgnore(folder);
        var lines = File.ReadAllLines(Path.Combine(folder, ".gitignore"));
        Assert.Contains("bin/", lines);
        Assert.Contains(".sinew/", lines);
        Assert.Contains(".env", lines);
        Assert.Contains(".env.*", lines);
    }

    [Fact]
    public void Project_entry_is_read_from_sinew_toml()
    {
        var file = ProjectFile.Parse("""
            [project]
            name  = "reports"   # comment
            entry = "src/main.snw"
            """);
        Assert.Equal("src/main.snw", file.Get("project", "entry"));
        Assert.Equal("reports", file.Get("project", "name"));
    }

    [Fact]
    public void A_new_project_runs()
    {
        Scaffolder.Create(ScaffoldKind.Project, "hello", _dir);
        var engine = BarPos.Sinew.Runtime.SinewEngine.Create();
        var result = engine.RunFile(Path.Combine(_dir, "hello", "src", "main.snw"));
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("Hello, Sinew!\ntrue\n", result.Output.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("demo", true)]
    [InlineData("sales-analytics", true)]
    [InlineData("1abc", false)]
    [InlineData("../evil", false)]
    public void Names_are_validated(string name, bool valid)
    {
        Assert.Equal(valid, Scaffolder.IsValidName(name));
    }
}
