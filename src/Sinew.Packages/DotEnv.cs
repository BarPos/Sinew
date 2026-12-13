using System.Text;

namespace Sinew.Packages;

/// <summary>
/// Secrets from .env files. Files are read in this order, later ones winning: <c>.env</c>,
/// <c>.env.local</c>, then <c>.env.&lt;environment&gt;</c> (from <c>sinew run --env prod</c>), first in the
/// solution folder and then in the project folder. Real environment variables beat every file.
/// </summary>
public sealed class Secrets
{
    private readonly Dictionary<string, (string Value, string Source)> _values = new(StringComparer.Ordinal);
    private readonly Func<string, string?> _environment;

    public Secrets(Func<string, string?>? environment = null)
    {
        _environment = environment ?? System.Environment.GetEnvironmentVariable;
    }

    /// <summary>The files that were read, in order.</summary>
    public List<string> Files { get; } = [];

    /// <summary>Loads the .env files of each folder in turn; later folders win.</summary>
    public static Secrets Load(IEnumerable<string> directories, string? environmentName = null, Func<string, string?>? environment = null)
    {
        var secrets = new Secrets(environment);
        foreach (string directory in directories.Distinct(StringComparer.Ordinal))
        {
            foreach (string name in FileNames(environmentName))
            {
                string path = Path.Combine(directory, name);
                if (File.Exists(path))
                {
                    secrets.Add(path, File.ReadAllText(path));
                }
            }
        }

        return secrets;
    }

    /// <summary>.env, .env.local and .env.&lt;environment&gt;, in the order they are read.</summary>
    public static IEnumerable<string> FileNames(string? environmentName)
    {
        yield return ".env";
        yield return ".env.local";
        if (!string.IsNullOrEmpty(environmentName))
        {
            yield return ".env." + environmentName;
        }
    }

    /// <summary>Adds the variables of one file; they replace values from earlier files.</summary>
    public void Add(string source, string text)
    {
        Files.Add(source);
        foreach (var (name, value) in DotEnv.Parse(text, source))
        {
            _values[name] = (value, source);
        }
    }

    /// <summary>The secret's value, or null when it is set nowhere.</summary>
    public string? Get(string name) => _environment(name) ?? (_values.TryGetValue(name, out var entry) ? entry.Value : null);

    /// <summary>Where the value comes from: "environment", a file path, or null when it is not set.</summary>
    public string? SourceOf(string name)
        => _environment(name) is not null ? "environment" : _values.TryGetValue(name, out var entry) ? entry.Source : null;

    /// <summary>The names set in the .env files.</summary>
    public IEnumerable<string> FileNamesSet => _values.Keys;
}

/// <summary>Reads the KEY=value lines of a .env file.</summary>
public static class DotEnv
{
    /// <summary>
    /// The variables in <paramref name="text"/>: <c>KEY=value</c>, optionally after <c>export</c>. Values may be
    /// double-quoted (with \n, \t, \" and \\ escapes, and spanning lines), single-quoted (taken as written) or
    /// bare (a <c>#</c> after a space starts a comment). Blank lines and lines starting with <c>#</c> are skipped.
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string>> Parse(string text, string source = ".env")
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line[7..].TrimStart();
            }

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            string name = equals > 0 ? line[..equals].Trim() : "";
            if (name.Length == 0 || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-'))
            {
                throw new FormatException($"{source}:{i + 1}: expected NAME=value");
            }

            string rest = line[(equals + 1)..].TrimStart();
            string value;
            if (rest.StartsWith('"'))
            {
                var builder = new StringBuilder();
                int lineIndex = i;
                string current = rest[1..];
                while (true)
                {
                    int end = ReadDoubleQuoted(current, builder);
                    if (end >= 0)
                    {
                        break;
                    }

                    if (++lineIndex >= lines.Length)
                    {
                        throw new FormatException($"{source}:{i + 1}: the quoted value of {name} is never closed");
                    }

                    builder.Append('\n');
                    current = lines[lineIndex];
                }

                i = lineIndex;
                value = builder.ToString();
            }
            else if (rest.StartsWith('\''))
            {
                int close = rest.IndexOf('\'', 1);
                if (close < 0)
                {
                    throw new FormatException($"{source}:{i + 1}: the quoted value of {name} is never closed");
                }

                value = rest[1..close];
            }
            else
            {
                int comment = rest.IndexOf(" #", StringComparison.Ordinal);
                value = (comment >= 0 ? rest[..comment] : rest).Trim();
            }

            yield return new KeyValuePair<string, string>(name, value);
        }
    }

    /// <summary>Appends the text up to the closing quote; returns its index, or -1 when the line ends first.</summary>
    private static int ReadDoubleQuoted(string text, StringBuilder builder)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                return i;
            }

            if (c == '\\' && i + 1 < text.Length)
            {
                char next = text[++i];
                builder.Append(next switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'r' => '\r',
                    _ => next,
                });
                continue;
            }

            builder.Append(c);
        }

        return -1;
    }
}
