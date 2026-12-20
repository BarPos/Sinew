using System.Text.RegularExpressions;

namespace Sinew.Packages;

/// <summary>Changes the [dependencies] table or a solution's members in a sinew.toml while keeping the rest of the file as written.</summary>
public static partial class ManifestEditor
{
    /// <summary>Sets <c>name = value</c> in [dependencies], adding the table when there is none.</summary>
    public static string SetDependency(string text, string name, string tomlValue)
    {
        var lines = Lines(text);
        string newLine = $"{Key(name)} = {tomlValue}";
        var (start, end) = FindTable(lines, "dependencies");
        if (start < 0)
        {
            while (lines.Count > 0 && lines[^1].Trim().Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            if (lines.Count > 0)
            {
                lines.Add("");
            }

            lines.Add("[dependencies]");
            lines.Add(newLine);
            return Join(lines);
        }

        int existing = FindKey(lines, start, end, name);
        if (existing >= 0)
        {
            lines[existing] = newLine + TrailingComment(lines[existing]);
            return Join(lines);
        }

        int insertAt = start + 1;
        for (int i = start + 1; i < end; i++)
        {
            if (lines[i].Trim().Length > 0)
            {
                insertAt = i + 1;
            }
        }

        lines.Insert(insertAt, newLine);
        return Join(lines);
    }

    /// <summary>Removes <paramref name="name"/> from [dependencies]; returns null when it is not there.</summary>
    public static string? RemoveDependency(string text, string name)
    {
        var lines = Lines(text);
        var (start, end) = FindTable(lines, "dependencies");
        int existing = start < 0 ? -1 : FindKey(lines, start, end, name);
        if (existing < 0)
        {
            return null;
        }

        lines.RemoveAt(existing);
        return Join(lines);
    }

    /// <summary>
    /// Sets the solution's <c>members</c> to <paramref name="members"/>, written on one line. The old list may span
    /// several lines; it is replaced whole. Adds the key to [solution] when it is missing.
    /// </summary>
    public static string SetMembers(string text, IEnumerable<string> members)
    {
        var lines = Lines(text);
        string newLine = "members = [" + string.Join(", ", members.Select(LockFile.Quote)) + "]";
        var (start, end) = FindTable(lines, "solution");
        if (start < 0)
        {
            throw new FormatException("the file has no [solution] table");
        }

        int existing = FindKey(lines, start, end, "members");
        if (existing < 0)
        {
            int insertAt = start + 1;
            for (int i = start + 1; i < end; i++)
            {
                if (lines[i].Trim().Length > 0)
                {
                    insertAt = i + 1;
                }
            }

            lines.Insert(insertAt, newLine);
            return Join(lines);
        }

        // The list ends at the line where its brackets balance, outside quotes and comments.
        int last = existing;
        while (last < end - 1 && !ListCloses(string.Join("\n", lines.GetRange(existing, last - existing + 1))))
        {
            last++;
        }

        string indent = lines[existing][..(lines[existing].Length - lines[existing].TrimStart().Length)];
        lines.RemoveRange(existing, last - existing + 1);
        lines.Insert(existing, indent + newLine);
        return Join(lines);
    }

    private static bool ListCloses(string text)
    {
        int depth = 0;
        bool comment = false;
        char quote = '\0';
        foreach (char c in text[(text.IndexOf('=', StringComparison.Ordinal) + 1)..])
        {
            if (comment)
            {
                comment = c != '\n';
            }
            else if (quote != '\0')
            {
                quote = c == quote ? '\0' : quote;
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '#')
            {
                comment = true;
            }
            else if (c == '[')
            {
                depth++;
            }
            else if (c == ']' && --depth == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static List<string> Lines(string text) => [.. text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n')];

    private static string Join(List<string> lines) => string.Join("\n", lines) + "\n";

    private static (int Start, int End) FindTable(List<string> lines, string table)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            var match = HeaderPattern().Match(lines[i]);
            if (match.Success && match.Groups[1].Value.Trim() == table)
            {
                int end = i + 1;
                while (end < lines.Count && !lines[end].TrimStart().StartsWith('['))
                {
                    end++;
                }

                return (i, end);
            }
        }

        return (-1, -1);
    }

    private static int FindKey(List<string> lines, int start, int end, string name)
    {
        for (int i = start + 1; i < end; i++)
        {
            var match = KeyPattern().Match(lines[i]);
            if (match.Success && (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) == name)
            {
                return i;
            }
        }

        return -1;
    }

    private static string TrailingComment(string line)
    {
        // keep "   # comment" after a simple value; values with # inside quotes are rare in this table
        int hash = line.LastIndexOf(" #", StringComparison.Ordinal);
        return hash > 0 && line[..hash].Count(c => c == '"') % 2 == 0 ? line[hash..] : "";
    }

    private static string Key(string name) => BareKeyPattern().IsMatch(name) ? name : LockFile.Quote(name);

    [GeneratedRegex(@"^\s*\[([^\[\]]+)\]\s*(#.*)?$")]
    private static partial Regex HeaderPattern();

    [GeneratedRegex(@"^\s*(?:""([^""]+)""|([A-Za-z0-9_-]+))\s*=")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex BareKeyPattern();
}
