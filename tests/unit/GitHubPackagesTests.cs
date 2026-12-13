using System.IO.Compression;
using BarPos.Sinew.Runtime;
using Sinew.Packages;

namespace Sinew.Tests.Unit;

public sealed class GitHubPackagesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sinew-gh-" + Guid.NewGuid().ToString("N"));
    private readonly string _registry;
    private readonly string _project;
    private readonly Dictionary<string, FakeRepository> _repositories = new(StringComparer.Ordinal);

    public GitHubPackagesTests()
    {
        _registry = Path.Combine(_dir, "registry");
        _project = Path.Combine(_dir, "app");
        Directory.CreateDirectory(_registry);
        Directory.CreateDirectory(Path.Combine(_project, "src"));
        File.WriteAllText(Path.Combine(_project, "sinew.toml"), "[project]\nname = \"app\"\nentry = \"src/main.snw\"\n\n[dependencies]\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Packs a package and attaches it to a release of a pretend GitHub repository.</summary>
    private string Release(string repository, string name, string version, string code, string dependencies = "",
        string kind = "package", bool digest = true)
    {
        string folder = Path.Combine(_dir, "src-" + repository.Replace('/', '-') + "-" + version);
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        string manifest = $"[{kind}]\nname = \"{name}\"\nversion = \"{version}\"\n\n[dependencies]\n{dependencies}";
        File.WriteAllText(Path.Combine(folder, "sinew.toml"), manifest);
        File.WriteAllText(Path.Combine(folder, "src", "lib.snw"), code);
        var packed = Packer.Pack(Workspace.Find(folder)!);
        if (!_repositories.TryGetValue(repository, out var fake))
        {
            _repositories[repository] = fake = new FakeRepository(repository);
        }

        fake.Releases.Add((version, packed.ArchivePath, digest ? packed.Sha256 : "", ProjectFile.Parse(manifest)));
        return packed.ArchivePath;
    }

    private PackageManager Manager(bool allowPlugins = false)
        => new(Workspace.Find(_project)!, new Registry(_registry), new StringWriter())
        {
            ConfirmPlugin = (_, _) => allowPlugins,
            OpenGitHub = repository => _repositories.TryGetValue(repository, out var fake)
                ? fake
                : throw new PackageException($"there is no public repository github.com/{repository}"),
        };

    private SinewResult RunApp(string code)
    {
        using var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = _project });
        return engine.Run(code);
    }

    [Fact]
    public void A_package_is_added_from_the_releases_of_a_repository()
    {
        Release("someone/vat-helpers", "vat-helpers", "0.1.0", "fn gross(x) = x * 1.23\n");
        Release("someone/vat-helpers", "vat-helpers", "0.2.0", "fn gross(x) = x * 1.23\nfn net(x) = x / 1.23\n");
        var (name, lockFile) = Manager().AddFromGitHub("someone/vat-helpers", null);
        Assert.Equal("vat-helpers", name);
        var locked = lockFile.Find("vat-helpers")!;
        Assert.Equal("0.2.0", locked.Version.ToString());
        Assert.Equal("someone/vat-helpers", locked.GitHub);
        Assert.Contains("vat-helpers = { github = \"someone/vat-helpers\", version = \"^0.2.0\" }",
            File.ReadAllText(Path.Combine(_project, "sinew.toml")), StringComparison.Ordinal);
        Assert.Contains("source = \"github:someone/vat-helpers\"", File.ReadAllText(Path.Combine(_project, "sinew.lock")), StringComparison.Ordinal);
        var result = RunApp("use vat_helpers\nvat_helpers.net(123)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("100", result.Display);
    }

    [Fact]
    public void A_fresh_clone_installs_the_locked_version_from_github()
    {
        Release("someone/vat-helpers", "vat-helpers", "0.1.0", "fn v() = 1\n");
        Manager().AddFromGitHub("someone/vat-helpers", null);
        Directory.Delete(Path.Combine(_project, ".sinew"), recursive: true);
        Release("someone/vat-helpers", "vat-helpers", "0.1.1", "fn v() = 2\n");
        Manager().Install(locked: true);
        var result = RunApp("use vat_helpers\nvat_helpers.v()");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("1", result.Display);
        Assert.Equal("0.1.1", Manager().Upgrade([]).Find("vat-helpers")!.Version.ToString());
    }

    [Fact]
    public void Without_a_published_digest_the_first_download_is_hashed_and_kept()
    {
        string archive = Release("someone/old", "old", "1.0.0", "fn v() = 1\n", digest: false);
        var locked = Manager().AddFromGitHub("someone/old", null).LockFile.Find("old")!;
        Assert.Equal(PackageManagerSha(archive), locked.Sha256);

        Directory.Delete(Path.Combine(_project, ".sinew"), recursive: true);
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            zip.CreateEntry("src/evil.snw");
        }

        var error = Assert.Throws<PackageException>(() => Manager().Install(locked: true));
        Assert.Contains("SHA-256", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void One_name_cannot_come_from_the_registry_and_from_github()
    {
        Release("someone/base", "base", "1.0.0", "fn one() = 1\n");
        Release("someone/extra", "extra", "1.0.0", "fn x() = 1\n", "base = \"^1.0\"\n");
        Manager().AddFromGitHub("someone/base", null);
        var error = Assert.Throws<PackageException>(() => Manager().AddFromGitHub("someone/extra", null));
        Assert.Contains("one name can come from one place only", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("extra", File.ReadAllText(Path.Combine(_project, "sinew.toml")), StringComparison.Ordinal);
    }

    [Fact]
    public void Github_packages_can_depend_on_other_github_packages()
    {
        Release("someone/base", "base", "1.0.0", "fn two() = 2\n");
        Release("someone/extra", "extra", "1.0.0", "use base\nfn three() = base.two() + 1\n",
            "base = { github = \"someone/base\", version = \"^1.0\" }\n");
        var lockFile = Manager().AddFromGitHub("someone/extra", null).LockFile;
        Assert.Equal("someone/base", lockFile.Find("base")!.GitHub);
        var result = RunApp("use extra\nextra.three()");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("3", result.Display);
    }

    [Fact]
    public void Plugins_from_github_need_confirmation_for_every_new_version()
    {
        Release("someone/tool", "tool", "1.0.0", "", kind: "plugin");
        Assert.Contains("runs native code",
            Assert.Throws<PackageException>(() => Manager().AddFromGitHub("someone/tool", null)).Message, StringComparison.Ordinal);
        Assert.True(Manager(allowPlugins: true).AddFromGitHub("someone/tool", null).LockFile.Find("tool")!.Approved);
        Assert.True(Manager().Install().Find("tool")!.Approved);
        Release("someone/tool", "tool", "1.0.1", "", kind: "plugin");
        Assert.Throws<PackageException>(() => Manager().Upgrade([]));
        Assert.Equal("1.0.1", Manager(allowPlugins: true).Upgrade([]).Find("tool")!.Version.ToString());
    }

    [Fact]
    public void Github_dependencies_cannot_go_into_the_registry()
    {
        string folder = Path.Combine(_dir, "pkg");
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "sinew.toml"),
            "[package]\nname = \"pkg\"\nversion = \"1.0.0\"\n\n[dependencies]\nbase = { github = \"someone/base\", version = \"^1.0\" }\n");
        File.WriteAllText(Path.Combine(folder, "src", "lib.snw"), "fn f() = 1\n");
        Packer.Pack(Workspace.Find(folder)!); // fine for a GitHub release
        Assert.Throws<PackageException>(() => Packer.Pack(Workspace.Find(folder)!, registryFolder: _registry));
    }

    [Fact]
    public void A_package_can_use_itself_from_its_own_folder()
    {
        string folder = Path.Combine(_dir, "vat");
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "sinew.toml"), "[package]\nname = \"vat-tools\"\nversion = \"1.0.0\"\n");
        File.WriteAllText(Path.Combine(folder, "src", "lib.snw"), "fn gross(x) = x * 1.23\n");
        using var engine = SinewEngine.Create(new SinewOptions { BaseDirectory = folder });
        var result = engine.Run("use vat_tools\nvat_tools.gross(100)");
        Assert.True(result.Success, result.Error?.Formatted);
        Assert.Equal("123.00", result.Display);
    }

    [Theory]
    [InlineData("v1.2.0", "1.2.0")]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData("vat-helpers-0.3.1", "0.3.1")]
    [InlineData("v2.0.0-beta.1", "2.0.0-beta.1")]
    [InlineData("latest", null)]
    public void Release_tags_name_versions(string tag, string? version)
        => Assert.Equal(version, GitHubRepository.VersionOfTag(tag)?.ToString());

    [Theory]
    [InlineData("someone/their-package", true)]
    [InlineData("BarPos/SinewCustomPackage", true)]
    [InlineData("money-tools", false)]
    [InlineData("a/b/c", false)]
    [InlineData("-bad/repo", false)]
    public void Repository_names_are_checked(string text, bool valid) => Assert.Equal(valid, GitHubRepository.IsValidName(text));

    [Fact]
    public void The_lock_file_keeps_the_source()
    {
        var lockFile = new LockFile([new LockedPackage("vat", SemanticVersion.Parse("1.0.0"), PackageKinds.Sinew, "https://x/vat.zip", "ab", [], GitHub: "someone/vat")]);
        var read = LockFile.Parse(lockFile.ToToml());
        Assert.Equal("someone/vat", read.Find("vat")!.GitHub);
        Assert.Throws<FormatException>(() => LockFile.Parse("version = 1\n[[package]]\nname = \"a\"\nversion = \"1.0.0\"\nurl = \"u\"\nsha256 = \"s\"\nsource = \"gitlab:x/y\"\n"));
    }

    private static string PackageManagerSha(string path)
        => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private sealed class FakeRepository(string repository) : IGitHubRepository
    {
        public List<(string Version, string Archive, string Sha256, ProjectFile Manifest)> Releases { get; } = [];

        public string Repository => repository;

        public string Location => "github.com/" + repository;

        public IndexEntry Load()
        {
            var newest = Releases[^1].Manifest;
            string kind = newest.Kind == "plugin" ? PackageKinds.Plugin : PackageKinds.Sinew;
            return new IndexEntry(newest.Name!, "", kind, "", [.. Releases.Select(r => new IndexVersion(
                SemanticVersion.Parse(r.Version), r.Archive, r.Sha256, r.Manifest.Dependencies, kind == PackageKinds.Plugin ? 1 : null, false))]);
        }

        public IndexEntry? Find(string name) => Load() is { } entry && entry.Name == name ? entry : null;

        public byte[] Download(string url) => File.ReadAllBytes(url);
    }
}
