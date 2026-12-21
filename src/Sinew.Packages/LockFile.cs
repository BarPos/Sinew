using System.Globalization;
using System.Text;
using Tomlyn.Model;

namespace Sinew.Packages;

/// <summary>One package pinned in sinew.lock.</summary>
public sealed record LockedPackage(
    string Name,
    SemanticVersion Version,
    string Kind,
    string Url,
    string Sha256,
    IReadOnlyList<string> Dependencies,
    int? Sdk = null,
    bool Approved = false,
    string? GitHub = null,
    IReadOnlyDictionary<string, PlatformArchive>? Platforms = null)
{
    /// <summary>The archive to download on this computer: its platform's own, or the one with every platform.</summary>
    public PlatformArchive Archive => PlatformArchives.Pick(Url, Sha256, Platforms, PlatformArchives.Current());

    public bool IsPlugin => Kind == PackageKinds.Plugin;

    /// <summary>Where the package comes from: the registry, or github:owner/repo.</summary>
    public string Source => GitHub is null ? "registry" : GitHubRepository.SourcePrefix + GitHub;

    public string ModuleName => Packages.ModuleName.Of(Name);
}

public static class PackageKinds
{
    public const string Sinew = "sinew";
    public const string Plugin = "plugin";
}

/// <summary>
/// sinew.lock: the exact version, download URL and SHA-256 of every package a solution or project uses,
/// so <c>sinew install</c> on a fresh clone restores exactly the same set.
/// </summary>
public sealed class LockFile
{
    public const string FileName = "sinew.lock";
    public const int FormatVersion = 1;

    public LockFile(IEnumerable<LockedPackage> packages)
    {
        Packages = [.. packages.OrderBy(p => p.Name, StringComparer.Ordinal)];
    }

    public IReadOnlyList<LockedPackage> Packages { get; }

    public LockedPackage? Find(string name) => Packages.FirstOrDefault(p => p.Name == name);

    public static LockFile? TryLoad(string path) => File.Exists(path) ? Parse(File.ReadAllText(path), path) : null;

    public static LockFile Parse(string text, string path = FileName)
    {
        var file = ProjectFile.Parse(text, path);
        if (file.Root.TryGetValue("version", out var v) && v is long version && version > FormatVersion)
        {
            throw new FormatException($"{path} was written by a newer sinew (lock format {version}); run sinew update");
        }

        var packages = new List<LockedPackage>();
        if (file.Root.TryGetValue("package", out var list) && list is TomlTableArray array)
        {
            foreach (var entry in array)
            {
                string Text(string key) => entry.TryGetValue(key, out var value) && value is string s
                    ? s
                    : throw new FormatException($"{path}: a [[package]] entry has no {key}");
                packages.Add(new LockedPackage(
                    Text("name"),
                    SemanticVersion.Parse(Text("version")),
                    entry.TryGetValue("kind", out var k) && k is string kind ? kind : PackageKinds.Sinew,
                    Text("url"),
                    Text("sha256"),
                    entry.TryGetValue("dependencies", out var d) && d is TomlArray deps ? [.. deps.OfType<string>()] : [],
                    entry.TryGetValue("sdk", out var sdk) && sdk is long s ? (int)s : null,
                    entry.TryGetValue("approved", out var a) && a is true,
                    entry.TryGetValue("source", out var source) && source is string from ? GitHubOf(from, path) : null,
                    PlatformArchives.Parse(entry, path)));
            }
        }

        return new LockFile(packages);
    }

    private static string? GitHubOf(string source, string path)
    {
        if (source == "registry")
        {
            return null;
        }

        if (source.StartsWith(GitHubRepository.SourcePrefix, StringComparison.Ordinal) &&
            GitHubRepository.IsValidName(source[GitHubRepository.SourcePrefix.Length..]))
        {
            return source[GitHubRepository.SourcePrefix.Length..];
        }

        throw new FormatException($"{path}: unknown package source '{source}'; this sinew knows \"registry\" and \"github:owner/repo\"");
    }

    public string ToToml()
    {
        var text = new StringBuilder();
        text.Append("# sinew.lock: written by sinew add, install and upgrade. Commit it; do not edit it by hand.\n");
        text.Append(CultureInfo.InvariantCulture, $"version = {FormatVersion}\n");
        foreach (var package in Packages)
        {
            text.Append("\n[[package]]\n");
            text.Append(CultureInfo.InvariantCulture, $"name = {Quote(package.Name)}\n");
            text.Append(CultureInfo.InvariantCulture, $"version = {Quote(package.Version.ToString())}\n");
            text.Append(CultureInfo.InvariantCulture, $"kind = {Quote(package.Kind)}\n");
            if (package.GitHub is not null)
            {
                text.Append(CultureInfo.InvariantCulture, $"source = {Quote(package.Source)}\n");
            }

            text.Append(CultureInfo.InvariantCulture, $"url = {Quote(package.Url)}\n");
            text.Append(CultureInfo.InvariantCulture, $"sha256 = {Quote(package.Sha256)}\n");
            if (package.Dependencies.Count > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"dependencies = [{string.Join(", ", package.Dependencies.Order(StringComparer.Ordinal).Select(Quote))}]\n");
            }

            if (package.Sdk is int sdk)
            {
                text.Append(CultureInfo.InvariantCulture, $"sdk = {sdk}\n");
            }

            if (package.IsPlugin)
            {
                text.Append(CultureInfo.InvariantCulture, $"approved = {(package.Approved ? "true" : "false")}\n");
            }

            if (package.Platforms is { Count: > 0 } platforms)
            {
                text.Append(PlatformArchives.ToToml("package", platforms));
            }
        }

        return text.ToString();
    }

    public void Save(string path) => File.WriteAllText(path, ToToml());

    /// <summary>A TOML basic string.</summary>
    internal static string Quote(string value)
    {
        var text = new StringBuilder("\"");
        foreach (char c in value)
        {
            text.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\t' => "\\t",
                '\r' => "\\r",
                < ' ' => string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}"),
                _ => c.ToString(),
            });
        }

        return text.Append('"').ToString();
    }
}
