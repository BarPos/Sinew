using System.Globalization;

namespace Sinew.Packages;

/// <summary>A semantic version, major.minor.patch with an optional pre-release tag such as <c>-beta.1</c>.</summary>
public sealed record SemanticVersion(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemanticVersion>
{
    public static SemanticVersion Parse(string text)
        => TryParse(text, out var version) ? version : throw new FormatException($"'{text}' is not a version such as 1.2.3");

    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string core = text.Trim();
        int plus = core.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            core = core[..plus]; // build metadata does not order versions
        }

        string? pre = null;
        int dash = core.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            pre = core[(dash + 1)..];
            core = core[..dash];
            if (pre.Length == 0)
            {
                return false;
            }
        }

        string[] parts = core.Split('.');
        if (parts.Length != 3 || !parts.All(IsNumber))
        {
            return false;
        }

        version = new SemanticVersion(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture),
            int.Parse(parts[2], CultureInfo.InvariantCulture), pre);
        return true;
    }

    internal static bool IsNumber(string part) => part.Length is > 0 and < 10 && part.All(char.IsAsciiDigit);

    public bool IsPreRelease => PreRelease is not null;

    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        int c = Major.CompareTo(other.Major);
        if (c == 0)
        {
            c = Minor.CompareTo(other.Minor);
        }

        if (c == 0)
        {
            c = Patch.CompareTo(other.Patch);
        }

        if (c != 0)
        {
            return c;
        }

        return (PreRelease, other.PreRelease) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            _ => ComparePreRelease(PreRelease, other.PreRelease),
        };
    }

    private static int ComparePreRelease(string a, string b)
    {
        string[] x = a.Split('.');
        string[] y = b.Split('.');
        for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            bool xn = IsNumber(x[i]);
            bool yn = IsNumber(y[i]);
            int c = (xn, yn) switch
            {
                (true, true) => int.Parse(x[i], CultureInfo.InvariantCulture).CompareTo(int.Parse(y[i], CultureInfo.InvariantCulture)),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(x[i], y[i]),
            };
            if (c != 0)
            {
                return c;
            }
        }

        return x.Length.CompareTo(y.Length);
    }

    public static bool operator <(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) < 0;

    public static bool operator >(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) > 0;

    public static bool operator <=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) <= 0;

    public static bool operator >=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) >= 0;

    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}") + (PreRelease is null ? "" : "-" + PreRelease);
}

/// <summary>
/// A version range as written in [dependencies], with Cargo's rules: <c>^2.1</c> and plain <c>2.1</c> allow
/// 2.1.0 up to, not including, 3.0.0; <c>~2.1</c> allows 2.1.x; <c>=2.1.3</c> one version; <c>*</c> any;
/// comparisons can be combined with commas: <c>&gt;=1.2, &lt;1.5</c>.
/// </summary>
public sealed class VersionRange
{
    private readonly List<(string Op, SemanticVersion Version)> _bounds;

    private VersionRange(string text, List<(string, SemanticVersion)> bounds)
    {
        Text = text;
        _bounds = bounds;
    }

    public string Text { get; }

    public static VersionRange Parse(string text)
        => TryParse(text, out var range, out string? problem) ? range : throw new FormatException(problem);

