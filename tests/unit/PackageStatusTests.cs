using System.Text.Json;
using Sinew.Packages;

namespace Sinew.Tests.Unit;

/// <summary>sinew packages (PackageManager.Status) and sinew search (Registry.List).</summary>
public sealed class PackageStatusTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-pst-" + Guid.NewGuid().ToString("N"));
    private readonly string _registry;
    private readonly string _project;

    public PackageStatusTests()
    {
        _registry = Path.Combine(_dir, "registry");
        _project = Path.Combine(_dir, "app");
        Directory.CreateDirectory(_registry);
        Directory.CreateDirectory(Path.Combine(_project, "src"));
        File.WriteAllText(Path.Combine(_project, "sinew.toml"), "[project]\nname = \"app\"\nentry = \"src/main.snw\"\n\n[dependencies]\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Publish(string name, string version, string description = "")
    {
        string folder = Path.Combine(_dir, "src-" + name + "-" + version);
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "sinew.toml"),
            $"[package]\nname = \"{name}\"\nversion = \"{version}\"\ndescription = \"{description}\"\n\n[dependencies]\n");
        File.WriteAllText(Path.Combine(folder, "src", "lib.snw"), "fn one() = 1\n");
        var result = Packer.Pack(Workspace.Find(folder)!, Path.Combine(_dir, "archives", "{name}-{version}.zip"), _registry);
        Directory.CreateDirectory(Path.Combine(_dir, "archives"));
        File.Copy(result.ArchivePath, result.Url);
    }

    private PackageManager Manager() => new(Workspace.Find(_project)!, new Registry(_registry), new StringWriter());

    [Fact]
    public void Status_lists_a_dependency_before_and_after_install_and_sees_upgrades()
    {
        Publish("money-tools", "1.0.0", "Money helpers");
        File.AppendAllText(Path.Combine(_project, "sinew.toml"), "money-tools = \"^1.0\"\n");

        var before = Assert.Single(Manager().Status());
        Assert.Equal("money-tools", before.Name);
        Assert.Equal("^1.0", before.Range);
        Assert.Null(before.Locked);
        Assert.Equal("1.0.0", before.Newest?.ToString());
        Assert.False(before.CanUpgrade);

        Manager().Install(locked: false);
        Publish("money-tools", "1.2.0");
        Publish("money-tools", "2.0.0");

        var after = Assert.Single(Manager().Status());
        Assert.Equal("1.0.0", after.Locked?.ToString());
        Assert.Equal("1.2.0", after.Newest?.ToString());
        Assert.Equal("2.0.0", after.Latest?.ToString());
        Assert.True(after.CanUpgrade);
        Assert.Null(after.Problem);
    }

    [Fact]
    public void Status_without_look_up_reads_only_the_lock_file()
    {
        Publish("money-tools", "1.0.0");
        Manager().Add("money-tools", null, null);
        var status = Assert.Single(Manager().Status(lookUp: false));
        Assert.Equal("1.0.0", status.Locked?.ToString());
        Assert.Null(status.Newest);
        Assert.Null(status.Latest);
    }

    [Fact]
    public void Status_reports_a_missing_package_as_a_problem()
    {
        File.AppendAllText(Path.Combine(_project, "sinew.toml"), "nowhere = \"^1.0\"\n");
        var status = Assert.Single(Manager().Status());
        Assert.NotNull(status.Problem);
    }

    [Fact]
    public void Packages_json_has_one_entry_per_dependency()
    {
        Publish("money-tools", "1.0.0");
        Manager().Add("money-tools", null, null);
        Publish("money-tools", "1.1.0");
        var output = new StringWriter();
        Assert.Equal(0, Sinew.Cli.PackageCommands.Packages(Manager().Status(), json: true, output));
        using var doc = JsonDocument.Parse(output.ToString());
        var entry = Assert.Single(doc.RootElement.GetProperty("packages").EnumerateArray());
        Assert.Equal("money-tools", entry.GetProperty("name").GetString());
        Assert.Equal("1.0.0", entry.GetProperty("locked").GetString());
        Assert.Equal("1.1.0", entry.GetProperty("newest").GetString());
        Assert.True(entry.GetProperty("canUpgrade").GetBoolean());

        var table = new StringWriter();
        Assert.Equal(0, Sinew.Cli.PackageCommands.Packages(Manager().Status(), json: false, table));
        Assert.Contains("money-tools", table.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_list_and_search_find_published_packages()
    {
        Publish("money-tools", "1.0.0", "Money helpers");
        Publish("dates", "0.3.0", "Calendar functions");
        Assert.Equal(["dates", "money-tools"], new Registry(_registry).List().Order().ToArray());

        var output = new StringWriter();
        Assert.Equal(0, Sinew.Cli.PackageCommands.Search(new Registry(_registry), "calendar", json: true, output));
        using var doc = JsonDocument.Parse(output.ToString());
        var entry = Assert.Single(doc.RootElement.GetProperty("packages").EnumerateArray());
        Assert.Equal("dates", entry.GetProperty("name").GetString());
        Assert.Equal("0.3.0", entry.GetProperty("latest").GetString());
    }
}
