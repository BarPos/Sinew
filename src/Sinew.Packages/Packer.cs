using System.IO.Compression;
using System.Text;

namespace Sinew.Packages;

/// <summary>What <c>sinew pack</c> made.</summary>
/// <param name="Platforms">For a plugin: the archive of each platform it was built for, by platform.</param>
public sealed record PackResult(
    string Name,
    SemanticVersion Version,
    string ArchivePath,
    string Sha256,
    string Url,
    string Entry,
    IReadOnlyList<PackedPlatform> Platforms);

/// <summary>The archive of a plugin for one platform: its sinew.toml, README and LICENSE files and bin/&lt;platform&gt;/.</summary>
public sealed record PackedPlatform(string Platform, string ArchivePath, string Sha256, string Url);

/// <summary>
/// sinew pack: zips a package (its sinew.toml, src/ and README/LICENSE files) into a reproducible archive and
/// writes the [[versions]] entry for the registry. With a registry folder, the entry is added to
/// packages/&lt;name&gt;/package.toml there.
/// </summary>
public static class Packer
{
    /// <summary>The address releases of SinewPackages are downloaded from; {name} and {version} are filled in.</summary>
    public const string DefaultUrlTemplate = "https://github.com/BarPos/SinewPackages/releases/download/{name}-{version}/{name}-{version}.zip";

    private static readonly DateTimeOffset FixedTime = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static PackResult Pack(Workspace workspace, string? urlTemplate = null, string? registryFolder = null)
    {
        var manifest = workspace.Project;
        if (manifest is null || manifest.Kind is not ("package" or "plugin"))
        {
            throw new PackageException("sinew pack works in a package folder: one whose sinew.toml has a [package] or [plugin] table");
        }

        string kind = manifest.Kind == "plugin" ? PackageKinds.Plugin : PackageKinds.Sinew;
        string name = manifest.Name ?? throw new PackageException($"{manifest.Path}: [{manifest.Kind}] has no name");
        if (!SemanticVersion.TryParse(manifest.Version, out var version))
        {
            throw new PackageException($"{manifest.Path}: [{manifest.Kind}] version must be a version such as 1.2.3");
        }

        foreach (var dependency in manifest.Dependencies)
        {
            if (dependency.IsPath)
            {
                throw new PackageException($"{name} depends on {dependency.Name} by path; a published package can only depend on registry or GitHub packages");
            }

            if (dependency.IsGitHub && registryFolder is not null)
            {
                throw new PackageException(
                    $"{name} depends on {dependency.Name} from github.com/{dependency.GitHub}; packages in the registry can only depend on registry packages");
            }
        }

        var files = FilesToPack(manifest.Directory, kind).ToList();
        string archivePath = Path.Combine(workspace.BuildDirectory, $"{name}-{version}.zip");
        Directory.CreateDirectory(workspace.BuildDirectory);
        byte[] archive = Zip(manifest.Directory, files);
        File.WriteAllBytes(archivePath, archive);
        string sha = PackageManager.Sha256Of(archive);
        string url = (urlTemplate ?? DefaultUrlTemplate).Replace("-{platform}", "", StringComparison.Ordinal)
            .Replace("{platform}", "", StringComparison.Ordinal)
            .Replace("{name}", name, StringComparison.Ordinal)
            .Replace("{version}", version.ToString(), StringComparison.Ordinal);

        var platforms = new List<PackedPlatform>();
        if (kind == PackageKinds.Plugin)
        {
            // one archive per platform as well, so sinew add downloads only the build the computer runs
            foreach (string platform in files.Where(f => f.StartsWith("bin/", StringComparison.Ordinal))
                         .Select(f => f.Split('/')[1]).Distinct().Order(StringComparer.Ordinal))
            {
                string platformPath = Path.Combine(workspace.BuildDirectory, $"{name}-{version}-{platform}.zip");
                byte[] platformArchive = Zip(manifest.Directory, files.Where(f => !f.StartsWith("bin/", StringComparison.Ordinal) ||
                                                                                f.StartsWith($"bin/{platform}/", StringComparison.Ordinal)));
                File.WriteAllBytes(platformPath, platformArchive);
                platforms.Add(new PackedPlatform(platform, platformPath, PackageManager.Sha256Of(platformArchive), PlatformUrl(urlTemplate ?? DefaultUrlTemplate, name, version, platform)));
            }
        }

        string entry = VersionEntry(version, url, sha, manifest.Dependencies, kind == PackageKinds.Plugin ? PluginContract(manifest) : null,
            platforms.ToDictionary(p => p.Platform, p => new PlatformArchive(p.Url, p.Sha256), StringComparer.Ordinal));
        File.WriteAllText(Path.Combine(workspace.BuildDirectory, $"{name}-{version}.package.toml"), entry);
        if (registryFolder is not null)
        {
            AddToRegistry(registryFolder, manifest, kind, version, entry);
        }

        return new PackResult(name, version, archivePath, sha, url, entry, platforms);
    }

    /// <summary>
    /// Where a platform's archive is uploaded: the template's {platform}, or else the archive with every
    /// platform's address with -&lt;platform&gt; before .zip.
    /// </summary>
    internal static string PlatformUrl(string template, string name, SemanticVersion version, string platform)
    {
        if (!template.Contains("{platform}", StringComparison.Ordinal))
        {
            template = template.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? template[..^4] + "-{platform}" + template[^4..]
                : template + "-{platform}";
        }

        return template.Replace("{name}", name, StringComparison.Ordinal)
            .Replace("{version}", version.ToString(), StringComparison.Ordinal)
            .Replace("{platform}", platform, StringComparison.Ordinal);
    }

