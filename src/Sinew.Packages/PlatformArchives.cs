using System.Runtime.InteropServices;
using Tomlyn.Model;

namespace Sinew.Packages;

/// <summary>The archive of a plugin built for one platform, such as osx-arm64.</summary>
public sealed record PlatformArchive(string Url, string Sha256);

/// <summary>
/// Plugins are published as one archive per platform as well as one archive with every platform, so
/// <c>sinew add</c> downloads only the build the computer runs. Older sinew versions use the archive with
/// every platform.
/// </summary>
public static class PlatformArchives
{
    /// <summary>The platforms plugins are built for, the same six Sinew itself is released for.</summary>
    public static readonly IReadOnlyList<string> Known = ["linux-arm64", "linux-x64", "osx-arm64", "osx-x64", "win-arm64", "win-x64"];

    /// <summary>The platform of this computer, such as osx-arm64, or null when it is not one plugins are built for.</summary>
    public static string? Current()
    {
        string? os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : OperatingSystem.IsLinux() ? "linux" : null;
        string? arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null,
        };
        return os is null || arch is null ? null : $"{os}-{arch}";
    }

    /// <summary>
    /// The archive to download: the one built for <paramref name="platform"/> when there is one, otherwise the
    /// archive with every platform.
    /// </summary>
    public static PlatformArchive Pick(string url, string sha256, IReadOnlyDictionary<string, PlatformArchive>? platforms, string? platform)
        => platform is not null && platforms is not null && platforms.TryGetValue(platform, out var archive)
            ? archive
            : new PlatformArchive(url, sha256);

    /// <summary>Reads a <c>platforms</c> table: one <c>{ url, sha256 }</c> table per platform.</summary>
    internal static IReadOnlyDictionary<string, PlatformArchive>? Parse(TomlTable entry, string source)
    {
        if (!entry.TryGetValue("platforms", out var value))
        {
            return null;
        }

        if (value is not TomlTable table)
        {
            throw new FormatException($"{source}: platforms must be a table of {{ url, sha256 }} per platform");
        }

        var platforms = new SortedDictionary<string, PlatformArchive>(StringComparer.Ordinal);
        foreach (var (platform, archive) in table)
        {
            if (archive is not TomlTable fields || !fields.TryGetValue("url", out var url) || url is not string u ||
                !fields.TryGetValue("sha256", out var sha) || sha is not string s)
            {
                throw new FormatException($"{source}: platforms.{platform} must have a url and a sha256");
            }

            platforms[platform] = new PlatformArchive(u, s.ToLowerInvariant());
        }

        return platforms;
    }

    /// <summary>
    /// The <c>platforms</c> table as TOML: one <c>[&lt;array&gt;.platforms.&lt;platform&gt;]</c> table each, which belong
    /// to the last <c>[[&lt;array&gt;]]</c> entry above them, so they must come after its other keys.
    /// </summary>
    internal static string ToToml(string array, IReadOnlyDictionary<string, PlatformArchive> platforms)
        => string.Concat(platforms.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
            $"[{array}.platforms.{p.Key}]\nurl    = {LockFile.Quote(p.Value.Url)}\nsha256 = {LockFile.Quote(p.Value.Sha256)}\n"));
}
