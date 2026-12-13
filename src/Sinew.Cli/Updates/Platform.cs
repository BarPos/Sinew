using System.Runtime.InteropServices;

namespace Sinew.Cli.Updates;

/// <summary>Which release zip fits this computer.</summary>
internal static class Platform
{
    /// <summary>The runtime identifiers that release.yml builds.</summary>
    public static readonly IReadOnlyList<string> ReleasedRids =
        ["win-x64", "win-arm64", "linux-x64", "linux-arm64", "osx-x64", "osx-arm64"];

    /// <summary>
    /// The runtime identifier of this computer, e.g. linux-x64, or null if it is not one we can name.
    /// It names the processor of the computer, not of this process, so an x64 sinew running under
    /// emulation on Windows on Arm updates itself to the Arm64 build.
    /// </summary>
    public static string? CurrentRid()
    {
        string? os = OperatingSystem.IsWindows() ? "win"
            : OperatingSystem.IsMacOS() ? "osx"
            : OperatingSystem.IsLinux() ? "linux"
            : null;
        string? arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => null,
        };
        return os is null || arch is null ? null : $"{os}-{arch}";
    }

    /// <summary>
    /// The builds that run on a computer, best first. Windows on Arm also runs the x64 build under
    /// emulation, which is all that releases made before the Arm64 build existed have.
    /// </summary>
    public static IReadOnlyList<string> RunnableRids(string rid) =>
        rid == "win-arm64" ? ["win-arm64", "win-x64"] : [rid];

    /// <summary>The first build in <paramref name="assets"/> that runs on <paramref name="rid"/>, or null.</summary>
    public static (string Rid, string AssetName)? PickAsset(ReleaseVersion version, string rid, IEnumerable<string> assets)
    {
        var names = assets.ToHashSet(StringComparer.Ordinal);
        foreach (string candidate in RunnableRids(rid))
        {
            string name = AssetName(version, candidate);
            if (names.Contains(name))
            {
                return (candidate, name);
            }
        }

        return null;
    }

    public static string AssetName(ReleaseVersion version, string rid) => $"sinew-{version}-{rid}.zip";

    public static string ExecutableName => OperatingSystem.IsWindows() ? "sinew.exe" : "sinew";
}
