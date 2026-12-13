using System.Runtime.InteropServices;

namespace Sinew.Cli.Updates;

/// <summary>Which release zip fits this computer.</summary>
internal static class Platform
{
    /// <summary>The runtime identifiers that release.yml builds.</summary>
    public static readonly IReadOnlyList<string> ReleasedRids = ["win-x64", "linux-x64", "linux-arm64", "osx-arm64"];

    /// <summary>The runtime identifier of this computer, e.g. linux-x64, or null if it is not one we can name.</summary>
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
        if (os is null || arch is null)
        {
            return null;
        }

        // Windows on Arm runs the x64 build under emulation.
        return os == "win" && arch == "arm64" ? "win-x64" : $"{os}-{arch}";
    }

    public static string AssetName(ReleaseVersion version, string rid) => $"sinew-{version}-{rid}.zip";

    public static string ExecutableName => OperatingSystem.IsWindows() ? "sinew.exe" : "sinew";
}
