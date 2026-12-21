using System.IO.Compression;
using System.Text.Json.Nodes;
using BarPos.Sinew.Runtime;
using BarPos.Sinew.Sdk;
using Sinew.Packages;

namespace Sinew.Tests.Unit;

public sealed class VersionTests
{
    [Theory]
    [InlineData("^1.2", "1.2.0", true)]
    [InlineData("^1.2", "1.9.9", true)]
    [InlineData("^1.2", "2.0.0", false)]
    [InlineData("^1.2", "1.1.9", false)]
    [InlineData("1.2", "1.5.0", true)]
    [InlineData("^0.2.3", "0.2.9", true)]
    [InlineData("^0.2.3", "0.3.0", false)]
    [InlineData("^0.0.3", "0.0.4", false)]
    [InlineData("~1.2", "1.2.7", true)]
    [InlineData("~1.2", "1.3.0", false)]
    [InlineData("=1.2.3", "1.2.3", true)]
    [InlineData("=1.2.3", "1.2.4", false)]
    [InlineData(">=1.0, <1.5", "1.4.9", true)]
    [InlineData(">=1.0, <1.5", "1.5.0", false)]
    [InlineData("*", "7.0.0", true)]
    [InlineData("^1.0", "2.0.0-beta.1", false)]
    [InlineData("^1.0", "1.1.0-beta.1", false)]
    [InlineData("^1.1.0-beta.1", "1.1.0-beta.2", true)]
    public void Ranges_follow_cargo_rules(string range, string version, bool expected)
        => Assert.Equal(expected, VersionRange.Parse(range).Contains(SemanticVersion.Parse(version)));

    [Fact]
    public void Versions_order_numerically_and_pre_releases_come_first()
    {
        var versions = new[] { "1.10.0", "1.2.0", "1.2.0-rc.1", "1.2.0-beta.2", "1.2.0-beta.10" }.Select(SemanticVersion.Parse).Order().Select(v => v.ToString());
        Assert.Equal(["1.2.0-beta.2", "1.2.0-beta.10", "1.2.0-rc.1", "1.2.0", "1.10.0"], versions);
    }

    [Theory]
    [InlineData("1.2")]
    [InlineData("v1.2.3")]
    [InlineData("1.2.x")]
    public void Bad_versions_are_rejected(string text) => Assert.False(SemanticVersion.TryParse(text, out _));

    [Fact]
    public void Best_picks_the_newest_fitting_version()
    {
        var versions = new[] { "2.0.0", "2.1.3", "2.1.4-beta.1", "3.0.0" }.Select(SemanticVersion.Parse);
        Assert.Equal("2.1.3", VersionRange.Parse("^2.1").Best(versions)!.ToString());
    }
}

