using System.Globalization;

namespace Sinew.Cli.Updates;

/// <summary>
/// What the last update check found, kept in a small text file so the check runs at most once a day:
/// <code>
/// checked=2026-12-13T15:00:00Z
/// latest=2026.12.20.5.a1b2c3d
/// </code>
/// </summary>
internal sealed record UpdateState(DateTimeOffset CheckedAt, ReleaseVersion? Latest)
{
    /// <summary>%LOCALAPPDATA%\Sinew, ~/Library/Application Support/Sinew or ~/.local/share/sinew.</summary>
    public static string? DefaultPath
    {
        get
        {
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            if (root.Length == 0)
            {
                return null;
            }

            string folder = OperatingSystem.IsLinux() ? "sinew" : "Sinew";
            return Path.Combine(root, folder, "update-check");
        }
    }

    public static UpdateState? Load(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        DateTimeOffset? checkedAt = null;
        ReleaseVersion? latest = null;
        foreach (string line in File.ReadAllLines(path))
        {
            int equals = line.IndexOf('=');
            if (equals < 0)
            {
                continue;
            }

            string key = line[..equals].Trim();
            string value = line[(equals + 1)..].Trim();
            if (key == "checked" && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time))
            {
                checkedAt = time;
            }
            else if (key == "latest" && ReleaseVersion.TryParse(value, out var version))
            {
                latest = version;
            }
        }

        return checkedAt is { } at ? new UpdateState(at, latest) : null;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string text = $"checked={CheckedAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}\n";
        if (Latest is not null)
        {
            text += $"latest={Latest}\n";
        }

        string temporary = path + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, path, overwrite: true);
    }
}
