using System.Globalization;

namespace Sinew.Packages;

/// <summary>
/// A minimal reader for sinew.toml: tables, and keys with string, number or boolean values.
/// Milestone 5 replaces it with Tomlyn and the full settings model.
/// </summary>
public sealed class ProjectFile
{
    public const string FileName = "sinew.toml";

    private readonly Dictionary<string, Dictionary<string, string>> _tables;

    private ProjectFile(string path, Dictionary<string, Dictionary<string, string>> tables)
    {
        Path = path;
        _tables = tables;
    }

    public string Path { get; }

    public string Directory => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;

    public bool HasTable(string name) => _tables.ContainsKey(name);

    public string? Get(string table, string key)
        => _tables.TryGetValue(table, out var values) && values.TryGetValue(key, out var value) ? value : null;

    /// <summary>The kind of folder this file describes: solution, project, package or plugin.</summary>
    public string? Kind => new[] { "solution", "project", "package", "plugin" }.FirstOrDefault(HasTable);

    public static ProjectFile Load(string path) => Parse(File.ReadAllText(path), path);

    public static ProjectFile Parse(string text, string path = FileName)
    {
        var tables = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
        {
            [""] = new(StringComparer.Ordinal),
        };
        var current = tables[""];
        int lineNumber = 0;
        foreach (string rawLine in text.Split('\n'))
        {
            lineNumber++;
            string line = StripComment(rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                string name = line.Trim('[', ']').Trim();
                if (!tables.TryGetValue(name, out current!))
                {
                    current = new Dictionary<string, string>(StringComparer.Ordinal);
                    tables[name] = current;
                }

                continue;
            }

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                throw new FormatException($"{path}:{lineNumber.ToString(CultureInfo.InvariantCulture)}: expected key = value");
            }

            string key = line[..equals].Trim().Trim('"');
            string value = line[(equals + 1)..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                value = value[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal);
            }

            current[key] = value;
        }

        return new ProjectFile(path, tables);
    }

    /// <summary>Walks up from <paramref name="directory"/> to find the nearest sinew.toml.</summary>
    public static ProjectFile? FindNearest(string directory)
    {
        for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
        {
            string candidate = System.IO.Path.Combine(dir.FullName, FileName);
            if (File.Exists(candidate))
            {
                return Load(candidate);
            }
        }

        return null;
    }

    private static string StripComment(string line)
    {
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"' && (i == 0 || line[i - 1] != '\\'))
            {
                inString = !inString;
            }
            else if (c == '#' && !inString)
            {
                return line[..i];
            }
        }

        return line;
    }
}