public sealed class ProjectFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-project-" + Guid.NewGuid().ToString("N"));

    public ProjectFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string relative, string text)
    {
        string path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Dependencies_and_tasks_are_read()
    {
        var file = ProjectFile.Parse("""
            [project]
            name = "reports"

            [dependencies]
            charts-extra = "^2.1"
            common       = { path = "../common" }

            [tasks]
            monthly = "run src/monthly.snw"
            """);
        Assert.Equal([new DependencySpec("charts-extra", "^2.1", null), new DependencySpec("common", null, "../common")], file.Dependencies);
        Assert.Equal("charts_extra", file.Dependencies[0].ModuleName);
        Assert.Equal("run src/monthly.snw", Assert.Single(file.Tasks).Value);
    }

    [Fact]
    public void Toml_errors_name_the_line_and_column()
    {
        var error = Assert.Throws<FormatException>(() => ProjectFile.Parse("[project]\nname = \n", "x/sinew.toml"));
        Assert.StartsWith("x/sinew.toml:2:", error.Message);
        Assert.DoesNotContain("Exception while", error.Message);
    }

    [Fact]
    public void Project_settings_beat_solution_settings()
    {
        Write("sinew.toml", """
            [solution]
            name = "sales"
            members = ["reports"]

            [numbers]
            round = "even"

            [currency]
            base = "PLN"
            rates = "data/rates.csv"
            """);
        Write("reports/sinew.toml", """
            [project]
            name = "reports"

            [numbers]
            round = "up"

            [rules]
            strict = false
            """);
        var workspace = Workspace.Find(Path.Combine(_dir, "reports"))!;
        Assert.Equal("up", workspace.Settings.Round);
        Assert.Equal("PLN", workspace.Settings.CurrencyBase);
        Assert.Equal(Path.Combine(_dir, "data", "rates.csv"), workspace.Settings.CurrencyRates);
        Assert.False(workspace.Settings.Strict);
        Assert.Equal(Path.Combine(_dir, "sinew.lock"), workspace.LockPath);
        Assert.Equal(Path.Combine(_dir, ".sinew", "packages"), workspace.PackagesDirectory);
    }

    [Fact]
    public void A_project_not_listed_by_the_solution_stands_alone()
    {
        Write("sinew.toml", "[solution]\nname = \"s\"\nmembers = []\n");
        Write("loose/sinew.toml", "[project]\nname = \"loose\"\n");
        var workspace = Workspace.Find(Path.Combine(_dir, "loose"))!;
        Assert.Null(workspace.Solution);
        Assert.Equal(Path.Combine(_dir, "loose"), workspace.RootDirectory);
    }

    [Fact]
    public void A_project_inside_a_solution_that_does_not_list_it_gets_a_warning()
    {
        Write("sinew.toml", "[solution]\nname = \"shop\"\nmembers = []\n");
        Write("loose/sinew.toml", "[project]\nname = \"loose\"\n");
        var workspace = Workspace.Find(Path.Combine(_dir, "loose"))!;
        Assert.Equal("shop", workspace.UnlistedIn?.Name);
        Assert.Contains(workspace.Settings.Warnings, w => w.Contains("not in its members", StringComparison.Ordinal) && w.Contains("\"loose\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Solution_settings_reach_every_member_unless_it_sets_its_own()
    {
        Write("sinew.toml", "[solution]\nname = \"shop\"\nmembers = [\"sales\", \"hr\"]\n\n[settings]\ntimezone = \"Asia/Tokyo\"\nlocale = \"pl-PL\"\n");
        Write("sales/sinew.toml", "[project]\nname = \"sales\"\n\n[settings]\ntimezone = \"America/New_York\"\n");
        Write("hr/sinew.toml", "[project]\nname = \"hr\"\n");
        var sales = Workspace.Find(Path.Combine(_dir, "sales", "src"))!.Settings;
        var hr = Workspace.Find(Path.Combine(_dir, "hr"))!.Settings;
        Assert.Equal("America/New_York", sales.Timezone);
        Assert.Equal(Path.Combine(_dir, "sales", "sinew.toml"), sales.Sources["settings.timezone"]);
        Assert.Equal("pl-PL", sales.Locale);
        Assert.Equal(Path.Combine(_dir, "sinew.toml"), sales.Sources["settings.locale"]);
        Assert.Equal("Asia/Tokyo", hr.Timezone);
        Assert.Empty(hr.Warnings);
    }

    [Fact]
    public void The_engine_uses_the_project_around_the_script_it_is_given()
    {
        Write("sinew.toml", "[solution]\nname = \"shop\"\nmembers = [\"sales\"]\n\n[numbers]\nround = \"up\"\n");
        Write("sales/sinew.toml", "[project]\nname = \"sales\"\n\n[numbers]\nround = \"down\"\n");
        using var fromSolution = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Output = TextWriter.Null });
        using var fromScript = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, ProjectPath = Path.Combine(_dir, "sales"), Output = TextWriter.Null });
        Assert.Null(fromSolution.ProjectDirectory);
        Assert.Equal(Path.Combine(_dir, "sales"), fromScript.ProjectDirectory);
        Assert.Equal(_dir, fromScript.SolutionDirectory);
    }

    [Fact]
    public void AddMember_writes_the_relative_folder_into_members_and_keeps_the_rest()
    {
        Write("sinew.toml", "# shop\n[solution]\nname = \"shop\"\nmembers = [\n  \"sales\", # money\n]\n\n[settings]\ntimezone = \"UTC\"\n");
        Directory.CreateDirectory(Path.Combine(_dir, "apps", "hr"));
        Assert.Equal("apps/hr", Workspace.AddMember(_dir, Path.Combine(_dir, "apps", "hr")));
        Assert.Null(Workspace.AddMember(_dir, Path.Combine(_dir, "sales")));
        string text = File.ReadAllText(Path.Combine(_dir, "sinew.toml"));
        Assert.Equal("# shop\n[solution]\nname = \"shop\"\nmembers = [\"sales\", \"apps/hr\"]\n\n[settings]\ntimezone = \"UTC\"\n", text);
        Assert.Equal(["sales", "apps/hr"], ProjectFile.Load(Path.Combine(_dir, "sinew.toml")).Members);
    }

    [Fact]
    public void SetMembers_adds_the_key_when_the_solution_has_none()
    {
        string text = ManifestEditor.SetMembers("[solution]\nname = \"s\"\n\n[numbers]\nround = \"up\"\n", ["a"]);
        Assert.Equal("[solution]\nname = \"s\"\nmembers = [\"a\"]\n\n[numbers]\nround = \"up\"\n", text);
    }

    [Fact]
    public void Unknown_keys_are_warnings_and_bad_values_are_errors()
    {
        Write("sinew.toml", "[project]\nname = \"p\"\n\n[numbers]\nrond = \"up\"\n");
        Assert.Contains(Workspace.Find(_dir)!.Settings.Warnings, w => w.Contains("unknown key 'rond'", StringComparison.Ordinal));
        Write("sinew.toml", "[project]\nname = \"p\"\n\n[numbers]\nround = \"sideways\"\n");
        Assert.Contains("not a rounding mode", Assert.Throws<FormatException>(() => Workspace.Find(_dir)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dependencies_can_be_added_and_removed_keeping_the_file_as_written()
    {
        string text = "[project]\nname = \"p\"   # the name\n\n[dependencies]\na = \"^1\"\n\n[tasks]\nci = \"check\"\n";
        string added = ManifestEditor.SetDependency(text, "charts-extra", "\"^2.1\"");
        Assert.Equal("[project]\nname = \"p\"   # the name\n\n[dependencies]\na = \"^1\"\ncharts-extra = \"^2.1\"\n\n[tasks]\nci = \"check\"\n", added);
        string changed = ManifestEditor.SetDependency(added, "a", "\"^1.4\"");
        Assert.Contains("a = \"^1.4\"\n", changed, StringComparison.Ordinal);
        Assert.Equal(text.Replace("a = \"^1\"\n", "", StringComparison.Ordinal), ManifestEditor.RemoveDependency(text, "a"));
        Assert.Null(ManifestEditor.RemoveDependency(text, "zzz"));
        Assert.EndsWith("\n\n[dependencies]\nx = \"1.0\"\n", ManifestEditor.SetDependency("[project]\nname = \"p\"\n", "x", "\"1.0\""), StringComparison.Ordinal);
    }

    [Fact]
    public void The_lock_file_round_trips()
    {
        var lockFile = new LockFile([
            new LockedPackage("b", SemanticVersion.Parse("1.0.0"), "plugin", "https://x/b.zip", "ab", [], 1, Approved: true),
            new LockedPackage("a", SemanticVersion.Parse("2.1.3"), "sinew", "https://x/a.zip", "cd", ["b"]),
        ]);
        var read = LockFile.Parse(lockFile.ToToml());
        Assert.Equal(["a", "b"], read.Packages.Select(p => p.Name));
        Assert.Equal(lockFile.Packages[0], read.Packages[0] with { Dependencies = lockFile.Packages[0].Dependencies });
        Assert.True(read.Find("b")!.Approved);
        Assert.Equal(["b"], read.Find("a")!.Dependencies);
    }
}

public sealed class SecretsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-secrets-" + Guid.NewGuid().ToString("N"));

    public SecretsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Env_files_understand_quotes_comments_and_export()
    {
        var values = DotEnv.Parse("""
            # a comment
            export A=plain value # comment
            B="line one\nline \"two\""
            C='kept #as written'
            D=
            E="multi
            line"
            """).ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal("plain value", values["A"]);
        Assert.Equal("line one\nline \"two\"", values["B"]);
        Assert.Equal("kept #as written", values["C"]);
        Assert.Equal("", values["D"]);
        Assert.Equal("multi\nline", values["E"]);
    }

    [Fact]
    public void Later_files_and_environment_variables_win()
    {
        File.WriteAllText(Path.Combine(_dir, ".env"), "A=env\nB=env\nC=env\n");
        File.WriteAllText(Path.Combine(_dir, ".env.local"), "B=local\n");
        File.WriteAllText(Path.Combine(_dir, ".env.prod"), "C=prod\n");
        var secrets = Secrets.Load([_dir], "prod", name => name == "A" ? "real" : null);
        Assert.Equal("real", secrets.Get("A"));
        Assert.Equal("local", secrets.Get("B"));
        Assert.Equal("prod", secrets.Get("C"));
        Assert.Null(secrets.Get("D"));
        Assert.Equal("environment", secrets.SourceOf("A"));
    }

    [Fact]
    public void Secrets_never_show()
    {
        var engine = SinewEngine.Create(new SinewOptions { Secrets = new Dictionary<string, string> { ["API_KEY"] = "abc123" } });
        var result = engine.Run("""
            key = secret("API_KEY")
            print(key)
            print("key={key}")
            print([key])
            key
            """);
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.DoesNotContain("abc123", result.Output, StringComparison.Ordinal);
        Assert.Equal("****\nkey=****\n[****]\n", result.Output.ReplaceLineEndings("\n"));
        Assert.Equal("****", result.Display);
    }

    [Fact]
    public void Secrets_come_from_the_projects_env_file()
    {
        File.WriteAllText(Path.Combine(_dir, "sinew.toml"), "[project]\nname = \"p\"\n");
        File.WriteAllText(Path.Combine(_dir, ".env"), "SINEW_TEST_TOKEN=t0k3n\n");
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir });
        Assert.True(engine.Run("secret(\"SINEW_TEST_TOKEN\") == secret(\"SINEW_TEST_TOKEN\")").Success);
        Assert.Contains("is not set", engine.Run("secret(\"SINEW_TEST_NOT_THERE\")").Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ask_secret_uses_the_hidden_prompt_of_the_embedding_program()
    {
        var input = new RecordingInput("s3cret");
        var engine = SinewEngine.Create(new SinewOptions { UserInput = input });
        var result = engine.Run("p = ask secret(\"Password\")\nprint(p)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("****\n", result.Output.ReplaceLineEndings("\n"));
        Assert.Equal(["hidden: Password: "], input.Prompts);
    }

    private sealed class RecordingInput(params string[] answers) : IUserInput
    {
        private readonly Queue<string> _answers = new(answers);

        public List<string> Prompts { get; } = [];

        public bool IsInteractive => true;

        public string? Ask(string prompt)
        {
            Prompts.Add(prompt);
            return _answers.Dequeue();
        }

        public string? AskHidden(string prompt)
        {
            Prompts.Add("hidden: " + prompt);
            return _answers.Dequeue();
        }

        public void Tell(string message)
        {
        }
    }
}

public sealed class PackageManagerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-pm-" + Guid.NewGuid().ToString("N"));
    private readonly string _registry;
    private readonly string _project;

    public PackageManagerTests()
    {
        _registry = Path.Combine(_dir, "registry");
        _project = Path.Combine(_dir, "app");
        Directory.CreateDirectory(_registry);
        Directory.CreateDirectory(Path.Combine(_project, "src"));
        File.WriteAllText(Path.Combine(_project, "sinew.toml"), "[project]\nname = \"app\"\nentry = \"src/main.snw\"\n\n[dependencies]\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Packs a package into the local registry and returns its archive path.</summary>
    private string Publish(string name, string version, string code, string dependencies = "", string kind = "package")
    {
        string folder = Path.Combine(_dir, "src-" + name + "-" + version);
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "sinew.toml"), $"[{kind}]\nname = \"{name}\"\nversion = \"{version}\"\n\n[dependencies]\n{dependencies}");
        File.WriteAllText(Path.Combine(folder, "src", "lib.snw"), code);
        var result = Packer.Pack(Workspace.Find(folder)!, Path.Combine(_dir, "archives", "{name}-{version}.zip"), _registry);
        Directory.CreateDirectory(Path.Combine(_dir, "archives"));
        File.Copy(result.ArchivePath, result.Url);
        return result.Url;
    }

    private PackageManager Manager(StringWriter? log = null, bool allowPlugins = false)
        => new(Workspace.Find(_project)!, new Registry(_registry), log ?? new StringWriter())
        {
            ConfirmPlugin = (_, _) => allowPlugins,
        };

    private SinewResult RunApp(string code)
    {
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _project });
        return engine.Run(code);
    }

    [Fact]
    public void Add_resolves_downloads_locks_and_makes_the_package_usable()
    {
        Publish("money-tools", "1.0.0", "fn gross(x) = x * 1.23\n");
        Publish("money-tools", "1.1.0", "fn gross(x) = x * 1.23\nfn net(x) = x / 1.23\n");
        Publish("money-tools", "2.0.0", "fn gross(x) = x * 2\n");
        var log = new StringWriter();
        var lockFile = Manager(log).Add("money-tools", "^1.0", null);
        Assert.Equal("1.1.0", lockFile.Find("money-tools")!.Version.ToString());
        Assert.Contains("+ money-tools 1.1.0", log.ToString(), StringComparison.Ordinal);
        Assert.Contains("money-tools = \"^1.0\"", File.ReadAllText(Path.Combine(_project, "sinew.toml")), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_project, "sinew.lock")));
        var result = RunApp("use money_tools\nmoney_tools.net(123)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("100", result.Display);
    }

    [Fact]
    public void A_fresh_clone_runs_after_install()
    {
        Publish("money-tools", "1.0.0", "fn gross(x) = x * 1.23\n");
        Manager().Add("money-tools", null, null);
        Directory.Delete(Path.Combine(_project, ".sinew"), recursive: true);
        Assert.Contains("sinew install", RunApp("use money_tools").Error!.Hint, StringComparison.Ordinal);

        Publish("money-tools", "1.0.1", "fn gross(x) = x * 9\n"); // newer, but the lockfile pins 1.0.0
        Manager().Install(locked: true);
        var result = RunApp("use money_tools\nmoney_tools.gross(100)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("123.00", result.Display);
    }

    [Fact]
    public void Upgrade_moves_within_the_range()
    {
        Publish("money-tools", "1.0.0", "fn v() = 1\n");
        Manager().Add("money-tools", "^1.0", null);
        Publish("money-tools", "1.2.0", "fn v() = 2\n");
        Assert.Equal("1.0.0", Manager().Install().Find("money-tools")!.Version.ToString());
        Assert.Equal("1.2.0", Manager().Upgrade([]).Find("money-tools")!.Version.ToString());
    }

    [Fact]
    public void Dependencies_of_packages_are_resolved_together()
    {
        Publish("base", "1.0.0", "fn one() = 1\n");
        Publish("base", "1.4.0", "fn one() = 1\nfn two() = 2\n");
        Publish("extra", "1.0.0", "use base\nfn three() = base.two() + 1\n", "base = \"^1.3\"\n");
        var lockFile = Manager().Add("extra", null, null);
        Assert.Equal("1.4.0", lockFile.Find("base")!.Version.ToString());
        Assert.Equal(["base"], lockFile.Find("extra")!.Dependencies);
        var result = RunApp("use extra\nextra.three()");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("3", result.Display);
    }

    [Fact]
    public void Conflicting_ranges_explain_who_needs_what()
    {
        Publish("base", "1.0.0", "fn one() = 1\n");
        Publish("base", "2.0.0", "fn one() = 1\n");
        Publish("extra", "1.0.0", "fn x() = 1\n", "base = \"^2.0\"\n");
        Manager().Add("base", "^1.0", null);
        var error = Assert.Throws<PackageException>(() => Manager().Add("extra", null, null));
        Assert.Contains("no version of base fits", error.Message, StringComparison.Ordinal);
        Assert.Contains("extra 1.0.0 needs ^2.0", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("extra", File.ReadAllText(Path.Combine(_project, "sinew.toml")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_download_that_does_not_match_its_hash_is_refused()
    {
        string archive = Publish("money-tools", "1.0.0", "fn v() = 1\n");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            zip.CreateEntry("src/evil.snw");
        }

        var error = Assert.Throws<PackageException>(() => Manager().Add("money-tools", null, null));
        Assert.Contains("SHA-256", error.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_project, ".sinew", "packages", "money-tools", "1.0.0")));
    }

    [Fact]
    public void A_package_that_fails_the_type_check_is_not_installed()
    {
        Publish("broken", "1.0.0", "unit kg\nfn f() = 1 kg + 1\n");
        var manager = Manager();
        manager.Verify = (package, available) =>
        {
            using var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = package.Directory });
            if (engine.VerifyPackage(package, available) is { } error)
            {
                throw new PackageException(error.Message);
            }
        };
        Assert.Throws<PackageException>(() => manager.Add("broken", null, null));
    }

    [Fact]
    public void Plugins_need_confirmation_for_every_new_version()
    {
        Publish("tool", "1.0.0", "", kind: "plugin");
        Assert.Contains("runs native code", Assert.Throws<PackageException>(() => Manager().Add("tool", null, null)).Message, StringComparison.Ordinal);
        Assert.True(Manager(allowPlugins: true).Add("tool", null, null).Find("tool")!.Approved);
        Assert.True(Manager().Install().Find("tool")!.Approved); // the same version is not asked about again
        Publish("tool", "1.0.1", "", kind: "plugin");
        Assert.Throws<PackageException>(() => Manager().Upgrade([]));
        Assert.Equal("1.0.1", Manager(allowPlugins: true).Upgrade([]).Find("tool")!.Version.ToString());
    }

    [Fact]
    public void Plugins_are_packed_per_platform_and_install_only_this_computers_build()
    {
        string folder = Path.Combine(_dir, "src-tool");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(folder).FullName, "sinew.toml"), "[plugin]\nname = \"tool\"\nversion = \"1.0.0\"\n");
        foreach (string platform in PlatformArchives.Known)
        {
            Directory.CreateDirectory(Path.Combine(folder, "bin", platform));
            File.WriteAllText(Path.Combine(folder, "bin", platform, "tool"), platform);
        }

        var result = Packer.Pack(Workspace.Find(folder)!, Path.Combine(_dir, "archives", "{name}-{version}.zip"), _registry);
        Assert.Equal(PlatformArchives.Known, result.Platforms.Select(p => p.Platform));
        Assert.Equal(Path.Combine(_dir, "archives", "tool-1.0.0-osx-arm64.zip"), result.Platforms.Single(p => p.Platform == "osx-arm64").Url);
        Directory.CreateDirectory(Path.Combine(_dir, "archives"));
        File.Copy(result.ArchivePath, result.Url);
        foreach (var platform in result.Platforms)
        {
            File.Copy(platform.ArchivePath, platform.Url);
            using var zip = System.IO.Compression.ZipFile.OpenRead(platform.ArchivePath);
            Assert.Equal(["bin/" + platform.Platform + "/tool", "sinew.toml"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        }

        var entry = IndexEntry.Parse(File.ReadAllText(Path.Combine(_registry, "packages", "tool", "package.toml")), "package.toml");
        Assert.Equal(6, entry.Versions.Single().Platforms!.Count);

        var lockFile = Manager(allowPlugins: true).Add("tool", null, null);
        string current = PlatformArchives.Current()!;
        Assert.Equal(6, LockFile.Parse(File.ReadAllText(Path.Combine(_project, "sinew.lock"))).Find("tool")!.Platforms!.Count);
        string installed = Path.Combine(_project, ".sinew", "packages", "tool", "1.0.0", "bin");
        Assert.Equal([current], Directory.GetDirectories(installed).Select(Path.GetFileName));
        Assert.Equal(lockFile.Find("tool")!.Platforms![current].Sha256, File.ReadAllText(Path.Combine(installed, "..", ".sinew-sha256")).Trim());

        // installing again finds it unpacked and downloads nothing
        File.Delete(result.Platforms.Single(p => p.Platform == current).Url);
        Manager(allowPlugins: true).Install();
    }

    [Fact]
    public void A_lock_without_platform_archives_still_installs_the_archive_with_every_platform()
    {
        var platforms = new Dictionary<string, PlatformArchive> { ["plan9-x64"] = new("u", "s") };
        var package = new LockedPackage("tool", SemanticVersion.Parse("1.0.0"), PackageKinds.Plugin, "all.zip", "abc", [], Platforms: platforms);
        Assert.Equal(new PlatformArchive("all.zip", "abc"), package.Archive);
        Assert.Equal(new PlatformArchive("all.zip", "abc"), (package with { Platforms = null }).Archive);
    }

    [Fact]
    public void Archives_cannot_write_outside_their_folder()
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("../escape.txt");
        }

        Assert.Throws<PackageException>(() => PackageManager.Extract(stream.ToArray(), Path.Combine(_dir, "out")));
        Assert.False(File.Exists(Path.Combine(_dir, "escape.txt")));
    }

    [Fact]
    public void Packing_is_reproducible()
    {
        string folder = Path.Combine(_dir, "pkg");
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "sinew.toml"), "[package]\nname = \"pkg\"\nversion = \"1.0.0\"\n");
        File.WriteAllText(Path.Combine(folder, "src", "lib.snw"), "fn f() = 1\n");
        File.WriteAllText(Path.Combine(folder, ".env"), "SECRET=1\n");
        var first = Packer.Pack(Workspace.Find(folder)!);
        File.SetLastWriteTimeUtc(Path.Combine(folder, "src", "lib.snw"), DateTime.UtcNow.AddDays(-3));
        var second = Packer.Pack(Workspace.Find(folder)!);
        Assert.Equal(first.Sha256, second.Sha256);
        using var zip = ZipFile.OpenRead(first.ArchivePath);
        Assert.Equal(["sinew.toml", "src/lib.snw"], zip.Entries.Select(e => e.FullName));
    }
}