    /// <summary>
    /// The plugin contract a plugin needs: <c>sdk</c> in its [plugin] table, or 1. Plugins that add a database
    /// for read sql need 2.
    /// </summary>
    private static int PluginContract(ProjectFile manifest)
    {
        string? sdk = manifest.Get("plugin", "sdk");
        if (sdk is null)
        {
            return 1;
        }

        return int.TryParse(sdk, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int contract) && contract >= 1
            ? contract
            : throw new PackageException($"{manifest.Path}: [plugin] sdk must be a whole number such as 2, the plugin contract it needs");
    }

    /// <summary>The files that go into the archive, as paths relative to <paramref name="root"/> with forward slashes.</summary>
    public static IEnumerable<string> FilesToPack(string root, string kind)
    {
        yield return ProjectFile.FileName;
        foreach (string file in Directory.EnumerateFiles(root).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal))
        {
            string upper = file.ToUpperInvariant();
            if (upper.StartsWith("README", StringComparison.Ordinal) || upper.StartsWith("LICENSE", StringComparison.Ordinal) ||
                upper.StartsWith("LICENCE", StringComparison.Ordinal) || upper.StartsWith("CHANGELOG", StringComparison.Ordinal))
            {
                yield return file;
            }
        }

        // a Sinew package: its src folder; a plugin: the published programs in bin/<platform>/
        foreach (string folder in kind == PackageKinds.Plugin ? new[] { "bin" } : ["src"])
        {
            string full = Path.Combine(root, folder);
            if (!Directory.Exists(full))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
                         .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                         .Where(f => !f.Split('/').Any(part => part.StartsWith(".env", StringComparison.Ordinal) || part == ".sinew"))
                         .Where(f => kind != PackageKinds.Plugin || IsPlatformFolder(f.Split('/')[1]))
                         .Order(StringComparer.Ordinal))
            {
                yield return file;
            }
        }
    }

    /// <summary>bin/osx-arm64 and the like: the folders plugin builds are published into.</summary>
    public static bool IsPlatformFolder(string name)
        => name.Split('-') is [var os, var arch] && os is "win" or "linux" or "osx" && arch is "x64" or "arm64";

    /// <summary>A zip whose bytes depend only on the files' names and contents.</summary>
    private static byte[] Zip(string root, IEnumerable<string> files)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string file in files)
            {
                var entry = zip.CreateEntry(file, CompressionLevel.Optimal);
                entry.LastWriteTime = FixedTime;
                entry.ExternalAttributes = file.StartsWith("bin/", StringComparison.Ordinal) ? unchecked((int)0x81ED0000) : unchecked((int)0x81A40000);
                using var output = entry.Open();
                using var input = File.OpenRead(Path.Combine(root, file));
                input.CopyTo(output);
            }
        }

        return stream.ToArray();
    }

    private static string VersionEntry(
        SemanticVersion version, string url, string sha, IReadOnlyList<DependencySpec> dependencies, int? sdk,
        IReadOnlyDictionary<string, PlatformArchive> platforms)
    {
        var text = new StringBuilder();
        text.Append("[[versions]]\n");
        text.Append($"version = {LockFile.Quote(version.ToString())}\n");
        text.Append($"url     = {LockFile.Quote(url)}\n");
        text.Append($"sha256  = {LockFile.Quote(sha)}\n");
        if (sdk is int contract)
        {
            text.Append($"sdk     = {contract}\n");
        }

        if (dependencies.Count > 0)
        {
            text.Append("dependencies = { ");
            text.Append(string.Join(", ", dependencies.Select(d => $"{Key(d.Name)} = {LockFile.Quote(d.Range!)}")));
            text.Append(" }\n");
        }

        if (platforms.Count > 0)
        {
            text.Append(PlatformArchives.ToToml("versions", platforms));
        }

        return text.ToString();
    }

    private static void AddToRegistry(string registryFolder, ProjectFile manifest, string kind, SemanticVersion version, string entry)
    {
        string name = manifest.Name!;
        string folder = Path.Combine(registryFolder, "packages", name);
        string path = Path.Combine(folder, "package.toml");
        Directory.CreateDirectory(folder);
        string text;
        if (File.Exists(path))
        {
            text = File.ReadAllText(path);
            var existing = IndexEntry.Parse(text, path);
            if (existing.Versions.Any(v => v.Version == version))
            {
                throw new PackageException($"{path} already lists {name} {version}; published versions never change, so raise the version first");
            }

            if (existing.Kind != kind)
            {
                throw new PackageException($"{path} lists {name} as a {existing.Kind} package, not a {kind}");
            }
        }
        else
        {
            string Field(string key) => manifest.Get(manifest.Kind!, key) ?? "";
            text = $"""
                name        = {LockFile.Quote(name)}
                description = {LockFile.Quote(Field("description"))}
                kind        = {LockFile.Quote(kind)}
                licence     = {LockFile.Quote(Field("licence"))}

                """.ReplaceLineEndings("\n");
        }

        text = text.TrimEnd('\n') + "\n\n" + entry;
        IndexEntry.Parse(text, path);
        File.WriteAllText(path, text);
    }

    private static string Key(string name) => name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? name : LockFile.Quote(name);
}
