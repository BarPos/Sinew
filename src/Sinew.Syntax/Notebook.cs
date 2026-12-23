using System.Text;

namespace Sinew.Syntax;

/// <summary>One cell of a notebook: Markdown text, or Sinew code from a <c>```sinew</c> block.</summary>
/// <param name="IsCode">True for a code cell.</param>
/// <param name="Source">The cell's text, without the fences.</param>
/// <param name="Name">For a code cell, the word after <c>```sinew</c>, such as <c>load</c> in <c>```sinew load</c>; otherwise null.</param>
/// <param name="Line">The line of the file, from 1, where the cell's text starts.</param>
public sealed record NotebookCell(bool IsCode, string Source, string? Name, int Line);

/// <summary>
/// A Sinew notebook (<c>.snwnb</c>): a Markdown file whose <c>```sinew</c> blocks are code cells and
/// everything else is text. An optional front matter block (<c>---</c> … <c>---</c>) at the top may give a
/// <c>title:</c> and other <c>key: value</c> lines, which <c>sinew render</c> passes to plugin writers as their
/// options. The file holds only text, so it diffs and merges like any other.
/// </summary>
public sealed class Notebook
{
    public const string Extension = ".snwnb";

    private Notebook(string? title, IReadOnlyList<NotebookCell> cells, IReadOnlyList<KeyValuePair<string, object?>> frontMatter)
    {
        Title = title;
        Cells = cells;
        FrontMatter = frontMatter;
    }

    /// <summary>The title from the front matter, or null.</summary>
    public string? Title { get; }

    /// <summary>
    /// The front matter's other keys, in order: values are text (quoted or bare), <c>bool</c>, <c>decimal</c>,
    /// <c>DateOnly</c> (YYYY-MM-DD) or lists of those (<c>[a, b]</c>, or <c>- item</c> lines under the key).
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, object?>> FrontMatter { get; }

    public IReadOnlyList<NotebookCell> Cells { get; }

    public IEnumerable<NotebookCell> CodeCells => Cells.Where(c => c.IsCode);

    public static bool IsNotebookPath(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    public static Notebook Parse(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        var cells = new List<NotebookCell>();
        string? title = null;
        var frontMatter = new List<KeyValuePair<string, object?>>();
        int i = 0;
        if (lines.Length > 0 && lines[0].TrimEnd() == "---")
        {
            int end = Array.FindIndex(lines, 1, l => l.TrimEnd() is "---" or "...");
            if (end > 0)
            {
                ReadFrontMatter(lines[1..end], frontMatter);
                int at = frontMatter.FindIndex(f => f.Key == "title");
                if (at >= 0)
                {
                    title = frontMatter[at].Value?.ToString();
                    frontMatter.RemoveAt(at);
                }

                i = end + 1;
            }
        }

        var text_ = new StringBuilder();
        int textStart = i + 1;
        void FlushText()
        {
            string body = text_.ToString().Trim('\n');
            if (body.Trim().Length > 0)
            {
                // the cell starts at its first line that is not blank
                int skipped = text_.ToString().TakeWhile(c => c == '\n').Count();
                cells.Add(new NotebookCell(false, body, null, textStart + skipped));
            }

            text_.Clear();
        }

        while (i < lines.Length)
        {
            if (OpensCode(lines[i], out string? name))
            {
                FlushText();
                int start = i + 1;
                int close = start;
                while (close < lines.Length && lines[close].Trim() != "```")
                {
                    close++;
                }

                cells.Add(new NotebookCell(true, string.Join('\n', lines[start..Math.Min(close, lines.Length)]), name, start + 1));
                i = close + 1;
                textStart = i + 1;
                continue;
            }

            text_.Append(lines[i]).Append('\n');
            i++;
        }

        FlushText();
        return new Notebook(title, cells, frontMatter);
    }

    private static void ReadFrontMatter(string[] lines, List<KeyValuePair<string, object?>> into)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#') || char.IsWhiteSpace(line[0]) || line.TrimStart().StartsWith('-'))
            {
                continue;
            }

            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            string key = line[..colon].Trim();
            string rest = line[(colon + 1)..].Trim();
            object? value;
            if (rest.Length == 0)
            {
                // a block list: "- item" lines under the key
                var items = new List<object?>();
                while (i + 1 < lines.Length && lines[i + 1].TrimStart() is var next && (next.StartsWith("- ", StringComparison.Ordinal) || next == "-"))
                {
                    items.Add(Scalar(next.Length > 1 ? next[2..].Trim() : ""));
                    i++;
                }

                value = items.Count > 0 ? items : null;
            }
            else if (rest.StartsWith('[') && rest.EndsWith(']'))
            {
                value = SplitList(rest[1..^1]).Select(Scalar).ToList();
            }
            else
            {
                value = Scalar(rest);
            }

            int existing = into.FindIndex(f => f.Key == key);
            if (existing >= 0)
            {
                into[existing] = new(key, value);
            }
            else
            {
                into.Add(new(key, value));
            }
        }
    }

    /// <summary>The items of an inline list, split at commas outside quotes.</summary>
    private static IEnumerable<string> SplitList(string text)
    {
        var item = new StringBuilder();
        char quote = '\0';
        foreach (char c in text)
        {
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }

                item.Append(c);
            }
            else if (c is '"' or '\'')
            {
                quote = c;
                item.Append(c);
            }
            else if (c == ',')
            {
                yield return item.ToString().Trim();
                item.Clear();
            }
            else
            {
                item.Append(c);
            }
        }

        if (item.ToString().Trim().Length > 0)
        {
            yield return item.ToString().Trim();
        }
    }

    private static object? Scalar(string text)
    {
        if (text.Length >= 2 && (text[0] == '"' && text[^1] == '"' || text[0] == '\'' && text[^1] == '\''))
        {
            return text[1..^1];
        }

        int comment = text.IndexOf(" #", StringComparison.Ordinal);
        if (comment >= 0)
        {
            text = text[..comment].TrimEnd();
        }

        switch (text)
        {
            case "true" or "yes":
                return true;
            case "false" or "no":
                return false;
            case "" or "null" or "~":
                return null;
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^-?\d+(\.\d+)?$")
            && decimal.TryParse(text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal number))
        {
            return number;
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(text, @"^\d{4}-\d{2}-\d{2}$")
            && DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date))
        {
            return date;
        }

        return text;
    }

    /// <summary>
    /// The code cells as one program, with every other line left blank, so that line numbers in errors are
    /// the lines of the notebook file. This is what <c>sinew run</c>, <c>check</c> and <c>test</c> run.
    /// </summary>
    public static string ToProgram(string text)
    {
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        var program = new string[lines.Length];
        Array.Fill(program, "");
        foreach (var cell in Parse(text).CodeCells)
        {
            string[] code = cell.Source.Split('\n');
            for (int k = 0; k < code.Length; k++)
            {
                program[cell.Line - 1 + k] = code[k];
            }
        }

        return string.Join('\n', program);
    }

    /// <summary>A cell's code with blank lines in front, so that errors in it carry the notebook's line numbers.</summary>
    public static string Positioned(NotebookCell cell) => new string('\n', cell.Line - 1) + cell.Source;

    private static bool OpensCode(string line, out string? name)
    {
        name = null;
        string trimmed = line.TrimEnd();
        if (!trimmed.StartsWith("```sinew", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = trimmed["```sinew".Length..];
        if (rest.Length > 0 && !char.IsWhiteSpace(rest[0]))
        {
            return false; // ```sinewfoo is another language
        }

        rest = rest.Trim();
        name = rest.Length > 0 ? rest.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0] : null;
        return true;
    }
}