public sealed class UseTests
{
    [Fact]
    public void Without_a_project_use_explains_where_packages_come_from()
        => Assert.Contains("sinew new project", TestHelpers.Error("use charts_extra").Hint, StringComparison.Ordinal);

    [Theory]
    [InlineData("use a as")]
    [InlineData("use a as b (c)")]
    [InlineData("use (a)")]
    public void Bad_use_lines_are_syntax_errors(string code)
        => Assert.Equal("syntax", TestHelpers.Error(code).Kind);
}

public sealed class PluginProtocolTests
{
    [Fact]
    public void Values_survive_the_round_trip()
    {
        var table = new SinewTable([new SinewColumn("n", "number")], [[1.50m], [null]]);
        object?[] values = [1.50m, 2.5, "text", true, new DateOnly(2026, 12, 13), new DateTime(2026, 12, 13, 8, 30, 0), null, table];
        foreach (object? value in values)
        {
            var back = PluginProtocol.FromJson(JsonNode.Parse(PluginProtocol.ToJson(value)?.ToJsonString() ?? "null"));
            if (value is SinewTable)
            {
                var t = Assert.IsType<SinewTable>(back);
                Assert.Equal("n", t.Columns[0].Name);
                Assert.Equal(1.50m, t.Rows[0][0]);
                Assert.Null(t.Rows[1][0]);
            }
            else
            {
                Assert.Equal(value, back);
            }
        }

        Assert.Equal("1.50", PluginProtocol.ToJson(1.50m)!.ToJsonString());
    }

