namespace Sinew.Cli.Updates;

/// <summary>
/// A Sinew version: year.month.day.buildnumber.shortgithash, e.g. 2026.12.13.42.a1b2c3d.
/// Release tags carry a leading 'v'. Versions are ordered by the four numbers only.
/// </summary>
internal sealed class ReleaseVersion : IComparable<ReleaseVersion>
{
    private ReleaseVersion(Version numeric, string commit)
    {
        Numeric = numeric;
        Commit = commit;
    }

    public Version Numeric { get; }

    public string Commit { get; }

    /// <summary>Local builds are 0.0.0.0.dev and never update themselves.</summary>
    public bool IsDevelopment => Commit == "dev" || Numeric.Major == 0;

    public static bool TryParse(string? text, out ReleaseVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        string[] parts = trimmed.Split('.');
        if (parts.Length is not (4 or 5))
        {
            return false;
        }

        var numbers = new int[4];
        for (int i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        string commit = parts.Length == 5 ? parts[4] : "";
        if (commit.Length > 0 && !commit.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        version = new ReleaseVersion(new Version(numbers[0], numbers[1], numbers[2], numbers[3]), commit);
        return true;
    }

    public int CompareTo(ReleaseVersion? other) => other is null ? 1 : Numeric.CompareTo(other.Numeric);

    public bool IsNewerThan(ReleaseVersion other) => CompareTo(other) > 0;

    public override string ToString() => Commit.Length == 0 ? Numeric.ToString() : $"{Numeric}.{Commit}";
}
