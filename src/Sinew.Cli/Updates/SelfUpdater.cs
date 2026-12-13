using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using BarPos.Sinew.Runtime;

namespace Sinew.Cli.Updates;

/// <summary>'sinew update': replaces the running sinew with the latest GitHub release.</summary>
internal static class SelfUpdater
{
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    public static int Run(string[] args)
    {
        bool checkOnly = false;
        foreach (string arg in args)
        {
            if (arg is "--check")
            {
                checkOnly = true;
            }
            else
            {
                return Fail("usage: sinew update [--check]", 2);
            }
        }

        ReleaseVersion.TryParse(SinewEngine.Version, out var current);
        using var client = GitHubReleases.CreateClient(DownloadTimeout);

        ReleaseInfo? latest;
        try
        {
            latest = GitHubReleases.GetLatestAsync(client).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            return Fail($"could not read the latest release from GitHub: {ex.Message}");
        }

        if (latest is null)
        {
            return Fail($"no release of Sinew has been published yet (https://github.com/{GitHubReleases.Repository}/releases)");
        }

        UpdateCheck.Record(latest.Version);

        if (current is null || current.IsDevelopment)
        {
            Console.WriteLine($"The latest release is Sinew {latest.Version}.");
            if (checkOnly)
            {
                return 0;
            }

            return Fail($"this is a development build ({SinewEngine.Version}), so it does not update itself; install a release with the install script (https://barpos.github.io/Sinew)");
        }

        if (!latest.Version.IsNewerThan(current))
        {
            Console.WriteLine($"Sinew {current} is up to date.");
            return 0;
        }

        if (checkOnly)
        {
            Console.WriteLine($"Sinew {latest.Version} is available (you have {current}). Run 'sinew update' to install it.");
            return 0;
        }

        return Install(client, current, latest);
    }

    private static int Install(HttpClient client, ReleaseVersion current, ReleaseInfo latest)
    {
        if (Platform.CurrentRid() is not { } rid || !Platform.ReleasedRids.Contains(rid))
        {
            return Fail($"there is no release build for this computer ({Platform.CurrentRid() ?? "unknown platform"}); build Sinew from source instead");
        }

        var picked = Platform.PickAsset(latest.Version, rid, latest.Assets.Keys);
        if (picked is null)
        {
            return Fail($"release {latest.Tag} has no {Platform.AssetName(latest.Version, rid)}; see {latest.PageUrl}");
        }

        (rid, string assetName) = picked.Value;
        string zipUrl = latest.Assets[assetName];
        if (!latest.Assets.TryGetValue("SHA256SUMS", out string? sumsUrl))
        {
            return Fail($"release {latest.Tag} has no SHA256SUMS; see {latest.PageUrl}");
        }

        if (Environment.ProcessPath is not { } executable)
        {
            return Fail("could not tell where sinew is installed");
        }

        string folder = Path.GetDirectoryName(executable)!;
        string staged = Path.Combine(folder, $".sinew-update-{Environment.ProcessId}{(OperatingSystem.IsWindows() ? ".exe" : "")}");
        try
        {
            Console.WriteLine($"Downloading Sinew {latest.Version} for {rid}...");
            byte[] zip = client.GetByteArrayAsync(zipUrl).GetAwaiter().GetResult();
            string sums = client.GetStringAsync(sumsUrl).GetAwaiter().GetResult();

            if (ExpectedHash(sums, assetName) is not { } expected)
            {
                return Fail($"SHA256SUMS of {latest.Tag} does not list {assetName}");
            }

            string actual = Convert.ToHexStringLower(SHA256.HashData(zip));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                return Fail($"the download of {assetName} is damaged (SHA-256 {actual}, expected {expected}); nothing was changed");
            }

            ExtractExecutable(zip, staged);

            if (RunVersion(staged) is not { } reported || reported != latest.Version.ToString())
            {
                return Fail($"the downloaded sinew did not start correctly; nothing was changed");
            }

            Replace(executable, staged);
        }
        catch (UnauthorizedAccessException)
        {
            return Fail(OperatingSystem.IsWindows()
                ? $"no permission to change {folder}. Sinew is installed for everyone on this computer: run 'sinew update' in a terminal opened as administrator, or run the install script again"
                : $"no permission to change {folder}. Sinew is installed for everyone on this computer: run 'sudo sinew update'");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException)
        {
            return Fail($"could not download {assetName}: {ex.Message}");
        }
        finally
        {
            TryDelete(staged);
        }

        Console.WriteLine($"Updated Sinew {current} to {latest.Version}.");
        return 0;
    }

    /// <summary>Finds a file's hash in a SHA256SUMS file ("hash  name" or "hash *name" per line).</summary>
    public static string? ExpectedHash(string sums, string fileName)
    {
        foreach (string rawLine in sums.Split('\n'))
        {
            string line = rawLine.Trim();
            int space = line.IndexOf(' ');
            if (space <= 0)
            {
                continue;
            }

            string name = line[(space + 1)..].TrimStart(' ', '*');
            if (name == fileName)
            {
                return line[..space];
            }
        }

        return null;
    }

    private static void ExtractExecutable(byte[] zip, string destination)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var entry = archive.GetEntry(Platform.ExecutableName)
            ?? throw new InvalidDataException($"the zip has no {Platform.ExecutableName}");
        entry.ExtractToFile(destination, overwrite: true);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(destination,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private static string? RunVersion(string executable)
    {
        var start = new ProcessStartInfo(executable, "--version")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["SINEW_NO_UPDATE_CHECK"] = "1";
        using var process = Process.Start(start);
        if (process is null)
        {
            return null;
        }

        string output = process.StandardOutput.ReadToEnd().Trim();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill();
            return null;
        }

        return process.ExitCode == 0 ? output : null;
    }

    /// <summary>
    /// Puts the new file in place of the running one. On macOS and Linux a rename replaces it at once.
    /// Windows cannot overwrite a running .exe but can rename it, so the old one moves to sinew.exe.old,
    /// which the next run deletes.
    /// </summary>
    private static void Replace(string executable, string staged)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.Move(staged, executable, overwrite: true);
            return;
        }

        string old = executable + ".old";
        TryDelete(old);
        File.Move(executable, old);
        try
        {
            File.Move(staged, executable);
        }
        catch
        {
            File.Move(old, executable);
            throw;
        }
    }

    /// <summary>Deletes the sinew.exe.old a Windows update leaves behind.</summary>
    public static void CleanUpPreviousUpdate()
    {
        if (OperatingSystem.IsWindows() && Environment.ProcessPath is { } executable)
        {
            TryDelete(executable + ".old");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static int Fail(string message, int code = 1)
    {
        Console.Error.WriteLine("sinew: " + message);
        return code;
    }
}