    [Fact]
    public void The_host_answers_requests_line_by_line()
    {
        string requests = """
            {"id":1,"method":"describe"}
            {"id":2,"method":"call","function":"twice","arguments":[21]}
            {"id":3,"method":"call","function":"nope","arguments":[]}
            {"method":"exit"}
            """;
        var output = new StringWriter();
        Assert.Equal(0, PluginHost.Serve(new TestPlugin(), new StringReader(requests), output));
        var replies = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToList();
        Assert.Equal(3, replies.Count);
        Assert.Equal("test", (string?)replies[0]["result"]!["name"]);
        Assert.Equal("twice", (string?)replies[0]["result"]!["functions"]![0]!["name"]);
        Assert.Equal(42m, replies[1]["result"]!.GetValue<decimal>());
        Assert.Contains("no function 'nope'", (string?)replies[2]["error"], StringComparison.Ordinal);
    }

    private sealed class TestPlugin : ISinewPlugin
    {
        public string Name => "test";

        public void Register(IPluginRegistry registry)
            => registry.AddFunction(new PluginFunction("twice", ["x"], args => (decimal)args[0]! * 2));
    }
}

public sealed class SettingsInCodeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-settings-" + Guid.NewGuid().ToString("N"));

    public SettingsInCodeTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SinewEngine Engine(string toml, StringWriter? notes = null)
    {
        File.WriteAllText(Path.Combine(_dir, "sinew.toml"), "[project]\nname = \"p\"\n\n" + toml);
        return SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = notes });
    }

    [Fact]
    public void Strict_false_turns_type_errors_into_warnings()
    {
        var notes = new StringWriter();
        var result = Engine("[rules]\nstrict = false\n", notes).Run("unit kg\nunit m\nprint(\"runs\")\nx = 1 kg + 1 m");
        Assert.Equal("runs\n", result.Output.ReplaceLineEndings("\n"));
        Assert.Contains("warning:", notes.ToString(), StringComparison.Ordinal);
        Assert.False(result.Success); // the runtime still stops at the bad line
    }

    [Fact]
    public void Require_expect_stops_programs_that_save_without_a_check()
    {
        var engine = Engine("[rules]\nrequire_expect = true\n");
        var error = engine.Run("t = 1\nt | save \"out.csv\"").Error!;
        Assert.Contains("has no expect", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_broken_project_file_is_reported()
    {
        File.WriteAllText(Path.Combine(_dir, "sinew.toml"), "[project\n");
        var result = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir }).Run("1");
        Assert.Contains("sinew.toml", result.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_repl_shows_a_pipeline_up_to_the_failing_step()
    {
        File.WriteAllText(Path.Combine(_dir, "s.csv"), "a,b\n1,2\n");
        var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, AllowRebinding = true, Notes = TextWriter.Null });
        string code = "read csv \"s.csv\" | derive c = a + b | where nope > 1";
        var result = engine.Run(code);
        Assert.False(result.Success);
        var partial = engine.RunUpToFailure(code, result.Error!, "<repl>");
        Assert.NotNull(partial);
        Assert.StartsWith("where nope", partial.Value.FailingStep, StringComparison.Ordinal);
        Assert.Contains("c", partial.Value.Result.Display, StringComparison.Ordinal);
    }
}