    public static bool TryParse(string text, out VersionRange range, out string? problem)
    {
        range = null!;
        problem = null;
        var bounds = new List<(string, SemanticVersion)>();
        foreach (string rawPart in text.Split(','))
        {
            string part = rawPart.Trim();
            if (part is "*" or "")
            {
                if (part.Length == 0 && text.Trim().Length > 0)
                {
                    problem = $"'{text}' has an empty part between commas";
                    return false;
                }

                continue;
            }

            string op = part switch
            {
                _ when part.StartsWith(">=", StringComparison.Ordinal) => ">=",
                _ when part.StartsWith("<=", StringComparison.Ordinal) => "<=",
                _ when part.StartsWith('>') => ">",
                _ when part.StartsWith('<') => "<",
                _ when part.StartsWith('=') => "=",
                _ when part.StartsWith('^') => "^",
                _ when part.StartsWith('~') => "~",
                _ => "^",
            };
            string rest = part.StartsWith(op, StringComparison.Ordinal) ? part[op.Length..].Trim() : part;
            if (!TryParsePartial(rest, out var version, out int given))
            {
                problem = $"'{text}' is not a version range such as ^1.2, ~1.2.3, =1.0.0 or >=1.0, <2.0";
                return false;
            }

            switch (op)
            {
                case "^":
                    bounds.Add((">=", version));
                    bounds.Add(("<", CaretUpper(version, given)));
                    break;
                case "~":
                    bounds.Add((">=", version));
                    bounds.Add(("<", given == 1 ? new SemanticVersion(version.Major + 1, 0, 0) : new SemanticVersion(version.Major, version.Minor + 1, 0)));
                    break;
                case "=" when given < 3:
                    bounds.Add((">=", version));
                    bounds.Add(("<", given == 1 ? new SemanticVersion(version.Major + 1, 0, 0) : new SemanticVersion(version.Major, version.Minor + 1, 0)));
                    break;
                default:
                    bounds.Add((op, version));
                    break;
            }
        }

        range = new VersionRange(text.Trim(), bounds);
        return true;
    }

    /// <summary>^1.2.3 stops before 2.0.0; ^0.2.3 before 0.3.0; ^0.0.3 before 0.0.4.</summary>
    private static SemanticVersion CaretUpper(SemanticVersion v, int given) => (v.Major, v.Minor, given) switch
    {
        ( > 0, _, _) => new SemanticVersion(v.Major + 1, 0, 0),
        (0, _, 1) => new SemanticVersion(1, 0, 0),
        (0, > 0, _) => new SemanticVersion(0, v.Minor + 1, 0),
        (0, 0, 2) => new SemanticVersion(0, 1, 0),
        _ => new SemanticVersion(0, 0, v.Patch + 1),
    };

    /// <summary>1, 1.2 or 1.2.3 (with an optional pre-release on full versions); <paramref name="given"/> counts the parts.</summary>
    private static bool TryParsePartial(string text, out SemanticVersion version, out int given)
    {
        version = null!;
        given = 0;
        if (SemanticVersion.TryParse(text, out version))
        {
            given = 3;
            return true;
        }

        string[] parts = text.Split('.');
        if (parts.Length is < 1 or > 2 || !parts.All(SemanticVersion.IsNumber))
        {
            return false;
        }

        given = parts.Length;
        version = new SemanticVersion(int.Parse(parts[0], CultureInfo.InvariantCulture),
            parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0, 0);
        return true;
    }

    /// <summary>
    /// True when <paramref name="version"/> is in the range. A pre-release only matches when the range names a
    /// pre-release of the same major.minor.patch, so ^1.0 never picks 2.0.0-beta.
    /// </summary>
    public bool Contains(SemanticVersion version)
    {
        foreach (var (op, bound) in _bounds)
        {
            bool ok = op switch
            {
                ">=" => version >= bound,
                ">" => version > bound,
                "<=" => version <= bound,
                "<" => version < bound && !(version.IsPreRelease && !bound.IsPreRelease && SameCore(version, bound)),
                _ => version.CompareTo(bound) == 0,
            };
            if (!ok)
            {
                return false;
            }
        }

        return !version.IsPreRelease || _bounds.Any(b => b.Version.IsPreRelease && SameCore(b.Version, version));
    }

    private static bool SameCore(SemanticVersion a, SemanticVersion b) => a.Major == b.Major && a.Minor == b.Minor && a.Patch == b.Patch;

    /// <summary>The newest version in the range, or null.</summary>
    public SemanticVersion? Best(IEnumerable<SemanticVersion> versions) => versions.Where(Contains).Max();

    public override string ToString() => Text;
}
